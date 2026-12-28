using System.Collections.Generic;
using Godot;
using Kuros.Actors.Enemies.States;
using Kuros.Core;
using Kuros.Core.Events;
using Kuros.Fx;

namespace Kuros.Actors.Enemies.Attacks
{
    /// <summary>
    /// 攻击特效生成时机
    /// </summary>
    public enum EffectSpawnTiming
    {
        /// <summary>继承模板级 SpawnTiming（AttackEffectEntry 未显式配置时）。注意：-1 不影响已序列化的 0/1/2 旧值。</summary>
        Inherit = -1,
        /// <summary>进入 Warmup（预热开始）时生成。追加在末尾：不改变已有 0/1/2 的序列化值。</summary>
        OnWarmup,
        OnActive,
        OnAnimationHit,
        OnRecovery
    }

    /// <summary>
    /// 特效朝向翻转模式（AttackEffectEntry 配置用）：Inherit = 继承模板 FlipEffectWithFacing（bool 无法表达"未配置"）。
    /// </summary>
    public enum FacingFlipMode
    {
        Inherit = 0,
        Flip = 1,
        NoFlip = 2
    }

    /// <summary>
    /// 多锚点选择模式（AttackEffectEntry 配置用）：Sequence = 依次轮换（默认，历史行为）；
    /// Random = 每次生成在**解析成功**的锚点中随机挑一个（某关卡缺该 marker 时自动跳过，不会静默回退敌人原点）。
    /// </summary>
    public enum SpawnMarkerSelectMode
    {
        Sequence,
        Random
    }

    /// <summary>
    /// 特效生命周期绑定（AttackEffectEntry 配置用）：由攻击模板在对应阶段结束时销毁特效，
    /// 替代固定 Duration——适配阶段时长不固定（Hold 挂起等）的场景。None = 特效自行管理（默认）。
    /// 攻击被打断（Cancel）时所有绑定特效统一销毁。
    /// </summary>
    public enum EffectLifecycleBinding
    {
        None,
        /// <summary>Warmup 结束（进 Active）时销毁——如蓄力预警在出手瞬间消失。</summary>
        OnWarmupEnd,
        /// <summary>Active 结束（进 Recovery）时销毁——如挥击光效在收招时消失。</summary>
        OnActiveEnd,
        /// <summary>Recovery 结束（回 Idle）时销毁——如收招残留特效在攻击结束时消失。</summary>
        OnRecoveryEnd,
    }

    /// <summary>
    /// 击退生效轴（Flags，模板级配置）：未勾选的轴分量归零后再归一化——默认全轴（现状）。
    /// None（都不勾）= 不施加击退。
    /// </summary>
    [System.Flags]
    public enum KnockbackAxis
    {
        X = 1,
        Y = 2,
    }

    /// <summary>
    /// 基础敌人攻击模板。封装预热-生效-恢复的攻击流程，并提供可重写的钩子。
    /// 继承此类即可快速实现不同的攻击类型（近战、投射、范围等）。
    /// </summary>
    public partial class EnemyAttackTemplate : Node
    {
        internal enum AttackPhase
        {
            Idle,
            Warmup,
            Active,
            Recovery
        }

        [ExportCategory("Meta")]
        [Export] public string AttackName = "DefaultAttack";

        [ExportCategory("Timing (s)")]
        [Export(PropertyHint.Range, "0,30,0.01")] public float WarmupDuration = 0.2f;
        /// <summary>预热动作的原片时长。指定后按实际预热时间同步缩放动作和挂点特效，零保留各自原速。</summary>
        [Export(PropertyHint.Range, "0,30,0.01")] public float WarmupClipDuration { get; set; }
        internal float WarmupPlaybackRate => WarmupClipDuration > 0 && WarmupDuration > 0
            ? WarmupClipDuration / WarmupDuration : 1f;
        /// <summary>仅在招式实际进入有时长的预热段时提示。可为非攻击性招式关闭。</summary>
        [Export] public bool EnableWarmupWarning { get; set; } = true;
        /// <summary>默认从敌人所在位置发出。远端蓄力可以指定该招式的受威胁位置。</summary>
        [Export] public Node2D? WarmupWarningSource { get; set; }
        [Export(PropertyHint.Range, "0,30,0.01")] public float ActiveDuration = 0.15f;
        [Export(PropertyHint.Range, "0,30,0.01")] public float RecoveryDuration = 0.35f;
        [Export(PropertyHint.Range, "0,60,0.1")] public float CooldownDurationMultiplier = 1.0f;
        // 部署倍率独立于招式本身的动态倍率。只影响冷却，不缩放攻击阶段、动画或支援读条。
        internal float DeploymentCooldownRate { get; set; } = 1f;

        [ExportCategory("Combat")]
        [Export(PropertyHint.Range, "0,10,0.1")] public float DamageMultiplier = 1.0f;
        [Export(PropertyHint.Range, "0,180,1")] public float MaxAllowedAngleToPlayer = 135.0f;
        [Export] public string AnimationName = "animations/attack";
        /// <summary>可选接触/攻击盒；留空不使用，不回退敌人根区域。</summary>
        [Export] public NodePath AttackAreaPath = new NodePath();
        /// <summary>伤害结算区（可选）：本招伤害落在这块 Area2D 上。
        /// 未配置 = 不执行本体区域伤害；投射物/接触伤害由各自逻辑处理。</summary>
        [Export] public NodePath DamageAreaPath = new NodePath();
        /// <summary>可选触发区：配置后统一限制选招和起手，留空不限制。无效路径禁止起手。</summary>
        [Export] public NodePath TriggerAreaPath = new NodePath();
        [Export(PropertyHint.Flags, "Player,Enemy,WorldItem")]
        public TargetableFactions TargetableFactions = TargetableFactions.Player | TargetableFactions.WorldItem;
        /// <summary>是否允许攻击者的攻击命中自身。独立于阵营筛选，默认关闭。</summary>
        [Export] public bool AllowSelfDamage { get; set; } = false;

        [ExportCategory("Knockback")]
        /// <summary>击退位移距离（像素）——位移在 KnockbackDuration 内匀减速滑完。</summary>
        [Export(PropertyHint.Range, "0,2000,1")] public float KnockbackDistance = 0f;
        /// <summary>击退位移时长（秒）——由攻击方决定，不受受击方动画时序影响。</summary>
        [Export(PropertyHint.Range, "0.01,2,0.01")] public float KnockbackDuration = 0.18f;
        /// <summary>击退方向来源：false（默认）= 玩家位置 − 敌人位置（"从敌人体向外推"）；
        /// true = 玩家 HitArea 中心 − 攻击区形状中心（"从被打中那一块的形状中心向外推"——
        /// 大范围/长条攻击区用它更贴手感，如横扫、激光墙）。</summary>
        [Export] public bool KnockbackFromHitPosition = false;
        /// <summary>击退生效轴（默认全轴 = 现状）：未勾选的轴分量归零后再归一化——勾单轴即"固定轴击退"
        /// （如砸地只推 Y、横扫只推 X，不会斜着飞）。过滤后主方向为零（如仅 X 轴但目标在正上/正下方）
        /// 时回退"过滤后的朝向向量"；仍为零（轴向配置与回退不匹配）则不施加击退。</summary>
        [Export(PropertyHint.Flags, "X,Y")] public KnockbackAxis KnockbackAxes = KnockbackAxis.X | KnockbackAxis.Y;

        [ExportCategory("Animation Sync")]
        [Export] public bool RequireAnimationHitTrigger = false;
        [Export] public bool AllowMultipleAnimationHits = false;

        [ExportCategory("Effect Resistance")]
        /// <summary>
        /// 攻击期间赋予敌人的免疫集合。<br/>
        /// 阶段霸体与阶段坠落免疫按当前阶段读取，不作为全程免疫写入 ActiveImmunities。
        /// 不提供整招 Fall 选项；Flags 显式指定位值，以保留枚举中的空缺位。
        /// </summary>
        [Export(PropertyHint.Flags, "Stun:1,ForcedMovement:2,SpeedSlow:4,WarmupSuperArmor:8,ActiveSuperArmor:16,RecoverySuperArmor:32,ThrowableDamage:128,NonThrowableDamage:256,WarmupFallImmunity:1024,ActiveFallImmunity:2048,RecoveryFallImmunity:4096")]
        public ImmunityFlags GrantedImmunities = ImmunityFlags.None;

