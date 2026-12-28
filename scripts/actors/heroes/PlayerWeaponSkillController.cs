using System;
using System.Collections.Generic;
using Godot;
using Kuros.Core;
using Kuros.Core.Effects;
using Kuros.Items;
using Kuros.Items.Effects;
using Kuros.Items.Weapons;
using Kuros.Systems.Inventory;

namespace Kuros.Actors.Heroes
{
    /// <summary>
    /// 负责加载当前武器的技能定义，并与攻击/效果系统联动。
    /// </summary>
    public partial class PlayerWeaponSkillController : Node
    {
        [Export] public PlayerInventoryComponent? Inventory { get; set; }
        [Export(PropertyHint.MultilineText)] public string DefaultSkillId { get; set; } = string.Empty;

        private readonly Dictionary<string, WeaponSkillDefinition> _skills = new(StringComparer.Ordinal);
        private readonly Dictionary<string, double> _skillCooldowns = new(StringComparer.Ordinal);
        private readonly Dictionary<string, string> _actionSkillMap = new(StringComparer.Ordinal);
        private readonly List<ActorEffect> _passiveEffects = new();
        /// <summary>主动技能触发时挂载的效果。换武器（ClearSkills）时与被动效果一并清理，防止跨武器污染。</summary>
        private readonly List<ActorEffect> _activeSkillEffects = new();
        internal event Action<ItemEffectEntry, ActorEffect>? ActiveEffectApplied;
        /// <summary>最近一次冲刺攻击施加的效果（每次触发覆盖）——冲刺攻击结束时回收，
        /// 冲刺专属效果（DashEffects）只在冲刺攻击期间生效，不泄漏到普通攻击。</summary>
        private List<ActorEffect> _currentDashAttackEffects = new();
        private WeaponSkillDefinition? _defaultActiveSkill;
        private WeaponSkillDefinition? _fallbackUnarmedSkill;
        private ItemDefinition? _fallbackWeaponDefinition;
        private GameActor? _actor;
        private InventoryContainer? _currentQuickBar;
        private readonly Dictionary<string, float> _cooldownScaleSources = new(StringComparer.Ordinal);

        public override void _Ready()
        {
            _actor = GetParent() as GameActor ?? GetOwner() as GameActor;
            Inventory ??= _actor?.GetNodeOrNull<PlayerInventoryComponent>("Inventory");

            if (Inventory == null)
            {
                GD.PushWarning($"{Name}: 未找到 PlayerInventoryComponent，无法加载武器技能。");
                return;
            }

            Inventory.WeaponEquipped += OnWeaponEquipped;
            Inventory.WeaponUnequipped += OnWeaponUnequipped;
            Inventory.ActiveBackpackSlotChanged += OnActiveSlotChanged;
            Inventory.QuickBarAssigned += OnQuickBarAssigned;
            Inventory.QuickBarSlotChanged += OnQuickBarSelectedSlotChanged;
            Inventory.FurnitureSlotChanged += OnFurnitureSlotChanged;
            Inventory.CombatWeaponResolutionChanged += OnCombatWeaponResolutionChanged;
            if (Inventory.Backpack != null)
            {
                Inventory.Backpack.InventoryChanged += OnBackpackInventoryChanged;
            }
            SubscribeToQuickBarSignals();
            InitializeFallbackSkill();
            CallDeferred(nameof(ApplyFallbackIfNoWeapon));
        }

        public override void _ExitTree()
        {
            if (Inventory != null)
            {
                Inventory.WeaponEquipped -= OnWeaponEquipped;
                Inventory.WeaponUnequipped -= OnWeaponUnequipped;
                Inventory.ActiveBackpackSlotChanged -= OnActiveSlotChanged;
                Inventory.QuickBarAssigned -= OnQuickBarAssigned;
                Inventory.QuickBarSlotChanged -= OnQuickBarSelectedSlotChanged;
                Inventory.FurnitureSlotChanged -= OnFurnitureSlotChanged;
                Inventory.CombatWeaponResolutionChanged -= OnCombatWeaponResolutionChanged;
                if (Inventory.Backpack != null)
                {
                    Inventory.Backpack.InventoryChanged -= OnBackpackInventoryChanged;
                }
            }

            UnsubscribeFromQuickBarSignals();
            ClearSkills();
            base._ExitTree();
        }

