using System;
using System.Collections.Generic;
using Godot;
using Kuros.Core;
using Kuros.Core.Effects;
using Kuros.Core.Interactions;
using System.Linq;

namespace Kuros.Companions
{
    /// <summary>
    /// P2 支持动作执行器：通过本地白名单应用结构化的支持决策（SupportDecision）。
    /// 负责提示、已装配技能、冷却、护盾、治疗与动作反馈。移动与搬运由任务控制器处理。
    /// 由 AI_Brain（规则/LLM）发出决策，本类校验并执行。
    /// </summary>
    public partial class P2SupportExecutor : Node
    {
        /// <summary>决策成功执行时触发（携带决策 JSON，供调试面板显示）。</summary>
        [Signal] public delegate void DecisionAppliedEventHandler(string decisionJson);
        /// <summary>决策被拒绝时触发（携带拒绝原因）。</summary>
        [Signal] public delegate void DecisionRejectedEventHandler(string reason);
        /// <summary>技能/装备切换时触发（携带新技能 ID 与装备 ID）。</summary>
        [Signal] public delegate void LoadoutChangedEventHandler(string supportSkillId, string equipmentId);

        [ExportCategory("References")]
        /// <summary>P2 总控制器路径（父节点）。</summary>
        [Export] public NodePath CompanionControllerPath { get; set; } = new("..");
        [ExportCategory("Support Execution")]
        [Export] public bool EnableLogging { get; set; }
        [Export(PropertyHint.Range, "0.05,1,0.05")] public float AutoCheckSeconds { get; set; } = .15f;

        [ExportCategory("P2 Loadout")]
        [Export] public P2ProgressionRules? Progression { get; set; }
        public IReadOnlyList<P2SupportSkillDefinition> SupportSkills =>
            Progression?.Skills is { } skills ? skills : Array.Empty<P2SupportSkillDefinition>();
        [Export] public Godot.Collections.Array<P2SupportEquipmentDefinition> SupportEquipments { get; set; } = new();
        [Export] public Godot.Collections.Array<P2SupportSkillDefinition> EquippedSkills { get; set; } = new();
        public string EquippedSupportSkillId => _slots.FirstOrDefault(s => s != null)?.SkillId ?? "";
        [Export] public string EquippedEquipmentId { get; set; } = string.Empty;
        [Export] public bool AllowLoadoutChanges { get; set; }

        private P2CompanionController? _companionController; // P2 总控制器
        private P2DialogueController? _dialogue => _companionController?.Dialogue;
        internal P2CompanionController Actor => _companionController!;
        internal SamplePlayer Player => _player!;
        private global::SamplePlayer? _player;               // 玩家引用（治疗/护盾目标）

        // ── 状态/统计暴露（供 P2DebugPanel 显示） ──
        /// <summary>最近应用的决策 JSON。</summary>
        public string LastAppliedDecisionJson { get; private set; } = string.Empty;
        /// <summary>最近拒绝原因。</summary>
        public string LastRejectedReason { get; private set; } = string.Empty;
        /// <summary>最近意图名。</summary>
        public string LastIntent { get; private set; } = string.Empty;
        /// <summary>最近决策时间戳。</summary>
        public ulong LastDecisionAtMs { get; private set; }
        /// <summary>最近执行结果（none/applied/rejected）。</summary>
        public string LastResult { get; private set; } = "none";
        /// <summary>最近执行的动作细节。</summary>
        public string LastActionDetail { get; private set; } = string.Empty;
        /// <summary>累计决策请求数。</summary>
        public ulong TotalDecisionRequests { get; private set; }
        /// <summary>累计成功执行数。</summary>
        public ulong TotalDecisionApplied { get; private set; }
        /// <summary>累计拒绝数。</summary>
        public ulong TotalDecisionRejected { get; private set; }
        /// <summary>护盾累计吸收的伤害。</summary>
        public int TotalShieldAbsorbedDamage { get; internal set; }
        /// <summary>技能累计治疗量。</summary>
        public int TotalHealFromSkills { get; internal set; }

        private P2SupportSkillDefinition?[] _slots = Array.Empty<P2SupportSkillDefinition?>();
        private readonly Dictionary<string, double> _readyAt = new(StringComparer.OrdinalIgnoreCase);
        private double _clock, _nextCheck;
        private bool _casting;