        /// <summary>供坠落控制器只读查询；排队、结束和取消后的 Idle 均不提供阶段免疫。</summary>
        public virtual bool ProvidesFallImmunity => _phase switch
        {
            AttackPhase.Warmup => (GrantedImmunities & ImmunityFlags.WarmupFallImmunity) != 0,
            AttackPhase.Active => (GrantedImmunities & ImmunityFlags.ActiveFallImmunity) != 0,
            AttackPhase.Recovery => (GrantedImmunities & ImmunityFlags.RecoveryFallImmunity) != 0,
            _ => false
        };

        [ExportCategory("Damage Interrupt")]
        /// <summary>
        /// 受伤眩晕打断（霸体反制机制）：攻击期间自身受伤时，中断当前攻击并切入 Frozen（眩晕）。
        /// 注意是"自己受伤 → 自己眩晕"，不是命中眩晕目标。
        /// 总开关；各阶段是否触发由下方三个阶段开关细分。
        /// </summary>
        [Export] public bool StunInterruptOnDamage = false;
        /// <summary>Warmup 阶段受伤进入眩晕（StunInterruptOnDamage=true 时生效）。</summary>
        [Export] public bool StunDuringWarmup = true;
        /// <summary>Active 阶段受伤进入眩晕。</summary>
        [Export] public bool StunDuringActive = true;
        /// <summary>Recovery 阶段受伤进入眩晕。</summary>
        [Export] public bool StunDuringRecovery = true;
        /// <summary>受伤眩晕时长（秒）。</summary>
        [Export(PropertyHint.Range, "0.1,10,0.1")] public float DamageTakenFrozenDuration = 1.5f;
        /// <summary>
        /// 触发眩晕打断的伤害类型过滤（Flags）：默认 All（任何伤害都触发，原行为）；
        /// 选中特定类型后，仅该伤害类型命中才进入眩晕（如只吃投掷伤害的敌人）。
        /// </summary>
        [Export(PropertyHint.Flags, "直接攻击,投掷类,区域效果,暴击追加,效果追加")]
        public DamageSourceFilter InterruptDamageSources { get; set; } = DamageSourceFilter.All;

        [ExportCategory("Damage Interrupt Slow-Mo")]
        /// <summary>受伤眩晕打断触发时开启全场时间减缓（Engine.TimeScale）并把镜头聚焦到被眩晕的敌人。仅 StunInterruptOnDamage=true 时生效。</summary>
        [Export] public bool EnableInterruptSlowMo = false;
        /// <summary>时间减缓倍率（1 = 正常；0.3 = 30%）。</summary>
        [Export(PropertyHint.Range, "0.05,1,0.05")] public float SlowMoTimeScale = 0.3f;
        /// <summary>减缓持续时长（真实秒，眩晕计时随 TimeScale 同步减缓不会跑完）。</summary>
        [Export(PropertyHint.Range, "0.1,5,0.1")] public float SlowMoDuration = 1.0f;
        /// <summary>聚焦期间的镜头缩放（轻微拉近；0 = 只平移不拉近）。结束瞬时恢复触发瞬间的区域 Zoom（如 0.43）。</summary>
        [Export(PropertyHint.Range, "0,1,0.01")] public float InterruptFocusZoom = 0.6f;

        [ExportCategory("Collision Override")]
        [Export] public bool IgnoreEnemyCollisionDuringAttack = false;
        [Export(PropertyHint.Range, "1,32,1")] public int EnemyCollisionLayerIndex = 2;

        [ExportCategory("Faction Collision Layers")]
        [Export(PropertyHint.Range, "1,32,1")] public int PlayerCollisionLayer = 3;
        [Export(PropertyHint.Range, "1,32,1")] public int EnemyCollisionLayer = 2;
        [Export(PropertyHint.Range, "1,32,1")] public int WorldItemCollisionLayer = 1;

        [ExportCategory("Effect")]
        [Export] public Godot.Collections.Array<AttackEffectEntry> Effects { get; set; } = new();

        protected SampleEnemy Enemy { get; private set; } = null!;
        protected SamplePlayer? Player => Enemy.PlayerTarget;
        protected Area2D? AttackArea { get; private set; }
        /// <summary>显式伤害结算区，未配置为 null，不产生本体区域伤害。</summary>
        protected Area2D? DamageArea { get; private set; }
        /// <summary>触发判定区：**仅在 TriggerAreaPath 配置时非空**（未配置 = 不额外限制，见 <see cref="IsPlayerInTriggerArea"/>）。</summary>
        protected Area2D? TriggerArea { get; private set; }

        private AttackPhase _phase = AttackPhase.Idle;
        /// <summary>当前所处阶段，仅供控制器在打断时判断子攻击所处阶段。</summary>
        internal AttackPhase CurrentPhase => _phase;
        private float _phaseTimer = 0.0f;
        /// <summary>与动作倍率、打断共用阶段时钟，供蓄力期间的位移计算制动时间。</summary>
        protected float WarmupRemaining => _phase == AttackPhase.Warmup ? Mathf.Max(_phaseTimer, 0f) : 0f;
        private float _cooldownTimer = 0.0f;
        protected bool _animationHitReady = false;
        private bool _pendingAnimationHitFromWarmup;
        private bool? _previousIgnoreHitStateOnDamage;
        private ImmunityFlags? _previousImmunities;
        private uint _cachedCollisionMask;
        private bool _hasCollisionMaskOverride;
        private uint _cachedAttackAreaMask;
        private bool _hasAttackAreaMaskOverride;
        private uint _cachedDamageAreaMask;
        private bool _hasDamageAreaMaskOverride;
        private int _spawnMarkerIndex;
        private readonly System.Collections.Generic.HashSet<Area2D> _customAreaOverrides = new();
        // 生命周期绑定特效（entry.LifecycleBinding != None）：阶段结束时由模板销毁
        private readonly List<(Node2D fx, EffectLifecycleBinding binding)> _boundEffects = new();
        // 同上，ActorEffect（挂到敌人 EffectController 的 Buff/Debuff 类效果）：阶段结束时移除
        private readonly List<(Kuros.Core.Effects.ActorEffect fx, EffectLifecycleBinding binding)> _boundActorEffects = new();

        public bool IsRunning => _phase != AttackPhase.Idle;
        /// <summary>当前招式的动作时间倍率。只推进动作、攻击位移与同步表现，冷却和独立弹体仍使用世界时间。</summary>
        public virtual float ActionRate => Mathf.Max(Enemy?.AttackSpeedMultiplier ?? 1f, .01f);
        public bool IsOnCooldown => _cooldownTimer > 0.0f;
        public float CooldownRemaining => Mathf.Max(_cooldownTimer, 0.0f);

        public int GetDamage()
        {
            if (Enemy == null) return 0;
            return Mathf.RoundToInt(Enemy.AttackDamage * DamageMultiplier);
        }

        public float GetCooldown()
        {
            if (Enemy == null) return 0f;
            return Enemy.AttackCooldown * CooldownDurationMultiplier * DeploymentCooldownRate;
        }

        public virtual void Initialize(SampleEnemy enemy)
        {
            Enemy = enemy;

            // 三个可选区域独立解析，留空即不使用。
            AttackArea = ResolveArea(AttackAreaPath);

            DamageArea = ResolveArea(DamageAreaPath);
            TriggerArea = ResolveArea(TriggerAreaPath);
            WarnIfAreaMismatch();
            if (RequiresAttackArea && AttackArea == null)
                GD.PushWarning($"[{Name}] 本接触攻击需要显式 AttackAreaPath，缺失时禁止起手。");

            OnInitialized();
        }