        public float ModifyAttackDamage(float baseDamage, bool isDashAttack = false)
        {
            if (_defaultActiveSkill == null)
            {
                return baseDamage;
            }

            // 冲刺攻击使用专属伤害倍率（DashDamageMultiplier；-1 = 用普通 DamageMultiplier）
            float multiplier = _defaultActiveSkill.DamageMultiplier;
            if (isDashAttack && _defaultActiveSkill.DashDamageMultiplier >= 0f)
            {
                multiplier = _defaultActiveSkill.DashDamageMultiplier;
            }

            return baseDamage * MathF.Max(0f, multiplier <= 0 ? 1f : multiplier);
        }

        public string? GetPrimarySkillAnimation()
        {
            return _defaultActiveSkill?.AnimationName;
        }

        public WeaponSkillDefinition? GetPrimarySkillDefinition()
        {
            return _defaultActiveSkill;
        }

        /// <summary>当前已加载技能集是否包含指定技能（供电量等效果自检"技能是否仍属于当前武器"）。</summary>
        public bool HasSkill(string skillId)
        {
            return !string.IsNullOrEmpty(skillId) && _skills.ContainsKey(skillId);
        }

        public bool TriggerDefaultSkill(GameActor? target = null, bool isDashAttack = false)
        {
            if (_defaultActiveSkill == null)
            {
                return false;
            }

            return TriggerSkill(_defaultActiveSkill.SkillId, target, isDashAttack);
        }

        public bool TriggerSkill(string skillId, GameActor? target = null, bool isDashAttack = false)
        {
            if (!_skills.TryGetValue(skillId, out var skill) || _actor == null)
            {
                return false;
            }

            if (skill.SkillType != WeaponSkillType.Active)
            {
                return false;
            }

            // 冷却门只拦普通路径：冲刺攻击必须始终施加专属效果配置——
            // 否则冷却中触发被跳过，上一击的常驻实例（如 20% 暴击）继续生效，
            // 冲刺专属配置（100%）永远不生效。冲刺路径仍武装冷却（ArmCooldown 在下方）
            if (!isDashAttack && !IsSkillOffCooldown(skill))
            {
                return false;
            }

            var applied = ApplySkillEffects(skill, ItemEffectTrigger.OnEquip, target, isDashAttack);
            if (isDashAttack)
                _currentDashAttackEffects = applied;
            ArmCooldown(skill);
            return true;
        }

        /// <summary>
        /// 回收冲刺攻击施加的效果（冲刺攻击结束/被打断时调用）。
        /// DashEffects 只在冲刺攻击期间生效；PersistOnWeaponSwitch 的效果保留（与换武器清理同语义）。
        /// </summary>
        public void CleanupDashAttackEffects()
        {
            if (_actor?.EffectController == null) return;

            foreach (var effect in _currentDashAttackEffects)
            {
                if (effect == null || !GodotObject.IsInstanceValid(effect)) continue;
                if (effect.PersistOnWeaponSwitch) continue;
                _actor.EffectController.RemoveEffect(effect);
                _activeSkillEffects.Remove(effect);
            }
            _currentDashAttackEffects.Clear();
        }

        public bool TryTriggerActionSkill(string actionName, GameActor? target = null)
        {
            if (string.IsNullOrWhiteSpace(actionName)) return false;
            if (_actionSkillMap.TryGetValue(actionName, out var skillId))
            {
                return TriggerSkill(skillId, target);
            }
            return false;
        }

        private void OnWeaponEquipped(ItemDefinition weapon)
        {
            LoadSkills(weapon);
        }