        public override void _Ready()
        {
            ResolveDependencies();
            _slots = new P2SupportSkillDefinition?[P2Progress.SlotCount];
            for (int i = 0; i < Math.Min(_slots.Length, EquippedSkills.Count); i++)
            {
                var definition = EquippedSkills[i];
                if (definition != null && (definition.Handler == null || !SetSlot(i, definition.CreateSkill(""))))
                    GD.PushWarning($"无效或重复的同伴技能 {definition.SkillId}，槽位 {i+1} 留空");
            }
        }

        internal void ResetStandaloneSession()
        {
            _readyAt.Clear();
            if (_companionController?.Player is { } player) player.StandaloneRevivals.Clear();
        }

        internal void ApplyRunLoadout(P2ProgressionRules rules, P2Progress progress)
        {
            ReleaseAll();
            Progression = rules;
            AllowLoadoutChanges = false;
            _slots = new P2SupportSkillDefinition?[progress.Slots];
            UpdatePickupRegistration();
            for (int i = 0; i < _slots.Length; i++)
            {
                string id = progress.SkillAt(i);
                if (progress.Unlocked.ContainsKey(id) && rules.Find(id) is { } definition)
                    SetSlot(i, definition.CreateSkill(progress.Form(id)));
            }
            EmitSignal(SignalName.LoadoutChanged, EquippedSupportSkillId, EquippedEquipmentId);
        }

        public override void _ExitTree()
        {
            SetPickupHighlight(false);
            ReleaseAll();
            _readyAt.Clear();
            if (IsInstanceValid(_player) && _player!.RequestRevival == Revive) _player.RequestRevival = null;
            if (IsInstanceValid(_player) && _player!.RequestFlightRescue == Rescue) _player.RequestFlightRescue = null;
            _player = null;
            _companionController = null;
        }

        // ── Loadout 查询接口（供 P2LoadoutPanel 使用） ──

        /// <summary>获取可用技能列表。</summary>
        public IReadOnlyList<P2SupportSkillDefinition> GetSupportSkills() => SupportSkills;

        /// <summary>获取可用装备列表。</summary>
        public Godot.Collections.Array<P2SupportEquipmentDefinition> GetSupportEquipments() => SupportEquipments;

        /// <summary>获取当前装备技能 ID。</summary>
        public string GetEquippedSupportSkillId() => EquippedSupportSkillId;
        public string? EquippedSkillName => FindSkillById(EquippedSupportSkillId)?.DisplayName;

        /// <summary>获取当前装备 ID。</summary>
        public string GetEquippedEquipmentId() => EquippedEquipmentId;

        // 玩家可能先于同伴离树，面板仍会在这一帧读取两项状态。
        private ChargeShieldController? ActiveShield => Core.Interactions.WorldInteractionFocus.Valid(_player)
            ? ChargeShieldController.Find(_player!) : null;

        /// <summary>获取当前护盾剩余次数（无护盾返回 0）。</summary>
        public int GetActiveShieldPoints()
            => ActiveShield?.Charges ?? 0;

        /// <summary>获取免疫窗口或未受击护盾的剩余秒数，无限时护盾返回 0。</summary>
        public float GetShieldRemainingSeconds()
            => ActiveShield?.RemainingSeconds ?? 0f;

        /// <summary>获取当前装备技能的剩余冷却（秒）。</summary>
        public float GetSupportSkillCooldownRemainingSeconds()
        {
            var skill = FindSkillById(EquippedSupportSkillId);
            return GetSupportSkillCooldownRemainingSeconds(skill);
        }

        /// <summary>获取指定技能的剩余冷却（秒）。</summary>
        public float GetSupportSkillCooldownRemainingSeconds(string skillId)
        {
            var skill = FindSkillById(skillId);
            return GetSupportSkillCooldownRemainingSeconds(skill);
        }

        private float GetSupportSkillCooldownRemainingSeconds(P2SupportSkillDefinition? skill)
        {
            return skill != null && _readyAt.TryGetValue(skill.SkillId, out var end)
                ? (float)Math.Max(0, end - _clock) : 0;
        }

        /// <summary>获取当前装备的治疗倍率（最小 0.1）。</summary>
        public float GetCurrentHealPowerMultiplier()
        {
            var equipment = FindEquipmentById(EquippedEquipmentId);
            if (equipment == null)
            {
                return 1f;
            }

            return Mathf.Max(0.1f, equipment.HealPowerMultiplier);
        }