        /// <summary>按路径取 Area2D：先在模板自身下找，再在敌人根节点下找（兼容两种配置习惯）。
        /// 路径为空或找不到均返回 null，不借用其他区域。</summary>
        protected Area2D? ResolveArea(NodePath? path)
        {
            if (path == null || path.IsEmpty) return null;
            var area = GetNodeOrNull<Area2D>(path) ?? Enemy?.GetNodeOrNull<Area2D>(path);
            return area;
        }

        /// <summary>玩家是否在"触发判定区"内：未配置 TriggerAreaPath → 恒 true（不额外限制）。
        /// 两种区域写法都认：<br/>
        /// ①**检测区**（CDet/ADet：collision_mask 指向玩家**身体**层）→ <see cref="Area2D.OverlapsBody"/>；<br/>
        /// ②**受击/攻击区**（mask 指向玩家 **HitArea** 层）→ <see cref="GameActor.IsHitByArea"/>。<br/>
        /// 只判前者会漏掉后者的配置，只判后者会漏掉前者（GameActor 有 HitArea 时 IsHitByArea 只看 HitArea 重叠，
        /// 检测区的 body 层掩码对它无效）——两边都试才不会出现"配置正确却永远不触发"。
        /// 公共选招和起手入口统一调用；远程/召唤可留空以取消此限制。</summary>
        protected bool IsPlayerInTriggerArea()
        {
            if (TriggerAreaPath == null || TriggerAreaPath.IsEmpty) return true;
            if (!GodotObject.IsInstanceValid(TriggerArea)) return false;
            if (Enemy.CombatProfile == null && Player == null) return false;
            return Enemy.TargetOverlaps(TriggerArea);
        }

        /// <summary>诊断（一次性提示，不影响运行）：区域路径解析不到、或解析结果与敌人根节点 AttackArea 不同时各打一行，
        /// 便于对照"哪一招的区域没生效/不是根区"（伤害落在 DamageArea；触发/掩码按各自解析结果）。</summary>
        private void WarnIfAreaMismatch()
        {
            WarnIfPathUnresolved(AttackAreaPath, nameof(AttackAreaPath));
            WarnIfPathUnresolved(DamageAreaPath, nameof(DamageAreaPath));
            WarnIfPathUnresolved(TriggerAreaPath, nameof(TriggerAreaPath));

        }

        /// <summary>路径配了却解析不到 Area2D：警告并禁止选招/起手。
        /// 三个区域字段统一走 <see cref="ResolveArea"/>：先按模板节点、再按敌人根节点，所以
        /// `../../../../Sprite2D/Xxx`（相对模板）与 `Sprite2D/Xxx`（相对敌人根）两种写法都吃。</summary>
        private void WarnIfPathUnresolved(NodePath? path, string label)
        {
            if (path == null || path.IsEmpty || Enemy == null) return;
            if (ResolveArea(path) != null) return;

            GD.PushWarning($"[{Name}] {label}=\"{path}\" 解析不到 Area2D，禁止选招和起手，不使用兜底区域"
                + "（该字段先按模板节点、再按敌人根节点解析；确认路径真的指向某个区域节点）");
        }

        protected virtual void OnInitialized() { }

        protected virtual bool RequiresAttackArea => false;
        /// <summary>仅对已经运行的攻击生效：外层 Attack 状态是否忽略玩家离开检测/攻击区。</summary>
        public virtual bool ContinueOutsidePlayerRange => false;
        private bool AreasValid() => (!RequiresAttackArea || GodotObject.IsInstanceValid(AttackArea)) && AreaValid(AttackAreaPath, AttackArea)
            && AreaValid(DamageAreaPath, DamageArea) && AreaValid(TriggerAreaPath, TriggerArea);
        private static bool AreaValid(NodePath? path, Area2D? area)
            => path == null || path.IsEmpty || GodotObject.IsInstanceValid(area) && !area!.IsQueuedForDeletion();

        // 部署没有合法目标时不能排队或起手，即使招式未配置触发区也不能退回真实玩家。
        private bool TargetAllowsAttack() => Enemy.CombatProfile != null
            ? Enemy.CombatTarget != null
            : Enemy.Distracted || Player is not { IsDowned: true };

        // 非虚入口：子类只能扩展 Core，不能跳过公共区域规则。
        public bool IsPlayerInDetectionRange() => Enemy != null && !Enemy.IsDeadOrDying && !Enemy.IsDead
            && Enemy is not EnemyF1RogueAITurret { IsAIShutdown: true }
            && TargetAllowsAttack()
            && AreasValid() && IsPlayerInTriggerArea() && IsPlayerInDetectionRangeCore();
        protected virtual bool IsPlayerInDetectionRangeCore() => true;

        public bool CanStart()
        {
            if (Enemy is EnemyF1RogueAITurret { IsAIShutdown: true }) return false;
            if (Enemy == null || Enemy.IsDeadOrDying || Enemy.IsDead || IsRunning || IsOnCooldown) return false;
            if (!TargetAllowsAttack()) return false;
            if (!AreasValid() || !IsPlayerInTriggerArea()) return false;
            return CanStartCore();
        }

        protected virtual bool CanStartCore()
        {
            if (Enemy == null || Enemy.CombatTarget == null) return false;
            if (Enemy.IsDeathSequenceActive || Enemy.IsDead) return false;
            if (IsRunning || IsOnCooldown) return false;

            if (!Enemy.IsPlayerWithinDetectionRange())
            {
                return false;
            }

            Vector2 toPlayer = Enemy.GetDirectionToPlayer();
            if (toPlayer == Vector2.Zero) return false;

            Vector2 facing = Enemy.FacingRight ? Vector2.Right : Vector2.Left;
            float angle = Mathf.RadToDeg(facing.AngleTo(toPlayer));
            return angle <= MaxAllowedAngleToPlayer;
        }

        public bool TryStart()
        {
            if (!CanStart() || !TryPrepareStart()) return false;

            _animationHitReady = false;
            _pendingAnimationHitFromWarmup = false;
            _spawnMarkerIndex = 0;

            OnAttackStarted();
            SetPhase(AttackPhase.Warmup);
            return true;
        }

        /// <summary>在起手前提交可失败的准备工作。失败时不进入 Warmup。</summary>
        protected virtual bool TryPrepareStart() => true;

        public void Tick(double delta)
        {
            if (_cooldownTimer > 0.0f)
            {
                _cooldownTimer -= (float)delta;
            }

            if (_phase == AttackPhase.Idle) return;

            _phaseTimer -= (float)delta * ActionRate;
            if (_phaseTimer <= 0.0f)
            {
                AdvancePhase();
            }
        }

        public void Cancel(bool clearCooldown = false)
        {
            if (_phase != AttackPhase.Idle)
            {
                SetPhase(AttackPhase.Idle); // OnAttackFinished 会设置 _cooldownTimer = CooldownDuration
            }

            if (clearCooldown)
            {
                _cooldownTimer = 0.0f;
                Enemy.AttackTimer = 0.0f;
            }
        }

        public override void _ExitTree()
        {
            _dashBounds?.Dispose();
            _dashBounds = null;
            if (_phase == AttackPhase.Warmup) CombatFeedbackEvents.SetWarning(this, null);
            Enemy?.UnregisterDamageInterrupt(this);
            RestoreEnemyCollisionMask();
            RestoreAttackAreaMask();
            // 兜底：模板销毁时清理绑定特效（如敌人死亡未走正常攻击结束路径）
            DestroyAllBoundEffects();
            base._ExitTree();
        }

        // ── 受伤眩晕打断（StunInterruptOnDamage）─────────────────────────────

        internal bool CanInterruptWith(GameActor target, DamageSource source)
            => target == Enemy && IsRunning && Enemy != null
                && InterruptDamageSources.Matches(source) && IsStunEnabledForCurrentPhase();