        private void OnBackpackInventoryChanged()
        {
            ApplyFallbackIfNoWeapon();
        }

        private void OnWeaponUnequipped()
        {
            ClearSkills();
            ApplyFallbackIfNoWeapon();
        }

        private void OnActiveSlotChanged(int slotIndex)
        {
            ApplyFallbackIfNoWeapon();
        }

        private void OnFurnitureSlotChanged()
        {
            // 家具槽变化时重新评估武器技能：
            // 投掷家具后 GetSelectedQuickBarStack() 不再返回家具，可以正确读取快捷栏武器
            ApplyFallbackIfNoWeapon();
        }

        private void OnCombatWeaponResolutionChanged()
        {
            // 投掷 CD 开始/结束：槽位内容不变但"手中武器"语义变了，重新评估武器/空手技能
            ApplyFallbackIfNoWeapon();
        }

        private void InitializeFallbackSkill()
        {
            _fallbackWeaponDefinition = Inventory?.UnarmedWeaponDefinition;
            _fallbackUnarmedSkill = null;
            if (_fallbackWeaponDefinition == null) return;

            foreach (var skill in _fallbackWeaponDefinition.GetWeaponSkillDefinitions())
            {
                if (skill.SkillType == WeaponSkillType.Active)
                {
                    _fallbackUnarmedSkill = skill;
                    if (skill.SkillId == DefaultSkillId)
                    {
                        break;
                    }
                }
            }
        }

        private void ApplyFallbackIfNoWeapon()
        {
            var activeWeapon = Inventory?.GetActiveCombatWeaponDefinition();
            if (activeWeapon != null)
            {
                LoadSkills(activeWeapon);
                // 选中武器没有近战技能（投掷武器等）→ 回退空手技能：
                // 保证空手近战（含冲刺攻击 attack_runAttack/DashEffects）在持握无技能武器
                // 与投掷 CD 期间与真·空手一致可用
                if (_defaultActiveSkill == null)
                {
                    ApplyUnarmedFallback();
                }
                return;
            }

            if (Inventory?.QuickBar != null)
            {
                if (TryApplyQuickBarWeapon())
                {
                    return;
                }

                ApplyUnarmedFallback();
                return;
            }

            if (TryApplyQuickBarWeapon())
            {
                return;
            }

            if (TryApplyBackpackWeapon())
            {
                return;
            }

            ApplyUnarmedFallback();
        }

        private void LoadSkills(ItemDefinition weapon)
        {
            ClearSkills();

            WeaponSkillDefinition? passiveAnimFallback = null;

            foreach (var skill in weapon.GetWeaponSkillDefinitions())
            {
                _skills[skill.SkillId] = skill;
                if (!string.IsNullOrWhiteSpace(skill.ActivationAction))
                {
                    _actionSkillMap[skill.ActivationAction] = skill.SkillId;
                }

                if (skill.SkillType == WeaponSkillType.Passive)
                {
                    ApplySkillEffects(skill, ItemEffectTrigger.OnEquip);
                    // Passive 技能若配置了动画，作为攻击动画回退候选
                    if (passiveAnimFallback == null && !string.IsNullOrWhiteSpace(skill.AnimationName))
                    {
                        passiveAnimFallback = skill;
                    }
                    continue;
                }

                if (_defaultActiveSkill == null || skill.SkillId == DefaultSkillId)
                {
                    _defaultActiveSkill = skill;
                }
            }

            // 只有完全没有主动技能时，才使用 Passive 动画作为回退
            if (_defaultActiveSkill == null && passiveAnimFallback != null)
            {
                _defaultActiveSkill = passiveAnimFallback;
            }

            if (_defaultActiveSkill == null)
            {
                GD.Print($"{Name}: 武器 {weapon.DisplayName} 未定义主动技能，使用基础攻击。");
            }
        }