        /// <summary>切换装备技能（无效 ID 返回 false）。</summary>
        public bool EquipSupportSkill(string skillId) => EquipSlot(0, skillId);
        public int AvailableSlots => _slots.Length;
        public P2SupportSkillDefinition? GetSlot(int index) => (uint)index < _slots.Length ? _slots[index] : null;

        public bool EquipSlot(int index, string skillId)
        {
            if (!AllowLoadoutChanges || _casting) return false;
            var definition = Progression?.Find(skillId);
            if (definition == null && !string.IsNullOrEmpty(skillId)) return false;
            if (definition != null && GetSlot(index)?.SkillId == definition.SkillId) return true;
            var skill = definition?.CreateSkill("");
            if (!SetSlot(index, skill)) return false;
            EmitSignal(SignalName.LoadoutChanged, EquippedSupportSkillId, EquippedEquipmentId);
            return true;
        }

        private bool SetSlot(int index, P2SupportSkillDefinition? skill)
        {
            if ((uint)index >= _slots.Length || skill != null && (skill.Handler == null
                || string.IsNullOrWhiteSpace(skill.SkillId) || !float.IsFinite(skill.CastRange) || skill.CastRange < 0
                || !float.IsFinite(skill.CooldownSeconds) || skill.CooldownSeconds < 0
                || _slots.Any(other => other != null && other != _slots[index] &&
                    string.Equals(other.SkillId, skill.SkillId, StringComparison.OrdinalIgnoreCase)))) return false;
            var old = _slots[index];
            _slots[index] = skill;
            if (old != null && old != skill) ReleaseAll(old);
            UpdatePickupRegistration();
            return true;
        }

        /// <summary>切换装备（无效 ID 返回 false）。</summary>
        public bool EquipSupportEquipment(string equipmentId)
        {
            if (!AllowLoadoutChanges || FindEquipmentById(equipmentId) == null)
            {
                return false;
            }

            EquippedEquipmentId = equipmentId;
            EmitSignal(SignalName.LoadoutChanged, EquippedSupportSkillId, EquippedEquipmentId);
            return true;
        }

        /// <summary>
        /// 执行一条支持决策（意图白名单入口）。
        /// 未知意图拒绝；每意图的成功/拒绝都会记录统计并发出信号。
        /// </summary>
        public bool TryExecute(SupportDecision decision)
        {
            ResolveDependencies();
            TotalDecisionRequests++;

            if (!WorldInteractionFocus.Valid(_companionController))
            {
                TotalDecisionRejected++;
                LastResult = "rejected";
                EmitSignal(SignalName.DecisionRejected, "companion controller not available");
                return false;
            }

            if (decision == null || !decision.IsValid)
            {
                TotalDecisionRejected++;
                LastResult = "rejected";
                EmitSignal(SignalName.DecisionRejected, "invalid support decision");
                return false;
            }

            string intent = decision.Intent.Trim().ToLowerInvariant();
            LastIntent = intent;
            LastDecisionAtMs = Time.GetTicksMsec();
            if (!_companionController!.IsCompanionAvailable ||
                (intent != "trigger_support_skill" && _companionController.Tasks is { BlocksSupport: true })
                || WorldInteractionFocus.Suspended(this))
            {
                Reject(intent, "companion busy or unavailable");
                return false;
            }
            switch (intent)
            {
                case "show_hint":
                    // 预定义 Dialogic 气泡（hintKey 对应 p2_hint.dtl 的 label）
                    _dialogue?.PushHint(decision.Message);
                    if (EnableLogging)
                    {
                        GD.Print($"[P2SupportExecutor] applied show_hint: {decision.Message}");
                    }
                    LastAppliedDecisionJson = decision.ToJson(pretty: false);
                    LastRejectedReason = string.Empty;
                    LastResult = "applied";
                    LastActionDetail = decision.Message;
                    TotalDecisionApplied++;
                    EmitSignal(SignalName.DecisionApplied, decision.ToJson(pretty: false));
                    return true;

                case "show_hint_raw":
                    // 动态文本气泡（运行时生成，不依赖 dtl）
                    _dialogue?.PushHintDirect(decision.Message);
                    if (EnableLogging)
                    {
                        GD.Print($"[P2SupportExecutor] applied show_hint_raw: {decision.Message}");
                    }
                    LastAppliedDecisionJson = decision.ToJson(pretty: false);
                    LastRejectedReason = string.Empty;
                    LastResult = "applied";
                    LastActionDetail = decision.Message;
                    TotalDecisionApplied++;
                    EmitSignal(SignalName.DecisionApplied, decision.ToJson(pretty: false));
                    return true;

                case "hold":
                    // 无动作（等待）
                    LastAppliedDecisionJson = decision.ToJson(pretty: false);
                    LastRejectedReason = string.Empty;
                    LastResult = "applied";
                    LastActionDetail = "hold";
                    TotalDecisionApplied++;
                    EmitSignal(SignalName.DecisionApplied, decision.ToJson(pretty: false));
                    return true;

                case "trigger_support_skill":
                    var skill = EquippedSkillFor(decision.Target);
                    if (skill?.AllowDecisionBridge != true || skill.Handler?.ManualOnly != false)
                    {
                        Reject(intent, "该技能未授权自动决策");
                        return false;
                    }
                    return Cast(new(skill, skill.DisplayName, Actor.GlobalPosition), decision);

                case "move_to":
                case "fetch_weapon":
                    Reject(intent, "requires an explicit companion command and target");
                    return false;

                default:
                    // 白名单外意图拒绝
                    LastRejectedReason = $"intent '{intent}' is not in whitelist";
                    LastResult = "rejected";
                    LastActionDetail = intent;
                    TotalDecisionRejected++;
                    EmitSignal(SignalName.DecisionRejected, $"intent '{intent}' is not in whitelist");
                    return false;
            }
        }