        internal void InterruptByDamage(GameActor attacker)
        {
            // 中断当前攻击（进入冷却）：先走完整受击（后仰 + 击退，攻击方写入的击退请求也在此被消费），
            // 眩晕挂起、由 Hit 状态在受击走完后进入（时长从 hit 结束起算）；无 Hit 状态的目标退回直接眩晕。
            Cancel();
            var sm = Enemy.StateMachine;
            if (sm != null && sm.HasState("Hit"))
            {
                Enemy.RequestStunAfterHit(Mathf.Max(DamageTakenFrozenDuration, 0.1f));
                sm.ChangeState("Hit");
            }
            else
            {
                var frozenState = sm?.GetNodeOrNull<EnemyFrozenState>("Frozen");
                if (frozenState != null)
                    frozenState.FrozenDuration = Mathf.Max(DamageTakenFrozenDuration, 0.1f);
                sm?.ChangeState("Frozen");
            }

            // 全场时间减缓 + 镜头聚焦被眩晕的敌人（真实秒窗口，结束自动恢复 TimeScale/Zoom/聚焦目标）
            if (EnableInterruptSlowMo)
            {
                Kuros.Effects.DamageInterruptSlowMo.Trigger(SlowMoTimeScale, SlowMoDuration);
                if (Enemy.GetViewport().GetCamera2D() is Kuros.Managers.CameraFollow cam)
                    cam.FocusOn(Enemy, SlowMoDuration, InterruptFocusZoom);
            }

            // 子类追加行为（如恢复攻击期间移动的节点位置）
            CombatChallengeEvents.ReportCounter(Enemy, attacker);
            OnDamageTakenInterrupt();
        }

        private bool IsStunEnabledForCurrentPhase()
        {
            return _phase switch
            {
                AttackPhase.Warmup => StunDuringWarmup,
                AttackPhase.Active => StunDuringActive,
                AttackPhase.Recovery => StunDuringRecovery,
                _ => false
            };
        }

        /// <summary>受伤眩晕触发后调用，供子类覆写追加行为（默认无操作）。</summary>
        protected virtual void OnDamageTakenInterrupt() { }

        protected virtual void OnAttackStarted()
        {
            _dashContacts = null;
            ApplyEnemyCollisionMaskOverride();
            ApplyAttackAreaMaskOverride();
            if (StunInterruptOnDamage) Enemy?.RegisterDamageInterrupt(this);

            // 仅全程攻击免疫写入 ActiveImmunities；阶段类标记留给实时查询。
            // Fall 是角色/Build 的独立能力，不由 GrantedImmunities 赋予整招免疫。
            var nonSuperFlags = GrantedImmunities
                & ~(ImmunityFlags.WarmupSuperArmor | ImmunityFlags.ActiveSuperArmor | ImmunityFlags.RecoverySuperArmor
                    | ImmunityFlags.WarmupFallImmunity | ImmunityFlags.ActiveFallImmunity | ImmunityFlags.RecoveryFallImmunity
                    | ImmunityFlags.Fall);
            if (nonSuperFlags != ImmunityFlags.None && Enemy != null)
            {
                _previousImmunities = Enemy.ActiveImmunities;
                Enemy.ActiveImmunities |= nonSuperFlags;
            }

            if (Enemy != null && !string.IsNullOrEmpty(AnimationName))
            {
                Enemy.AnimPlayer?.Play(AnimationName, customSpeed: ActionRate);
            }
        }

        protected virtual void OnWarmupStarted()
        {
            SpawnEffectAtEnemy(EffectSpawnTiming.OnWarmup);
            Enemy.Velocity = Vector2.Zero;
        }

        protected virtual void OnActivePhase()
        {
            SpawnEffectAtEnemy(EffectSpawnTiming.OnActive);
            // Warmup 结束（进 Active）：销毁绑定 OnWarmupEnd 的特效（如蓄力预警出手即消失）
            DestroyBoundEffects(EffectLifecycleBinding.OnWarmupEnd);

            if (RequireAnimationHitTrigger)
            {
                _animationHitReady = true;
                return;
            }

            PerformAttackNow();
        }

        protected virtual void OnRecoveryStarted()
        {
            SpawnEffectAtEnemy(EffectSpawnTiming.OnRecovery);
            // Active 结束（进 Recovery）：销毁绑定 OnActiveEnd 的特效（如挥击光效收招即消失）
            DestroyBoundEffects(EffectLifecycleBinding.OnActiveEnd);

            Enemy.Velocity = Enemy.Velocity.MoveToward(Vector2.Zero, Enemy.Speed);
            _animationHitReady = false;
        }

        /// <summary>仅在自然完成后摇并完成通用清理后调用。取消时不得从收尾逻辑抢占目标状态。</summary>
        protected virtual void OnAttackCompleted() { }

        protected virtual void OnAttackFinished()
        {
            // 攻击结束（正常回 Idle 或被打断）：销毁全部剩余绑定特效（含 OnRecoveryEnd）
            DestroyAllBoundEffects();
            _cooldownTimer = GetCooldown();
            Enemy?.UnregisterDamageInterrupt(this);

            RestoreEnemyCollisionMask();
            RestoreAttackAreaMask();

            if (Enemy != null && _previousIgnoreHitStateOnDamage.HasValue)
            {
                Enemy.IgnoreHitStateOnDamage = _previousIgnoreHitStateOnDamage.Value;
            }

            if (Enemy != null && _previousImmunities.HasValue)
            {
                Enemy.ActiveImmunities = _previousImmunities.Value;
            }

            _previousIgnoreHitStateOnDamage = null;
            _previousImmunities = null;
        }

        private void ApplyEnemyCollisionMaskOverride()
        {
            // 普通敌人冲刺时可穿越友军。对核心投影而言，第 2 层是对手，仍须在接触时停下。
            if (!IgnoreEnemyCollisionDuringAttack || Enemy == null || _hasCollisionMaskOverride
                || Enemy.CombatProfile?.SolidReplica == true)
            {
                return;
            }

            int clampedLayer = Mathf.Clamp(EnemyCollisionLayerIndex, 1, 32);
            uint enemyLayerBit = 1u << (clampedLayer - 1);
            _cachedCollisionMask = Enemy.CollisionMask;
            Enemy.CollisionMask = _cachedCollisionMask & ~enemyLayerBit;
            _hasCollisionMaskOverride = true;
        }

        private void RestoreEnemyCollisionMask()
        {
            if (Enemy == null || !_hasCollisionMaskOverride)
            {
                return;
            }

            Enemy.CollisionMask = _cachedCollisionMask;
            _hasCollisionMaskOverride = false;
        }

        protected TargetableFactions EffectiveFactions => Enemy?.CombatProfile?.AllowedFactions ?? TargetableFactions;

        private uint BuildFactionMask()
        {
            uint mask = 0;
            if (EffectiveFactions.HasFlag(TargetableFactions.Player))
                mask |= 1u << (PlayerCollisionLayer - 1);
            if (EffectiveFactions.HasFlag(TargetableFactions.Enemy))
                mask |= 1u << (EnemyCollisionLayer - 1);
            if (EffectiveFactions.HasFlag(TargetableFactions.WorldItem))
                mask |= 1u << (WorldItemCollisionLayer - 1);
            return DamageDispatcher.IncludeFeedback(mask, EffectiveFactions);
        }

        private void ApplyAttackAreaMaskOverride()
        {
            uint factionMask = BuildFactionMask();
            if (factionMask == 0) return;

            if (AttackArea != null)
            {
                _cachedAttackAreaMask = AttackArea.CollisionMask;
                AttackArea.CollisionMask |= factionMask;
                _hasAttackAreaMaskOverride = true;
            }

            // 伤害区可能是另一个节点（DamageAreaPath）：伤害查询按区自身的 mask 过滤，必须一并覆盖
            if (DamageArea != null && DamageArea != AttackArea)
            {
                _cachedDamageAreaMask = DamageArea.CollisionMask;
                DamageArea.CollisionMask |= factionMask;
                _hasDamageAreaMaskOverride = true;
            }
        }

        private void RestoreAttackAreaMask()
        {
            foreach (var area in _customAreaOverrides)
            {
                if (!GodotObject.IsInstanceValid(area)) continue;
                area.CollisionMask = _cachedAttackAreaMask;
            }
            _customAreaOverrides.Clear();

            if (_hasAttackAreaMaskOverride && AttackArea != null)
            {
                AttackArea.CollisionMask = _cachedAttackAreaMask;
                _hasAttackAreaMaskOverride = false;
            }

            if (_hasDamageAreaMaskOverride && DamageArea != null)
            {
                DamageArea.CollisionMask = _cachedDamageAreaMask;
                _hasDamageAreaMaskOverride = false;
            }
        }