        private void ClearSkills()
        {
            foreach (var effect in _passiveEffects)
            {
                if (effect != null && effect.PersistOnWeaponSwitch) continue;
                _actor?.EffectController?.RemoveEffect(effect);
            }

            _passiveEffects.Clear();

            // 主动技能效果同样随武器卸载（之前未跟踪导致跨武器残留，如武器A的击退串到武器B）；
            // PersistOnWeaponSwitch 的效果（召唤物/护盾类）保留到自身生命周期结束
            foreach (var effect in _activeSkillEffects)
            {
                if (effect != null && effect.PersistOnWeaponSwitch) continue;
                _actor?.EffectController?.RemoveEffect(effect);
            }

            _activeSkillEffects.Clear();

            _skills.Clear();
            _skillCooldowns.Clear();
            _actionSkillMap.Clear();
            _defaultActiveSkill = null;
        }
        public void ApplyUnarmedFallback()
        {
            if (_actor == null) return;

            ClearSkills();

            if (_fallbackWeaponDefinition == null)
            {
                return;
            }

            WeaponSkillDefinition? passiveAnimFallback = null;

            foreach (var skill in _fallbackWeaponDefinition.GetWeaponSkillDefinitions())
            {
                _skills[skill.SkillId] = skill;

                if (skill.SkillType == WeaponSkillType.Passive)
                {
                    ApplySkillEffects(skill, ItemEffectTrigger.OnEquip);
                    if (passiveAnimFallback == null && !string.IsNullOrWhiteSpace(skill.AnimationName))
                    {
                        passiveAnimFallback = skill;
                    }
                    continue;
                }

                if (_defaultActiveSkill == null || skill.SkillId == DefaultSkillId)
                {
                    _defaultActiveSkill = skill;
                }
            }

            if (_defaultActiveSkill == null && passiveAnimFallback != null)
            {
                _defaultActiveSkill = passiveAnimFallback;
            }
        }

        /// <summary>施加技能效果，返回本次实际挂载的效果列表（供冲刺攻击结束回收）。</summary>
        private List<ActorEffect> ApplySkillEffects(WeaponSkillDefinition skill, ItemEffectTrigger trigger, GameActor? target = null, bool isDashAttack = false)
        {
            var applied = new List<ActorEffect>();
            if (_actor?.EffectController == null)
            {
                return applied;
            }

            // 冲刺攻击效果分流：isDashAttack 且技能配置了 DashEffects 时用专属列表，否则共用 Effects（向后兼容）
            var entries = isDashAttack && skill.DashEffects.Count > 0
                ? skill.DashEffects
                : skill.Effects;

            foreach (var entry in entries)
            {
                if (entry == null) continue;
                var effect = entry.InstantiateEffect();
                if (effect == null) continue;
                if (trigger != ItemEffectTrigger.OnPickup)
                {
                    // 冲刺攻击路径：同 EffectId 的旧实例（如普通攻击的 15% 概率实例）会让
                    // EffectController 按 EffectId 去重刷新旧实例、丢弃新配置（100% 不生效）——
                    // 先移除旧实例，让冲刺专属配置真正生效；普通攻击下次触发会重新施加原配置
                    if (isDashAttack)
                    {
                        var existing = _actor.EffectController.GetEffect(effect.EffectId);
                        if (existing != null && existing != effect)
                        {
                            _actor.EffectController.RemoveEffect(existing);
                            _activeSkillEffects.Remove(existing);
                        }
                    }

                    _actor.ApplyEffect(effect);
                    // 同 ID 刷新会复用原实例，拒绝挂载也不会接管本次新建的场景。
                    if (!IsInstanceValid(effect)) continue;
                    if (effect.GetParent() == null)
                    {
                        effect.Free();
                        continue;
                    }
                    applied.Add(effect);
                    if (skill.SkillType == WeaponSkillType.Passive)
                    {
                        _passiveEffects.Add(effect);
                    }
                    else
                    {
                        _activeSkillEffects.Add(effect);
                        ActiveEffectApplied?.Invoke(entry, effect);
                    }
                }
            }

            return applied;
        }