        /// <summary>统一拒绝处理：记录统计并发出 DecisionRejected 信号。</summary>
        private void Reject(string intent, string reason)
        {
            LastRejectedReason = reason;
            LastResult = "rejected";
            LastActionDetail = intent;
            TotalDecisionRejected++;
            EmitSignal(SignalName.DecisionRejected, reason);
        }

        public bool HasEquippedSkill(string type) => EquippedSkillFor(type) != null;

        private P2SupportSkillDefinition? EquippedSkillFor(string? requested)
        {
            if (string.IsNullOrWhiteSpace(requested)) return null;
            var exact = _slots.FirstOrDefault(s => s != null && string.Equals(s.SkillId, requested, StringComparison.OrdinalIgnoreCase));
            if (exact != null) return exact;
            var matches = _slots.Where(s => s != null && s.GetSkillTypeNormalized() == requested).ToArray();
            return matches.Length == 1 ? matches[0] : null;
        }

        private P2SupportSkillDefinition? FindSkillById(string skillId) =>
            _slots.FirstOrDefault(s => s != null &&
                string.Equals(s.SkillId, skillId, StringComparison.OrdinalIgnoreCase)) ?? Progression?.Find(skillId);

        /// <summary>按装备 ID 查找装备（忽略大小写）。</summary>
        private P2SupportEquipmentDefinition? FindEquipmentById(string equipmentId)
        {
            if (string.IsNullOrWhiteSpace(equipmentId))
            {
                return null;
            }

            for (int i = 0; i < SupportEquipments.Count; i++)
            {
                var equipment = SupportEquipments[i];
                if (equipment == null || string.IsNullOrWhiteSpace(equipment.EquipmentId))
                {
                    continue;
                }

                if (string.Equals(equipment.EquipmentId, equipmentId, StringComparison.OrdinalIgnoreCase))
                {
                    return equipment;
                }
            }

            return null;
        }

        internal void ResolveDependencies()
        {
            if (!WorldInteractionFocus.Valid(_companionController))
                _companionController = GetNodeOrNull<P2CompanionController>(CompanionControllerPath);
            var current = _companionController?.Player;
            if (_player != current && IsInstanceValid(_player) && _player!.RequestFlightRescue == Rescue)
                _player.RequestFlightRescue = null;
            if (_player != current && IsInstanceValid(_player) && _player!.RequestRevival == Revive)
                _player.RequestRevival = null;
            _player = current;
            if (_player != null && _companionController?.Tasks?.Skills == this)
                _player.RequestRevival ??= Revive;
            if (_player != null && _companionController?.Tasks?.Skills == this && _player.RequestFlightRescue == null)
                _player.RequestFlightRescue = Rescue;
        }
    }
}