        /// <summary>
        /// 对自定义 Area2D 也根据 TargetableFactions 自动覆写 CollisionMask。
        /// 在子类 OnAnimationHit 中调用 DealDamageFromArea 前使用。
        /// </summary>
        protected void ApplyAttackAreaMaskOverride(Area2D? area)
        {
            if (area == null) return;
            uint factionMask = BuildFactionMask();
            if (factionMask == 0) return;

            if (!_hasAttackAreaMaskOverride && _customAreaOverrides.Count == 0)
                _cachedAttackAreaMask = AttackArea?.CollisionMask ?? area.CollisionMask;

            area.CollisionMask |= factionMask;
            _customAreaOverrides.Add(area);
        }

        // 仅由会眩晕目标的招式声明，随本次区域命中一并通知穿透目标。玩家仍走各招式的独立结算。
        protected virtual float OnHitStunSeconds => 0f;
        protected virtual Vector2 ContactDirection => Vector2.Zero;
        protected virtual bool AppliesContactKnockback => true;
        private HashSet<ulong>? _dashContacts;
        private RectangleShape2D? _dashBounds;

        // 每帧已经调用 DealDamage 的冲刺只需要按招去重，不再做第二次重叠查询。
        protected void TrackDashContacts() => _dashContacts ??= new();

        protected PassThroughImpact ContactImpact(Area2D hit) => ImpactAt(hit, ContactDirection);

        private PassThroughImpact ImpactAt(Area2D hit, Vector2 fallback, Vector2 motion = default)
        {
            if (Enemy == null || !AppliesContactKnockback || KnockbackDistance <= 0) return default;
            var direction = KnockbackDirection(hit, hit.GlobalPosition, DamageArea, fallback);
            // 单帧越过目标时，当前攻击者已在目标另一侧，按扫掠方向推出。
            if (motion.Dot(direction) > 0f)
                direction = MaskKnockbackAxes(-motion).Normalized();
            return new(direction, KnockbackDistance, Mathf.Max(KnockbackDuration, .01f));
        }

        private PassThroughImpact? AreaContact(Area2D hit) =>
            _dashContacts?.Add(hit.GetInstanceId()) == false ? null : ContactImpact(hit);

        // 只在具有沿途碰撞伤害的招式调用。扫掠真实伤害形状，不阻止冲刺或占用玩家的命中。
        protected void CheckDashContacts(Area2D? area, Vector2 motion, Vector2 fallbackDirection)
        {
            if (!IsInstanceValid(area) || !area!.IsInsideTree() || Enemy == null || Enemy.CombatProfile != null ||
                !TargetableFactions.HasFlag(TargetableFactions.Player)) return;
            _dashContacts ??= new();
            foreach (uint owner in area.GetShapeOwners())
            {
                if (area.IsShapeOwnerDisabled(owner)) continue;
                var from = area.GlobalTransform * area.ShapeOwnerGetTransform(owner);
                for (int i = 0; i < area.ShapeOwnerGetShapeCount(owner); ++i)
                {
                    var shape = area.ShapeOwnerGetShape(owner, i);
                    var box = from * shape.GetRect();
                    var bounds = box.Merge(new Rect2(box.Position + motion, box.Size));
                    _dashBounds ??= new RectangleShape2D();
                    _dashBounds.Size = bounds.Size;
                    DamageDispatcher.NotifyPassThroughHits(Enemy, GetDamage(), TargetableFactions,
                        _dashBounds, new Transform2D(0, bounds.GetCenter()),
                        hit => !_dashContacts.Contains(hit.GetInstanceId()) && SweptContact(shape, from, motion, hit)
                            && _dashContacts.Add(hit.GetInstanceId()),
                        hit => ImpactAt(hit, fallbackDirection, motion), OnHitStunSeconds);
                }
            }
        }

        private static bool SweptContact(Shape2D shape, Transform2D from, Vector2 motion, Area2D hit)
        {
            foreach (uint owner in hit.GetShapeOwners())
            {
                if (hit.IsShapeOwnerDisabled(owner)) continue;
                var target = hit.GlobalTransform * hit.ShapeOwnerGetTransform(owner);
                for (int i = 0; i < hit.ShapeOwnerGetShapeCount(owner); ++i)
                    if (shape.CollideWithMotion(from, motion, hit.ShapeOwnerGetShape(owner, i), target, Vector2.Zero))
                        return true;
            }
            return false;
        }

        /// <summary>
        /// 对指定区域造成伤害（统一入口）。
        /// 子类调用此方法而非直接调 DamageDispatcher，确保阵营筛选和自伤开关始终生效。
        /// </summary>
        protected void DealDamage(Area2D? area)
        {
            if (GodotObject.IsInstanceValid(area)) DealDamage(area, GetDamage());
        }

        /// <summary>
        /// 对指定区域造成指定伤害（覆盖默认伤害值）。
        /// </summary>
        protected void DealDamage(Area2D? area, int damageOverride)
        {
            if (!GodotObject.IsInstanceValid(area)) return;
            if (Enemy.CombatProfile != null)
            {
                DealDeploymentDamage(area, damageOverride);
                return;
            }
            DamageDispatcher.DealDamageFromArea(area, damageOverride, Enemy, TargetableFactions, AllowSelfDamage, OnHitStunSeconds, AreaContact);
        }

        // 持续冲刺可按整次接触去重；动画多段由每个事件单独查询。
        private void DealDeploymentDamage(Area2D area, int damage)
        {
            if (damage <= 0 || AttackContext.Capture(Enemy) is not { } context) return;
            foreach (var actor in context.TargetsInArea(area))
            {
                if (_dashContacts?.Add(actor.GetInstanceId()) == false) continue;
                var direction = AppliesContactKnockback && KnockbackDistance > 0
                    ? KnockbackDirection(actor.CombatHitArea, actor.GlobalPosition, area, ContactDirection)
                    : Vector2.Zero;
                ResolveDeploymentContact(context, actor, damage, area.GlobalPosition, direction);
            }
        }

        /// <summary>仅对本段真实接触的合法目标调用。接触可被格挡，接受伤害也未必会进入受击。</summary>
        protected void ResolveDeploymentContact(AttackContext context, GameActor target, float damage,
            Vector2 origin, Vector2 direction)
        {
            bool accepted = context.TryDamage(target, damage, origin, DamageSource.MeleeContact);
            OnDeploymentContact(target, accepted);
            if (!accepted || !context.Allows(target) ||
                target.StateMachine?.CurrentState is not (EnemyHitState or Kuros.Actors.Heroes.States.PlayerHitState))
                return;

            // Hit 负责消费控制。致死时保留本段击退，不能追加眩晕或让下一次受击读取残留请求。
            bool live = AttackContext.Live(target);
            if (!live && !target.IsDyingDeferred) return;
            if (live && OnHitStunSeconds > 0 && !target.ActiveImmunities.HasFlag(ImmunityFlags.Stun))
                target.RequestStunAfterHit(OnHitStunSeconds);
            if (AppliesContactKnockback && KnockbackDistance > 0 && direction != Vector2.Zero)
                target.ApplyKnockbackDisplacement(direction, KnockbackDistance, Mathf.Max(.01f, KnockbackDuration));
        }

        protected virtual void OnDeploymentContact(GameActor target, bool accepted) { }

        // 定时突进在进入 Active 当帧先检查一次时长，下一物理帧才消费速度。
        // 保留这一步的原始预算，只有后续移动乘倍率。末步最多走完剩余距离。
        protected float TimedDashStepRate(double delta, float duration, ref float elapsed)
        {
            float step = (float)delta;
            float remaining = Mathf.Max(duration, 0.05f) - (elapsed + step);
            if (remaining <= 0f) return 0f;
            float rate = ActionRate;
            elapsed += step * rate;
            return rate == 1f || step <= 0f ? rate : Mathf.Min(rate, remaining / step);
        }

        protected virtual bool ShouldHoldWarmupPhase()
        {
            return false;
        }