        private bool IsSkillOffCooldown(WeaponSkillDefinition skill)
        {
            if (skill.CooldownSeconds <= 0) return true;

            if (_skillCooldowns.TryGetValue(skill.SkillId, out var readyTime))
            {
                double now = Time.GetTicksMsec() / 1000.0;
                return now >= readyTime;
            }

            return true;
        }

        private void ArmCooldown(WeaponSkillDefinition skill)
        {
            if (skill.CooldownSeconds <= 0) return;
            double now = Time.GetTicksMsec() / 1000.0;
            _skillCooldowns[skill.SkillId] = now + skill.CooldownSeconds * ResolveCooldownScale();
        }

        private float ResolveCooldownScale()
        {
            if (_cooldownScaleSources.Count == 0) return 1f;
            float scale = 1f;
            foreach (var value in _cooldownScaleSources.Values)
            {
                scale *= MathF.Max(0.01f, value);
            }
            return Mathf.Clamp(scale, 0.05f, 100f);
        }

        private bool TryApplyQuickBarWeapon()
        {
            if (Inventory == null) return false;
            var stack = Inventory.GetSelectedQuickBarStack();
            if (!IsUsableWeaponStack(stack)) return false;

            LoadSkills(stack!.Item);
            return true;
        }

        private bool TryApplyBackpackWeapon()
        {
            if (Inventory == null) return false;
            var stack = Inventory.GetSelectedBackpackStack();
            if (!IsUsableWeaponStack(stack)) return false;

            LoadSkills(stack!.Item);
            return true;
        }

        private static bool IsUsableWeaponStack(InventoryItemStack? stack)
        {
            // CD 中的堆叠不可用作战斗武器（武器在飞行中）→ 跳过，回退空手技能
            return stack != null && !stack.IsEmpty && !stack.IsThrowOnCooldown && stack.Item.ItemId != "empty_item";
        }

        private void SubscribeToQuickBarSignals()
        {
            if (Inventory?.QuickBar == null)
            {
                return;
            }

            if (_currentQuickBar == Inventory.QuickBar)
            {
                return;
            }

            UnsubscribeFromQuickBarSignals();
            _currentQuickBar = Inventory.QuickBar;
            _currentQuickBar.SlotChanged += OnQuickBarSlotChanged;
            _currentQuickBar.InventoryChanged += OnQuickBarInventoryChanged;
        }

        private void UnsubscribeFromQuickBarSignals()
        {
            if (_currentQuickBar == null)
            {
                return;
            }

            _currentQuickBar.SlotChanged -= OnQuickBarSlotChanged;
            _currentQuickBar.InventoryChanged -= OnQuickBarInventoryChanged;
            _currentQuickBar = null;
        }

        private void OnQuickBarAssigned()
        {
            SubscribeToQuickBarSignals();
            ApplyFallbackIfNoWeapon();
        }

        private void OnQuickBarSelectedSlotChanged(int slotIndex)
        {
            ApplyFallbackIfNoWeapon();
        }

        private void OnQuickBarSlotChanged(int slotIndex, string itemId, int quantity)
        {
            if (Inventory != null && slotIndex == Inventory.SelectedQuickBarSlot)
            {
                ApplyFallbackIfNoWeapon();
            }
        }

        private void OnQuickBarInventoryChanged()
        {
            ApplyFallbackIfNoWeapon();
        }

        public void SetCooldownScale(string sourceId, float scale)
        {
            if (string.IsNullOrWhiteSpace(sourceId)) return;
            if (scale <= 0f)
            {
                _cooldownScaleSources.Remove(sourceId);
                return;
            }

            _cooldownScaleSources[sourceId] = scale;
        }

        public void ClearCooldownScale(string sourceId)
        {
            if (string.IsNullOrWhiteSpace(sourceId)) return;
            _cooldownScaleSources.Remove(sourceId);
        }
    }
}