        protected virtual bool ShouldHoldActivePhase()
        {
            return false;
        }

        protected virtual bool ShouldHoldRecoveryPhase()
        {
            return false;
        }

        protected void ForceEnterRecoveryPhase()
        {
            if (_phase == AttackPhase.Active)
            {
                SetPhase(AttackPhase.Recovery);
            }
        }

        /// <summary>强制提前结束 Warmup 进入 Active（供"等待条件提前满足、不再等满 WarmupDuration"的攻击——
        /// 如防御反击：招架到伤害立刻出手）。仅 Warmup 阶段生效，其余阶段忽略。</summary>
        protected void ForceEnterActivePhase()
        {
            if (_phase == AttackPhase.Warmup)
            {
                SetPhase(AttackPhase.Active);
            }
        }

        /// <summary>保证自身冷却至少为指定时长（只补不缩：与剩余冷却取较大值）——
        /// 打断收尾等需要"按正常 CD 结算"的场景用（控制器默认打断会清子攻击 CD）。</summary>
        protected void EnsureCooldown(float seconds)
        {
            _cooldownTimer = Mathf.Max(_cooldownTimer, seconds);
        }

        private void SetPhase(AttackPhase phase)
        {
            if (_phase == AttackPhase.Warmup) CombatFeedbackEvents.SetWarning(this, null);
            _phase = phase;
            UpdatePhaseSuperArmor();
            switch (phase)
            {
                case AttackPhase.Warmup:
                    _phaseTimer = WarmupDuration;
                    if (EnableWarmupWarning && WarmupDuration > 0 && EffectiveFactions.HasFlag(TargetableFactions.Player))
                        CombatFeedbackEvents.SetWarning(this, WarmupWarningSource ?? Enemy);
                    OnWarmupStarted();
                    break;
                case AttackPhase.Active:
                    _phaseTimer = ActiveDuration;
                    OnActivePhase();
                    TryConsumePendingAnimationHit();
                    break;
                case AttackPhase.Recovery:
                    _phaseTimer = RecoveryDuration;
                    OnRecoveryStarted();
                    break;
                case AttackPhase.Idle:
                    _phaseTimer = 0.0f;
                    // 取消可直接跳过 Recovery，不能让迟到的动画事件再次出手。
                    _animationHitReady = false;
                    _pendingAnimationHitFromWarmup = false;
                    OnAttackFinished();
                    break;
            }

            if (_phase != AttackPhase.Idle && _phaseTimer <= 0.0f)
            {
                AdvancePhase();
            }
        }

        /// <summary>
        /// 根据当前阶段更新霸体状态。Warmup/Active/Recovery 三个阶段可独立启用。
        /// 进入对应阶段时开启 IgnoreHitStateOnDamage，离开时还原。
        /// </summary>
        private void UpdatePhaseSuperArmor()
        {
            if (Enemy == null) return;

            ImmunityFlags requiredFlag = _phase switch
            {
                AttackPhase.Warmup   => ImmunityFlags.WarmupSuperArmor,
                AttackPhase.Active   => ImmunityFlags.ActiveSuperArmor,
                AttackPhase.Recovery  => ImmunityFlags.RecoverySuperArmor,
                _ => ImmunityFlags.None
            };

            if (_phase == AttackPhase.Idle)
            {
                if (_previousIgnoreHitStateOnDamage.HasValue)
                {
                    Enemy.IgnoreHitStateOnDamage = _previousIgnoreHitStateOnDamage.Value;
                    _previousIgnoreHitStateOnDamage = null;
                }
                return;
            }

            if (GrantedImmunities.HasFlag(requiredFlag))
            {
                if (!_previousIgnoreHitStateOnDamage.HasValue)
                {
                    _previousIgnoreHitStateOnDamage = Enemy.IgnoreHitStateOnDamage;
                    Enemy.IgnoreHitStateOnDamage = true;
                }
            }
            else
            {
                if (_previousIgnoreHitStateOnDamage.HasValue)
                {
                    Enemy.IgnoreHitStateOnDamage = _previousIgnoreHitStateOnDamage.Value;
                    _previousIgnoreHitStateOnDamage = null;
                }
            }
        }

        private void AdvancePhase()
        {
            switch (_phase)
            {
                case AttackPhase.Warmup:
                    if (ShouldHoldWarmupPhase())
                    {
                        _phaseTimer = 0.05f;
                        return;
                    }
                    SetPhase(AttackPhase.Active);
                    break;
                case AttackPhase.Active:
                    if (ShouldHoldActivePhase())
                    {
                        _phaseTimer = 0.05f;
                        return;
                    }
                    _animationHitReady = false;
                    _pendingAnimationHitFromWarmup = false;
                    SetPhase(AttackPhase.Recovery);
                    break;
                case AttackPhase.Recovery:
                    if (ShouldHoldRecoveryPhase())
                    {
                        _phaseTimer = 0.05f;
                        return;
                    }

                    SetPhase(AttackPhase.Idle);
                    OnAttackCompleted();
                    break;
            }
        }

        protected void PerformAttackNow()
        {
            if (!GodotObject.IsInstanceValid(DamageArea)) return;
            if (Enemy.CombatProfile != null)
            {
                DealDamage(DamageArea);
                return;
            }
            float originalDamage = Enemy.AttackDamage;
            Enemy.AttackDamage = GetDamage();
            // 仅使用本模板显式配置的伤害区。
            Enemy.PerformAttack(DamageArea, TargetableFactions, OnHitStunSeconds, AreaContact);
            Enemy.AttackDamage = originalDamage;
        }

        /// <summary>
        /// Spine 帧事件 hit 到达时执行的逻辑。
        /// 默认调用 PerformAttackNow()，子类可覆写以追加击退等额外效果。
        /// 仅在 RequireAnimationHitTrigger = true 时才会被 TriggerAnimationHit 调用。
        /// </summary>
        protected virtual void OnAnimationHit()
        {
            SpawnEffectAtEnemy(EffectSpawnTiming.OnAnimationHit);

            PerformAttackNow();
        }

        public void TriggerAnimationHit()
        {
            if (!RequireAnimationHitTrigger)
            {
                return;
            }

            if (!_animationHitReady)
            {
                if (_phase == AttackPhase.Warmup)
                {
                    _pendingAnimationHitFromWarmup = true;
                    return;
                }

                return;
            }

            OnAnimationHit();

            if (!AllowMultipleAnimationHits)
            {
                _animationHitReady = false;
            }
        }

        private void TryConsumePendingAnimationHit()
        {
            if (!RequireAnimationHitTrigger)
            {
                _pendingAnimationHitFromWarmup = false;
                return;
            }

            if (!_pendingAnimationHitFromWarmup || !_animationHitReady)
            {
                return;
            }

            OnAnimationHit();
            _pendingAnimationHitFromWarmup = false;

            if (!AllowMultipleAnimationHits)
            {
                _animationHitReady = false;
            }
        }

        protected bool TryApplyPlayerKnockback(SamplePlayer player, float distance, float duration, Vector2 fallbackDirection, Area2D? attackArea = null)
        {
            if (Enemy == null || player == null)
            {
                return false;
            }

            // 无论是无敌帧还是护盾完全格挡（此时血量未减少，_pendingHitKnockback=false），
            // 只要没有待处理的击退标记，就跳过击退，避免护盾格挡后仍被大力弹飞。
            // 只**读**不消费：真正的放行与消费在 GameActor.ApplyKnockbackDisplacement 内部
            // （EFFECT_STANDARD 第四条），这里读是为了给调用方返回准确的"到底弹没弹"。
            if (player is Kuros.Actors.Heroes.MainCharacter mainCharacter
                && !mainCharacter.HasPendingHitKnockback)
            {
                return false;
            }

            float clampedDistance = Mathf.Max(0f, distance);
            float clampedDuration = Mathf.Max(duration, 0.01f);
            if (clampedDistance <= 0f)
            {
                return false;
            }

            var dirNormalized = KnockbackDirection(player.HitArea, player.GlobalPosition, attackArea ?? DamageArea, fallbackDirection);
            if (dirNormalized == Vector2.Zero) return false;
            player.ApplyKnockbackDisplacement(dirNormalized, clampedDistance, clampedDuration);
            ApplyFrozenExternalDisplacement(player, dirNormalized * (clampedDistance / clampedDuration), clampedDuration);
            return true;
        }

        private Vector2 KnockbackDirection(Area2D? hitArea, Vector2 position, Area2D? area, Vector2 fallbackDirection)
        {
            Vector2 direction;
            if (KnockbackFromHitPosition)
            {
                Vector2 attackPos = GetShapeCenter(area) ?? area?.GlobalPosition ?? Enemy.GlobalPosition;
                Vector2 hitPos = GetShapeCenter(hitArea) ?? hitArea?.GlobalPosition ?? position;
                direction = hitPos - attackPos;
            }
            else
            {
                direction = position - Enemy.GlobalPosition;
            }

            // 轴过滤（KnockbackAxes，默认全轴 = 不过滤）：未勾的轴分量归零后再归一化。
            // 主方向过滤后为零 → 回退"过滤后的 fallback/朝向向量"；仍为零（轴向配置与回退不匹配）→ 放弃击退。
            direction = MaskKnockbackAxes(direction);
            if (direction == Vector2.Zero)
            {
                direction = MaskKnockbackAxes(fallbackDirection != Vector2.Zero
                    ? fallbackDirection
                    : (Enemy.FacingRight ? Vector2.Right : Vector2.Left));
            }
            return direction.Normalized();
        }

        private static Vector2? GetShapeCenter(Area2D? area)
        {
            if (area == null) return null;
            foreach (uint owner in area.GetShapeOwners())
                if (!area.IsShapeOwnerDisabled(owner) && area.ShapeOwnerGetShapeCount(owner) > 0)
                    return (area.GlobalTransform * area.ShapeOwnerGetTransform(owner)).Origin;
            return null;
        }

        /// <summary>按 <see cref="KnockbackAxes"/> 过滤方向：未勾选的轴分量归零（未勾 = 该轴不动）。</summary>
        private Vector2 MaskKnockbackAxes(Vector2 direction)
        {
            if ((KnockbackAxes & KnockbackAxis.X) == 0) direction.X = 0f;
            if ((KnockbackAxes & KnockbackAxis.Y) == 0) direction.Y = 0f;
            return direction;
        }

        protected static void ApplyFrozenExternalDisplacement(SamplePlayer player, Vector2 velocity, float duration)
        {
            var frozenState = player.StateMachine?.GetNodeOrNull<Kuros.Actors.Heroes.States.PlayerFrozenState>("Frozen");
            if (frozenState == null)
            {
                return;
            }

            if (player.StateMachine?.CurrentState != frozenState)
            {
                return;
            }

            if (!frozenState.AllowExternalDisplacementWhileFrozen)
            {
                return;
            }

            frozenState.ApplyExternalDisplacement(velocity, duration);
        }

        /// <summary>
        /// 生成攻击特效。timing 非空时只生成解析时机匹配的 entry（per-entry SpawnTiming 生效）；
        /// timing 为 null 时全量生成（子类旧调用兼容：它们在模板 timing 匹配时才调用）。
        /// </summary>
        /// <summary>销毁指定绑定类型的特效（阶段切换时）。</summary>
        protected void DestroyBoundEffects(EffectLifecycleBinding binding)
        {
            for (int i = _boundEffects.Count - 1; i >= 0; i--)
            {
                if (_boundEffects[i].binding != binding) continue;
                var fx = _boundEffects[i].fx;
                if (GodotObject.IsInstanceValid(fx)) fx.QueueFree();
                _boundEffects.RemoveAt(i);
            }

            for (int i = _boundActorEffects.Count - 1; i >= 0; i--)
            {
                if (_boundActorEffects[i].binding != binding) continue;
                RemoveBoundActorEffect(_boundActorEffects[i].fx);
                _boundActorEffects.RemoveAt(i);
            }
        }

        private void RemoveBoundActorEffect(Kuros.Core.Effects.ActorEffect effect)
        {
            if (effect == null || !GodotObject.IsInstanceValid(effect)) return;
            Enemy?.EffectController?.RemoveEffect(effect);
        }

        /// <summary>销毁全部绑定特效（攻击结束/被打断/模板销毁兜底）。</summary>
        private void DestroyAllBoundEffects()
        {
            foreach (var (fx, _) in _boundEffects)
            {
                if (GodotObject.IsInstanceValid(fx))
                    fx.QueueFree();
            }
            _boundEffects.Clear();

            foreach (var (fx, _) in _boundActorEffects)
                RemoveBoundActorEffect(fx);
            _boundActorEffects.Clear();
        }

        /// <summary>特效生成完成后的钩子（已入树、已定位）。需要持有特效实例的攻击模板（如 JarAssistAttack）重写。</summary>
        protected virtual void OnAttackEffectSpawned(Node2D effect, AttackEffectEntry? entry) { }

        /// <summary>入树前验证/调整最终生成坐标。返回 false 时直接释放未入树实例，不触发生成回调。</summary>
        protected virtual bool TryResolveEffectSpawnPosition(Node2D effect, AttackEffectEntry? entry,
            ref Vector2 position, ref Node2D? marker) => true;

        /// <summary>特效挂到哪个父节点（入树**之前**调用，决定特效的初始父级）。
        /// SpawnToWorld 开启且玩家可用时优先使用玩家父节点，其余情况由此钩子选择。
        /// 默认挂在敌人父级（世界层）；需要规避继承变换/层级（如不随滑轨漂移的特效）的攻击模板重写。
        /// 注意：不要用 Reparent 事后搬——已 Ready 的节点 Reparent 不会重跑 _Ready，会丢订阅。</summary>
        protected virtual Node? ResolveEffectParent(AttackEffectEntry? entry, Node2D effect) => Enemy?.GetParent();

        /// <summary>攻击条目 FollowTarget 的统一跟随接线：None 保持现状（IFollowAnchor 仍按旧规则注入 marker/敌人根）；
        /// 选了跟随则已实现 IFollowAnchor 的特效优先用它自己的实现（只切换注入锚点），否则挂通用 EffectFollowAnchor 子节点。</summary>
        protected void ApplyEffectFollow(Node2D effect, AttackEffectEntry? entry, Node2D? usedMarker, Vector2 spawnPos)
        {
            if (entry == null || entry.FollowTarget == EffectFollowTarget.None) return;

            Node2D? anchor = entry.FollowTarget == EffectFollowTarget.SpawnMarker
                ? usedMarker ?? Enemy
                : Enemy;
            if (anchor == null || !GodotObject.IsInstanceValid(anchor)) return;

            if (effect is Kuros.Fx.IFollowAnchor follow)
            {
                follow.FollowAnchor = anchor;
                return;
            }

            effect.AddChild(new Kuros.Fx.EffectFollowAnchor
            {
                Anchor = anchor,
                Offset = spawnPos - anchor.GlobalPosition,
                Name = "EffectFollowAnchor",
            });
        }

        protected virtual void SpawnEffectAtEnemy(EffectSpawnTiming? timing = null)
        {
            if (Enemy == null) return;

            foreach (var entry in Effects)
            {
                if (entry == null) continue;
                // 模板级 SpawnTiming 已随 entry 迁移移除——entry 未显式配置时回退 OnActive
                if (timing.HasValue && entry.ResolveTiming(EffectSpawnTiming.OnActive) != timing.Value) continue;
                SpawnSingleEffect(entry.Scene, entry);
            }
        }

        private void SpawnSingleEffect(PackedScene? scene, AttackEffectEntry? entry = null)
        {
            if (scene == null) return;

            // 生成时检测（防同类特效叠加）：场上（全局，含其他同类敌人）已存在该组存活特效 → 跳过本次生成。
            // 攻击本身不受影响（动作/伤害照常）；检查与生成同帧连续完成，天然消除复数敌人同时生成的竞态。
            if (entry != null && !string.IsNullOrEmpty(entry.UniqueGroup) && IsFxGroupActive(entry.UniqueGroup))
            {
                GD.Print($"[{AttackName}] 场上已存在特效组 {entry.UniqueGroup}，跳过生成");
                return;
            }

            try
            {
                var effect = entry != null ? entry.InstantiateNode()! : scene.Instantiate();

                if (entry != null)
                {
                    // 唯一性组标记：供"场上是否已有该特效"检测（全局，跨敌人共享）
                    if (!string.IsNullOrEmpty(entry.UniqueGroup))
                        effect.AddToGroup(ResolveEffectGroup(entry.UniqueGroup));
                }

                // per-entry 配置（模板级字段已随 entry 迁移移除——未配置时用默认常量）。
                // NodePath 先按模板自身解析，失败按敌人根兜底（兼容两种配置习惯）
                Vector2 entryOffset = entry?.ResolveOffset(Vector2.Zero) ?? Vector2.Zero;
                Marker2D[] entryMarkers = entry?.ResolveMarkers(this, Enemy, System.Array.Empty<Marker2D>())
                    ?? System.Array.Empty<Marker2D>();
                bool entryFlip = entry?.ResolveFlip(false) ?? false;

                // 跟随类特效（IFollowAnchor）：后续跟随 marker 的原始位置/未镜像 offset——
                // 生成位置必须与跟随位置一致，否则首帧跳变（marker X≠0 且敌人朝左时）
                bool isFollowFx = effect is Kuros.Fx.IFollowAnchor;

                Vector2 adjustedOffset = entryOffset;
                if (!Enemy!.FacingRight && !isFollowFx && entryOffset.X != 0)
                    adjustedOffset.X = -entryOffset.X;

                Node2D? usedMarker = null;
                Vector2 basePos;
                if (entryMarkers.Length > 0)
                {
                    // 选择模式由 entry 决定：Sequence（默认）= 历史轮换下标；Random = 在解析成功的锚点中随机
                    int idx = entry != null
                        ? entry.PickMarkerIndex(entryMarkers, _spawnMarkerIndex)
                        : _spawnMarkerIndex % entryMarkers.Length;
                    var marker = idx >= 0 ? entryMarkers[idx] : null;
                    if (marker != null && GodotObject.IsInstanceValid(marker))
                    {
                        // 锚点偏移按朝向翻 X：常规锚点（按未镜像姿态手工摆放）要翻；
                        // 自镜像锚点（如挂在 SpineBoneNode 下、由 SpineBoneAnchor 跟骨骼矩阵的炮口 marker）由 entry 关掉（OffsetFlip = NoFlip），
                        // 否则会翻两次（特效落到镜像的相反侧）
                        bool offsetFlip = entry?.ResolveOffsetFlip(true) ?? true;
                        Vector2 rel = marker.GlobalPosition - Enemy.GlobalPosition;
                        if (!Enemy.FacingRight && !isFollowFx && offsetFlip) rel.X = -rel.X;
                        basePos = Enemy.GlobalPosition + rel;
                        usedMarker = marker;
                    }
                    else
                    {
                        basePos = Enemy.GlobalPosition;
                    }
                    _spawnMarkerIndex++;
                }
                else
                {
                    basePos = Enemy.GlobalPosition;
                }

                Vector2 spawnPos = basePos + adjustedOffset;

                if (effect is Node2D node2D)
                {
                    if (!TryResolveEffectSpawnPosition(node2D, entry, ref spawnPos, ref usedMarker))
                    { node2D.Free(); return; }
                    if (node2D is Kuros.Fx.IFacingDirectional facing)
                        facing.FacingRight = Enemy.FacingRight;

                    if (entryFlip && !Enemy.FacingRight)
                        node2D.Scale = new Vector2(-node2D.Scale.X, node2D.Scale.Y);

                    // 配置覆盖已经完成。仅对接入上下文的攻击及显式部署建立本次出手。
                    AttackContext? context = null;
                    if (node2D is IAttackContextReceiver || Enemy.CombatProfile != null)
                    {
                        context = AttackContext.Capture(Enemy);
                        if (context == null) { node2D.Free(); return; }
                    }
                    if (!AttackContext.TryBind(node2D, Enemy, context)) { node2D.Free(); return; }
                    if (node2D is IAttackActionRateReceiver rateReceiver)
                        rateReceiver.ActionRate = ActionRate;

                    // 通用：跟随类特效注入"产生它的锚点节点"（实际使用的 marker，无则敌人根）——
                    // 特效跟随锚点（marker 是敌人子节点，转向/移动自然跟随），生成方不感知具体类型
                    if (node2D is Kuros.Fx.IFollowAnchor followAnchor)
                        followAnchor.FollowAnchor = usedMarker ?? Enemy;

                    // 锚点朝向：把所选锚点的**局部旋转**（度）交给能消费的特效（FanBeam 叠加到基准角度，
                    // 扇束朝向随锚点在编辑器里的摆放方向走）；不读全局旋转——骨架锚点（SpineBoneAnchor）
                    // 的朝向来自骨骼矩阵，读全局会把骨骼姿态卷进来
                    if (node2D is Kuros.Fx.IAnchorDirectional anchorDirectional)
                        anchorDirectional.AnchorAngleDegrees = usedMarker != null ? Mathf.RadToDeg(usedMarker.Rotation) : 0f;

                    Node? effectParent = null;
                    if (entry?.SpawnToWorld == true && Enemy.CombatProfile == null)
                    {
                        var player = Enemy.PlayerTarget;
                        if (player != null && GodotObject.IsInstanceValid(player) && !player.IsQueuedForDeletion())
                            effectParent = player.GetParent();
                    }
                    effectParent ??= ResolveEffectParent(entry, node2D) ?? Enemy.GetParent();
                    if (effectParent == null || effectParent.IsQueuedForDeletion())
                    { node2D.Free(); return; }
                    Kuros.Fx.EnemyAttackLifetime.Track(node2D, Enemy);
                    if (context != null)
                        DestructionVisuals.PlaceAndAdd(node2D, effectParent, spawnPos);
                    else
                    {
                        effectParent.AddChild(node2D);
                        node2D.GlobalPosition = spawnPos;
                    }
                    if (entry?.LifecycleBinding == EffectLifecycleBinding.OnWarmupEnd && WarmupClipDuration > 0
                        && node2D is Kuros.Fx.FollowAndDestroy { WarmupAnimator: { } animator })
                        animator.SpeedScale = WarmupPlaybackRate * ActionRate;
                    OnAttackEffectSpawned(node2D, entry);
                    ApplyEffectFollow(node2D, entry, usedMarker, spawnPos);

                    // 生命周期绑定：模板在对应阶段结束时销毁（替代固定 Duration——适配 Hold 挂起等时长不固定阶段）
                    if (entry != null && entry.LifecycleBinding != EffectLifecycleBinding.None)
                        _boundEffects.Add((node2D, entry.LifecycleBinding));
                }
                else if (effect is Kuros.Core.Effects.ActorEffect actorEffect)
                {
                    if (Enemy.EffectController != null)
                    {
                        Enemy.ApplyEffect(actorEffect);
                        // Buff/Debuff 类效果同样支持阶段生命周期绑定（如"仅 Active 期间命中减速"）
                        if (entry != null && entry.LifecycleBinding != EffectLifecycleBinding.None)
                            _boundActorEffects.Add((actorEffect, entry.LifecycleBinding));
                    }
                    else
                    {
                        actorEffect.QueueFree();
                    }
                }
                else
                {
                    effect?.QueueFree();
                }
            }
            catch (System.Exception ex)
            {
                GD.PushWarning($"[{AttackName}] 无法生成特效: {ex.Message}");
            }
        }

        // 原版招式共享既有互斥组。友军的互斥仅限本次部署，不能挡住敌方或其他投影出招。
        private string ResolveEffectGroup(string group) => Enemy?.CombatProfile == null
            ? group : $"{group}_deployment_{Enemy.GetInstanceId()}";

        protected bool IsFxGroupActive(string group)
        {
            if (string.IsNullOrEmpty(group)) return false;
            foreach (Node node in GetTree().GetNodesInGroup(ResolveEffectGroup(group)))
            {
                if (GodotObject.IsInstanceValid(node))
                {
                    return true;
                }
            }

            return false;
        }

    }
}
