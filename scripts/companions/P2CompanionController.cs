using System;
using Godot;
using Kuros.Actors.Heroes;
using Kuros.Core;
using Kuros.Core.Events;

namespace Kuros.Companions
{
    /// <summary>
    /// P2（2P 伴随角色）控制器：负责跟随/自由移动、朝向、渲染层级、Spine 动画播放与受击处理。
    /// 移动采用双模式（自由游走 / 跟随接近），状态机（P2.tscn 的 StateMachine）只做行为/动画层，
    /// 位移唯一由本类驱动。对话气泡逻辑已独立到 P2DialogueController（AI_Dialogue 节点）。
    /// </summary>
    public partial class P2CompanionController : CharacterBody2D, ICompanionStateSource, IPassThroughHitReceiver
    {
        [ExportCategory("Companion State")]
        /// <summary>伴随角色定位名（供外部系统识别用途）。</summary>
        [Export] public string CompanionRoleName { get; set; } = "support";
        [Export] public P2TaskController? Tasks { get; set; }
        internal P2HomeInteraction? Home { get; set; }
        private bool _stationed;
        internal bool IsStationed => _stationed;
        internal bool StationAllowsSkills => Home is not { InStationRoom: true, AllowSkillsWhileStationed: false };
        internal P2FlightSession? Flight { get; set; }
        [Export] public Godot.Collections.Array<Node2D> FlightVisuals { get; set; } = new();
        [Export] public Node2D? FlightShadow { get; set; }
        [Export] public Marker2D? FlightGripPivot { get; set; }
        internal bool InCarryPose => GodotObject.IsInstanceValid(_machine)
            && _machine!.CurrentState is States.P2FlightCarryState;
        internal void BeginCarryPose()
        {
            ResetMovement();
            Velocity = Vector2.Zero;
            _machine?.ChangeState(_machine.HasState("FlightCarry") ? "FlightCarry" : "Idle");
        }
        internal void EndCarryPose()
        {
            if (IsInsideTree() && InCarryPose) _machine!.ChangeState("Idle");
        }
        internal bool InHitPose => GodotObject.IsInstanceValid(_machine)
            && _machine!.CurrentState is States.P2HitState;
        internal void ReleaseCarryPose()
        {
            if (InCarryPose && (!_machine!.HasState("Hit") || !_machine.ChangeState("Hit")))
                EndCarryPose();
        }
        [Export(PropertyHint.Range, "0.1,10,0.1,or_greater")] public float StunDuration { get; set; } = 1f;
        public string CompanionName => Name;
        public bool IsStunned => _stunRemaining > 0;
        // 自主追赶玩家不占用指令。
        public string CurrentTask => Tasks is { Active: true } task ? task.Kind.ToString() : "Idle";
        public bool IsCompanionAvailable => IsInsideTree() && IsVisibleInTree() && CanProcess() && !IsStunned;
        public SamplePlayer? Player => IsInstanceValid(_player) && _player!.IsInsideTree() && !_player.IsQueuedForDeletion() ? _player : null;
        private float _stunRemaining;
        private bool _taskMoving;
        /// <summary>角色定位（ICompanionStateSource 接口）。</summary>
        public string CompanionRole => CompanionRoleName;

        [ExportCategory("Follow")]
        /// <summary>玩家节点路径（默认兄弟节点 MainCharacter）。</summary>
        [Export] public NodePath PlayerPath { get; set; } = new("../MainCharacter");
        /// <summary>玩家身上的跟随锚点节点（MainCharacter 无此节点时回退玩家位置）。</summary>
        [Export] public NodePath CompanionAnchorPath { get; set; } = new("CompanionAnchor");
        /// <summary>持续跟随时偏移目标与玩家锚点的最小距离。</summary>
        [Export(PropertyHint.Range, "0,1000,10")] public float FollowRangeMin { get; set; } = 300f;
        /// <summary>持续跟随目标的最大距离，也用于召回到达判断。</summary>
        [Export(PropertyHint.Range, "0,2000,10")] public float FollowRangeMax { get; set; } = 500f;
        /// <summary>跟随模式最大持续时间（秒）：超过后恢复自由模式，避免无限跟随。</summary>
        [Export(PropertyHint.Range, "0.5,30,0.5")] public float FollowMaxDuration { get; set; } = 5f;
        /// <summary>跟随速度上限（px/秒）：跟随模式靠近玩家用，应大于 FreeRoamSpeed 保证追上玩家。</summary>
        [Export(PropertyHint.Range, "10,5000,10")] public float FollowSpeed { get; set; } = 700f;
        /// <summary>始终跟随玩家背后（偏移取玩家朝向反侧）。</summary>
        [Export] public bool AlwaysFollowBehindPlayer { get; set; } = true;
        /// <summary>保持固定在玩家朝向侧（转身不穿越玩家）。</summary>
        [Export] public bool KeepCompanionOnFacingSide { get; set; } = false;
        /// <summary>跟随偏移（相对玩家，X 按朝向反侧取符号，Y 叠加浮动）。</summary>
        [Export] public Vector2 FollowOffset { get; set; } = new(320f, -80f);
        /// <summary>Lerp 收敛平滑度：越大越快地接近目标。</summary>
        [Export(PropertyHint.Range, "0.1,30,0.1")] public float FollowSmoothing { get; set; } = 8.5f;
        /// <summary>目标点平滑速度：对移动目标做指数平滑，消除目标突变（跟随/游走/搬运切换）造成的方向跳变。</summary>
        [Export(PropertyHint.Range, "1,30,0.5")] public float TargetSmoothing { get; set; } = 10f;

        [ExportCategory("Floating")]
        /// <summary>跟随点的正弦浮动振幅（px）。</summary>
        [Export(PropertyHint.Range, "0,200,0.1")] public float FloatAmplitude { get; set; } = 22f;
        /// <summary>浮动频率（Hz）。</summary>
        [Export(PropertyHint.Range, "0.1,10,0.1")] public float FloatFrequency { get; set; } = 1.8f;

        [ExportCategory("Render Layer")]
        /// <summary>动态层级开关：按 Y 差/朝向切换 ZIndex（前后遮挡）。</summary>
        [Export] public bool EnableDynamicLayering { get; set; } = true;
        /// <summary>在前（低于玩家）时的 ZIndex 增量。</summary>
        [Export(PropertyHint.Range, "0,200,1")] public int FrontLayerDelta { get; set; } = 0;
        /// <summary>在后（高于玩家）时的 ZIndex 增量。</summary>
        [Export(PropertyHint.Range, "-200,0,1")] public int BackLayerDelta { get; set; } = -1;
        /// <summary>层级切换的死区：超过此差值才切换前后层（防抖动）。</summary>
        [Export(PropertyHint.Range, "0,100,0.1")] public float LayerSwitchDeadZone { get; set; } = 8f;
        /// <summary>按朝向而非 Y 差判断前后层。</summary>
        [Export] public bool LayerByFacingDirection { get; set; } = false;

        [ExportCategory("Boundary")]
        /// <summary>空气墙射线检测开关：自由游走时向移动方向发射线，命中墙体则贴墙停住（类似 ECore）。</summary>
        [Export] public bool ClampToBoundary { get; set; } = true;
        /// <summary>射线碰撞层（空气墙 layer，如 6）；默认全层检测。</summary>
        [Export(PropertyHint.Layers2DPhysics)] public uint BoundaryCollisionMask { get; set; } = uint.MaxValue;

        [ExportCategory("Free Roam")]
        /// <summary>自由移动开关：在玩家周围环形区域内游走（决策/脚本目标点）。关闭则纯跟随。</summary>
        [Export] public bool EnableFreeRoam { get; set; } = true;
        /// <summary>自由游走速度上限（px/秒）：游走/随机目标移动用。</summary>
        [Export(PropertyHint.Range, "10,3000,10")] public float FreeRoamSpeed { get; set; } = 300f;
        /// <summary>自由模式环形区域内半径：随机游走点的最小半径。</summary>
        [Export(PropertyHint.Range, "0,1000,10")] public float MoveRangeMin { get; set; } = 500f;
        /// <summary>自由模式环形区域外半径：超出此距离切换到跟随模式。</summary>
        [Export(PropertyHint.Range, "0,2000,10")] public float MoveRangeMax { get; set; } = 2000f;
        /// <summary>空闲游走间隔（秒）：每隔一段时间随机生成新目标点。</summary>
        [Export(PropertyHint.Range, "0.1,10,0.1")] public float WanderInterval { get; set; } = 2.0f;
        /// <summary>到达目标点的判定距离（px）。</summary>
        [Export(PropertyHint.Range, "5,100,5")] public float ArriveDistance { get; set; } = 20f;

        [ExportCategory("Combat")]
        /// <summary>受击免疫窗口（秒）：受击后此期间忽略后续伤害。</summary>
        [Export(PropertyHint.Range, "0,5,0.1")] public float HitInvincibilityDuration { get; set; } = 0.5f;

        [ExportCategory("Visual")]
        /// <summary>要镜像/翻转的精灵路径（场景节点名 SpineSprite）。</summary>
        [Export] public NodePath SpritePath { get; set; } = new("SpineSprite");
        [Export] public NodePath OutlinePath { get; set; } = new("OutlineLayer");
        [Export] public NodePath StateMachinePath { get; set; } = new("StateMachine");

        [ExportCategory("Dialogue")]
        /// <summary>对话控制器节点路径（P2.tscn 的 AI_Dialogue，气泡逻辑已独立）。</summary>
        [Export] public NodePath DialogueControllerPath { get; set; } = new("AI_Dialogue");

        [Export] public Area2D? SkillHitArea { get; set; }
        internal P2GuardArea? Guard { get; set; }

        private SamplePlayer? _player;
        private Node2D? _companionAnchor;
        private Node2D? _sprite;
        private Node2D? _outline;
        private Kuros.Systems.FSM.StateMachine? _machine;
        private float _hoverClock;      // 跟随浮动时钟
        private int _layerSign = 1;     // 当前前后层符号
        /// <summary>移动模式：自由游走（环形范围）或跟随（保持距离带）。</summary>
        public enum RoamMode { FreeRoam, Follow }

        private RoamMode _mode = RoamMode.FreeRoam;

        /// <summary>模式切换钩子：自由模式 ⇄ 跟随模式切换时触发（参数 = 新模式）。外部系统可订阅。</summary>
        public event Action<RoamMode>? RoamModeChanged;

        /// <summary>当前是否处于跟随模式（Walk 状态据此切换 move/walk 动画）。</summary>
        public bool IsFollowingMode => Treatment != null || (Tasks is { Active: true }
            ? Tasks.Kind == P2TaskKind.Recall
            : _mode == RoamMode.Follow);

        /// <summary>
        /// 统一的模式切换入口：触发 RoamModeChanged 钩子 + 可选对话气泡。
        /// notifyDialogue = true 时弹模式切换台词（越界跟随/超时恢复自由等"自然切换"）；
        /// </summary>
        private void ChangeRoamMode(RoamMode newMode, bool notifyDialogue)
        {
            if (_mode == newMode) return;
            _mode = newMode;
            RoamModeChanged?.Invoke(newMode);

            if (notifyDialogue && _dialogue != null)
            {
                _dialogue.Speak(newMode == RoamMode.Follow
                    ? P2DialogueEvent.FollowStarted
                    : P2DialogueEvent.FreeRoamStarted);
            }
        }

        /// <summary>玩家当前位置（供外部系统做距离判定）。</summary>
        public Vector2 PlayerPosition => Player?.GlobalPosition ?? GlobalPosition;

        /// <summary>玩家瞬移/换房间后：把 P2 直接放到跟随点并清掉旧目标缓存。
        /// 否则远距离瞬移会让 P2 切到 Follow 模式，以 FollowSpeed 从旧位置一路飞过去。</summary>
        public void SnapToPlayer()
        {
            Tasks?.Cancel();
            if (Player is not { } player) return;

            GlobalPosition = ComputeFollowPosition(player.GlobalPosition);
            _smoothTarget = null;
            _moveTarget = null;
            _wanderTimer = 0f;
            _followElapsed = 0f;
            Velocity = Vector2.Zero;

            UpdateMotionState();
            UpdateVisualFacing(GlobalPosition);
            UpdateDynamicLayering();
        }

        internal void ResetMovement()
        {
            _smoothTarget = _moveTarget = null;
            _taskMoving = false;
            _wanderTimer = WanderInterval;
            _followElapsed = 0f;
            ChangeRoamMode(RoamMode.FreeRoam, notifyDialogue: false);
        }
        private Vector2? _moveTarget;              // 决策/游走指定的移动目标（世界坐标），null = 跟随
        private Vector2? _smoothTarget;            // 目标平滑缓冲（对移动目标做指数平滑，消除方向突变）
        private float _wanderTimer;                // 空闲游走计时
        private float _hitInvincibilityRemaining;  // 受击免疫剩余时间
        private float _followElapsed;              // 跟随模式已持续时长（超 FollowMaxDuration 后强制退出）

        private P2DialogueController? _dialogue;   // 对话控制器（气泡逻辑独立组件）
        internal P2DialogueController? Dialogue => _dialogue;

        public override void _Ready()
        {
            AddToGroup("companions"); // 供 GameStateProvider 组回退识别
            Tasks?.Bind(this);

            _dialogue = GetNodeOrNull<P2DialogueController>(DialogueControllerPath);
            Home?.ConfigureReminder(_dialogue);
            _sprite = GetNodeOrNull<Node2D>(SpritePath);
            _outline = GetNodeOrNull<Node2D>(OutlinePath);
            _machine = GetNodeOrNull<Kuros.Systems.FSM.StateMachine>(StateMachinePath);

            ResolveReferences();

            if (_player != null)
            {
                // 初始放到跟随点、同步朝向与层级，并播 "ready" 气泡（经对话控制器）
                GlobalPosition = ComputeFollowPosition(_player.GlobalPosition);
                UpdateVisualFacing(GlobalPosition); // 初始无移动目标 → 保持默认朝向
                UpdateDynamicLayering();
                _dialogue?.Speak(P2DialogueEvent.Ready);
            }

            // 初始化状态机（P2.tscn 的 StateMachine 节点，状态见 scripts/companions/states/）
            _machine?.Initialize(this);
            Tasks?.Skills?.ResolveDependencies();
        }

        /// <summary>播放 Spine 动画：主 SpineSprite + OutlineLayer 下全部描边精灵同步播放（仿 MainCharacter）。
        /// 主精灵未挂 SpineController 时跳过（由 P2.tscn 配置），outline 始终生效。</summary>
        public void PlaySpineAnimation(string animationName, bool loop = true, float mixDuration = -1f)
        {
            if (string.IsNullOrWhiteSpace(animationName)) return;

            void Play(Node sprite)
            {
                if (mixDuration >= 0f)
                    sprite.Call("play", animationName, loop, mixDuration);
                else
                    sprite.Call("play", animationName, loop);
            }

            var spine = _sprite;
            if (spine != null && spine.HasMethod("play"))
                Play(spine);

            var outlineLayer = _outline;
            if (outlineLayer == null) return;
            foreach (Node child in outlineLayer.GetChildren())
            {
                if (child.HasMethod("play"))
                    Play(child);
            }
        }

        public override void _Notification(int what)
        {
            // P2 被隐藏时（过场 HideNodePaths 触发），立即取消正在显示的 hint 气泡
            // （子节点收不到父级 VisibilityChanged 通知，故由根节点转发给对话控制器）
            if (what == NotificationVisibilityChanged && IsInsideTree() && !IsVisibleInTree())
            {
                if (IsInstanceValid(Tasks)) Tasks!.Cancel();
                _dialogue?.CancelActiveHint();
            }
        }

        public override void _PhysicsProcess(double delta)
        {
            ResolveReferences();
            if (Player == null)
            {
                Tasks?.Cancel();
                return;
            }

            _hoverClock += (float)delta;

            // 受击免疫计时
            if (_hitInvincibilityRemaining > 0f)
                _hitInvincibilityRemaining -= (float)delta;

            if (IsStunned)
            {
                _stunRemaining = Mathf.Max(0, _stunRemaining - (float)delta);
                if (!IsStunned)
                    _machine?.ChangeState("Idle");
            }
            if (_decoyActive)
            {
                Velocity = Vector2.Zero;
                UpdateDynamicLayering();
                return;
            }
            if (Treatment is { } treatment && treatment.Patient == Player && !Player!.IsDeadOrDying &&
                Player.IsDowned == (treatment.Downed != null) && Tasks is not { Active: true } && Flight == null)
            {
                if (!IsStunned && IsVisibleInTree()) MoveForTreatment(treatment, (float)delta);
                return;
            }
            if (_treatmentRecovery)
            {
                if (_machine?.CurrentState is States.P2ActionState && Tasks is not { Active: true } && Flight == null)
                    return;
                _treatmentRecovery = false;
            }
            Home?.StationFor(Player!);
            bool onTask = Tasks is { Active: true };
            var order = Tasks?.Tick((float)delta);
            bool healing = !onTask && Tasks?.Skills is { } skills && IsInstanceValid(skills) &&
                skills.Actor == this && skills.ShouldFollowForHealing();
            bool guarding = Guard is { Active: true };
            var station = Home?.IdleTarget((float)delta, Tasks is { Active: true } || Flight != null || healing || guarding);
            bool returning = station.HasValue && Home!.ReturningToStation;
            if (returning != _stationed)
            {
                ResetMovement();
                _stationed = returning;
            }
            if (IsStunned || !IsVisibleInTree()) return;
            if (Flight != null && !onTask)
            {
                Flight.Move((float)delta);
                _smoothTarget = GlobalPosition;
                UpdateDynamicLayering();
                return;
            }
            if (guarding && !order.HasValue)
            {
                Velocity = Vector2.Zero;
                _smoothTarget = GlobalPosition;
                return;
            }
            if (healing) order = PlayerPosition;
            order ??= station;
            Vector2 rawTarget = order ?? ComputeMovementTarget((float)delta);
            _taskMoving = order.HasValue && !rawTarget.IsEqualApprox(GlobalPosition);
            if (order.HasValue) _smoothTarget = rawTarget;

            // 目标平滑：对移动目标做指数平滑，消除目标突变（跟随↔游走↔搬运切换）造成的方向跳变；
            // 位置移动仍由下方 FollowSmoothing + 速度钳制执行（近距离减速 + 匀速上限）
            if (!_smoothTarget.HasValue)
                _smoothTarget = rawTarget;
            else
                _smoothTarget = _smoothTarget.Value.Lerp(rawTarget, 1f - Mathf.Exp(-Mathf.Max(0.1f, TargetSmoothing) * (float)delta));
            Vector2 target = _smoothTarget.Value;

            float blend = 1f - Mathf.Exp(-Mathf.Max(0.1f, FollowSmoothing) * (float)delta);
            Vector2 next = GlobalPosition.Lerp(target, blend);

            // 速度上限：任务覆盖（如武器搬运 CarrySpeed）优先，否则按模式区分（跟随 > 自由游走，保证跟上玩家）
            float speedLimit = _stationed ? FollowSpeed : order.HasValue ? Tasks!.Speed ?? FollowSpeed
                : (_mode == RoamMode.Follow ? FollowSpeed : FreeRoamSpeed);
            float maxStep = Mathf.Max(10f, speedLimit) * (float)delta;
            Vector2 step = next - GlobalPosition;
            if (step.Length() > maxStep)
            {
                next = GlobalPosition + step.Normalized() * maxStep;
            }

            // 射线碰撞：自由游走时向移动方向检测空气墙，命中则贴墙（赋值前检测）
            if (!order.HasValue) next = ApplyRayCollision(GlobalPosition, next);
            GlobalPosition = _stationed && next.IsEqualApprox(target) ? target : next;
            if (Tasks is { Active: true, Carrier.IsCarrying: true }) Tasks.Carrier.MoveWith(this);

            UpdateMotionState(healing); // 持续交互姿势优先，位移仍由本方法驱动。
            UpdateVisualFacing(target);
            UpdateDynamicLayering();

        }

        /// <summary>
        /// 移动目标解析（P2 位移的唯一驱动者，状态机不参与位置计算）。
        /// 双模式：
        /// - 自由模式（FreeRoam）：在 MoveRangeMin~Max 环形区域内游走；超出 MoveRangeMax 切换到跟随模式；
        /// - 跟随模式（Follow）：持续追踪玩家的偏移点，超时恢复自由游走。
        /// 自由模式下：显式目标（决策）→ 移向目标；无目标 → 定时生成随机点；等待期间停在原地。
        /// </summary>
        private Vector2 ComputeMovementTarget(float delta)
        {
            // 玩家死亡：守尸——唯一移动目标 = 玩家位置（走向玩家停在身边），忽略游走/距离带/范围约束
            if (_player != null && (_player.IsDeathSequenceActive || _player.IsDead))
            {
                return _player.GlobalPosition;
            }

            Vector2 anchor = _companionAnchor?.GlobalPosition ?? _player!.GlobalPosition;
            float distToPlayer = GlobalPosition.DistanceTo(anchor);

            // 跟随超时后恢复自由游走，计时独立于动作播放。
            if (_mode == RoamMode.FreeRoam && distToPlayer > MoveRangeMax)
            {
                // 超出自由范围 → 切跟随模式（清空目标，开始计时）；自然切换 → 弹"跟随开始"对话
                ChangeRoamMode(RoamMode.Follow, notifyDialogue: true);
                _moveTarget = null;
                _followElapsed = 0f;
            }
            else if (_mode == RoamMode.Follow)
            {
                // 跟随持续计时：超过 FollowMaxDuration 后即使距离未达标也恢复自由，避免无限跟随
                _followElapsed += delta;
                if (_followElapsed >= FollowMaxDuration)
                {
                    ChangeRoamMode(RoamMode.FreeRoam, notifyDialogue: true); // 超时恢复自由 → 弹"自由游走"对话
                    _moveTarget = null;
                }
            }

            // 将距离限制施加在偏移点上，避免跨越边界时反复切换追赶和停步。
            if (_mode == RoamMode.Follow)
            {
                if (_moveTarget.HasValue)
                    return _moveTarget.Value;

                var offset = ComputeFollowPosition(anchor) - anchor;
                float radius = Mathf.Clamp(offset.Length(), FollowRangeMin, Mathf.Max(FollowRangeMin, FollowRangeMax));
                var direction = offset.IsZeroApprox() ? (GlobalPosition - anchor).Normalized() : offset.Normalized();
                return anchor + direction * radius;
            }

            // ── 自由模式 ──────────────────────────────────────────
            // 1. 显式移动目标优先
            if (_moveTarget.HasValue)
            {
                if (GlobalPosition.DistanceTo(_moveTarget.Value) < ArriveDistance)
                {
                    // 到达：清空目标并重置计时，等 WanderInterval 后再生成下一个，
                    // 避免目标过近时连续快速切换导致来回频率过高
                    _moveTarget = null;
                    _wanderTimer = WanderInterval;
                }
                else
                {
                    return _moveTarget.Value;
                }
            }

            // 2. 常态游走：无目标时定时生成环形内随机目标点
            if (EnableFreeRoam && !_moveTarget.HasValue)
            {
                _wanderTimer -= delta;
                if (_wanderTimer <= 0f)
                {
                    _wanderTimer = WanderInterval;
                    _moveTarget = GenerateWanderTarget(anchor);
                }
                else
                {
                    // 等待下一个随机点期间：停在原地（不回跟随点，避免往返玩家身边）
                    return GlobalPosition;
                }
            }

            // 3. 默认跟随玩家偏移点（纯跟随模式 EnableFreeRoam=false 时）
            return ComputeFollowPosition(anchor);
        }

        /// <summary>原跟随逻辑：玩家偏移点 + 朝向反侧 + 正弦浮动。</summary>
        internal Vector2 ComputeFollowPosition(Vector2 anchor)
        {
            if (Player is not { } player) return anchor;
            float sideSign;
            if (AlwaysFollowBehindPlayer)
            {
                // 跟随玩家背后：偏移取朝向反侧
                sideSign = player.FacingRight ? -1f : 1f;
            }
            else
            {
                sideSign = player.FacingRight ? 1f : -1f;
                if (!KeepCompanionOnFacingSide)
                {
                    // 保持世界空间固定侧（转身不穿越玩家）
                    sideSign = GlobalPosition.X >= anchor.X ? 1f : -1f;
                }
            }

            // 正弦浮动
            float hover = Mathf.Sin(_hoverClock * Mathf.Tau * FloatFrequency) * FloatAmplitude;
            return anchor + new Vector2(FollowOffset.X * sideSign, FollowOffset.Y + hover);
        }

        /// <summary>射线碰撞（类似 ECore）：自由游走时从当前位置向移动目标发射线，
        /// 命中墙体则移动到命中点贴墙停住。仅"自由游走"状态检测：
        /// - 执行主动任务时由调用方跳过这项检测
        /// - 跟随模式不检测</summary>
        private Vector2 ApplyRayCollision(Vector2 from, Vector2 to)
        {
            if (!ClampToBoundary) return to;
            if (_mode != RoamMode.FreeRoam) return to;            // 非自由模式（含跟随模式）

            Vector2 dir = to - from;
            if (dir.LengthSquared() < 0.0001f) return to;

            var query = new PhysicsRayQueryParameters2D
            {
                From = from,
                To = to,
                CollisionMask = BoundaryCollisionMask,
                Exclude = new Godot.Collections.Array<Rid> { GetRid() }, // 排除自身碰撞体
                CollideWithAreas = false,
                CollideWithBodies = true,
            };
            var result = GetWorld2D().DirectSpaceState.IntersectRay(query);
            if (result.Count == 0) return to;

            // 命中：移动到命中点并略微回退（贴墙停住，避免贴边抖动）
            Vector2 hitPos = result["position"].AsVector2();
            return hitPos - dir.Normalized() * 2f;
        }

        /// <summary>生成环形区域（Min~Max）内的随机游走目标点。</summary>
        private Vector2 GenerateWanderTarget(Vector2 anchor)
        {
            float angle = GD.Randf() * Mathf.Tau;
            float radius = Mathf.Lerp(MoveRangeMin, MoveRangeMax, GD.Randf());
            return anchor + new Vector2(Mathf.Cos(angle), Mathf.Sin(angle)) * radius;
        }

        public void StopMoving() => ResetMovement();

        /// <summary>即时动作不改变移动目标和跟随模式。</summary>
        public void TriggerAction()
        {
            if (!IsCompanionAvailable || Flight != null || Tasks is { Active: true }) return;
            PlayInstantAction();
        }

        private void PlayInstantAction()
        {
            if (_machine?.CurrentState is States.P2ActionState action) action.PlayOnce();
            else if (_machine?.CurrentState is States.P2WalkState or States.P2IdleState && _machine.HasState("Action"))
                _machine.ChangeState("Action");
        }

        internal void TaskPoseChanged()
        {
            if (!IsInsideTree() || !GodotObject.IsInstanceValid(_machine) || IsStunned) return;
            UpdateMotionState();
            if (Tasks is { Active: true, Stage: P2TaskStage.Opening }) PlayInstantAction();
        }

        internal bool? ActionFinished(string? expectedAnimation = null)
        {
            if (_sprite == null || !_sprite.HasMethod("get_state")) return null;
            var state = _sprite.Call("get_state").AsGodotObject();
            var entry = state?.Call("get_current", 0).AsGodotObject();
            if (expectedAnimation != null && entry?.Call("get_animation").AsGodotObject()
                ?.Call("get_name").AsString() != expectedAnimation) return null;
            return entry != null && entry.HasMethod("is_complete") ? entry.Call("is_complete").AsBool() : null;
        }

        private void UpdateMotionState(bool healing = false)
        {
            var sm = _machine;
            if (sm == null) return;
            string current = sm.CurrentState?.Name ?? string.Empty;
            if (current == "Action" && Tasks is not { Active: true, Stage: not P2TaskStage.Opening }) return;
            if (current is not ("Walk" or "Idle" or "Action" or "Hold" or "Carry")) return;

            bool moving = healing || _stationed || Tasks is { Active: true } ? _taskMoving : _moveTarget.HasValue || _mode == RoamMode.Follow;
            string targetState = moving ? "Walk" : "Idle";
            if (Tasks?.IsHoldingMechanism == true && sm.HasState("Hold")) targetState = "Hold";
            else if (Tasks?.IsReturningCargo == true && sm.HasState("Carry")) targetState = "Carry";
            if (current != targetState)
                sm.ChangeState(targetState);
        }

        public void OnAttackPassed(int damage, GameActor? attacker, TargetableFactions targets)
        {
            if (targets.HasFlag(TargetableFactions.Player) && attacker != Player)
                TakeDamage(damage, attacker: attacker);
        }

        public void TakeDamage(int damage, Vector2? attackOrigin = null, GameActor? attacker = null,
            DamageSource damageSource = DamageSource.DirectAttack)
        {
            if (_decoyActive || damage <= 0 || !IsCompanionAvailable || _hitInvincibilityRemaining > 0 || attacker is SamplePlayer) return;
            Stun(StunDuration);
        }

        internal P2Treatment? Treatment { get; private set; }
        internal bool CanApproachForSupport => !_decoyActive && Treatment == null && Tasks is not { Active: true }
            && Flight == null && Guard == null && _machine?.CurrentState is States.P2WalkState or States.P2IdleState;
        private bool _treatmentRecovery;
        private bool _decoyActive;
        private Node2D? _decoyVisual;
        internal bool IsDecoyActive => _decoyActive;

        internal void BeginTreatment(P2Treatment treatment)
        {
            if (treatment.Downed != null)
            {
                Tasks?.Cancel();
                Flight?.End();
                _stunRemaining = 0;
            }
            ResetMovement();
            Velocity = Vector2.Zero;
            _treatmentRecovery = false;
            Treatment = treatment;
            float side = GlobalPosition.X < PlayerPosition.X ? -1 : 1;
            treatment.Offset = treatment.FixedTarget.HasValue
                ? Vector2.Zero : Vector2.Right * side * Mathf.Max(1, treatment.Settings.StandOff);
            _machine?.ChangeState("Walk");
        }

        private void MoveForTreatment(P2Treatment treatment, float delta)
        {
            Vector2 target;
            if (treatment.FixedTarget.HasValue)
                target = treatment.FixedTarget.Value;
            else
            {
                if (Kuros.Scenes.RoomScope2D.TryResolve(Player!, out var room) && room != null
                    && !room.Contains(PlayerPosition + treatment.Offset) && room.Contains(PlayerPosition - treatment.Offset))
                    treatment.Offset *= -1;
                target = PlayerPosition + treatment.Offset;
            }
            GlobalPosition = GlobalPosition.MoveToward(target, Mathf.Max(1, treatment.Settings.ApproachSpeed) * delta);
            UpdateDynamicLayering();
            bool arrived = GlobalPosition.IsEqualApprox(target);
            UpdateVisualFacing(arrived ? PlayerPosition : target);
            if (!arrived)
            {
                if (treatment.Acting)
                {
                    treatment.Acting = false;
                    _machine?.ChangeState("Walk");
                }
                return;
            }
            float impact = treatment.Settings.ActionImpact;
            if (!treatment.Acting)
            {
                if (treatment.Downed is { } waiting && waiting.Elapsed + impact < waiting.MinimumSeconds)
                {
                    _machine?.ChangeState("Idle");
                    return;
                }
                TriggerAction();
                treatment.Acting = true;
            }
            if (treatment.Downed is { } downed && downed.Elapsed < downed.MinimumSeconds) return;
            if (_machine?.CurrentState is not States.P2ActionState action)
            {
                treatment.Impact = true;
                return;
            }
            float elapsed = _sprite != null && _sprite.HasMethod("get_track_time")
                ? _sprite.Call("get_track_time").AsSingle() : action.Elapsed;
            treatment.Impact = elapsed >= impact;
        }

        internal void EndTreatment()
        {
            _treatmentRecovery = Treatment is { Impact: true };
            Treatment = null;
            ResetMovement();
            if (IsInsideTree() && !IsStunned && Tasks is not { Active: true } && Flight == null &&
                (_machine?.CurrentState is States.P2WalkState || !_treatmentRecovery && _machine?.CurrentState is States.P2ActionState))
                _machine.ChangeState("Idle");
        }

        public void Stun(float duration)
        {
            if (_decoyActive || Treatment?.Downed != null || duration <= 0 || !float.IsFinite(duration) || !IsInsideTree()) return;
            _stunRemaining = Mathf.Max(_stunRemaining, duration);
            _hitInvincibilityRemaining = _stunRemaining + HitInvincibilityDuration;
            Tasks?.Interrupt();
            ResetMovement();
            Velocity = Vector2.Zero;
            _machine?.ChangeState("Stun");
        }

        private Action? _interruptDecoy;
        internal void InterruptDecoyByCommand() => _interruptDecoy?.Invoke();

        internal void BeginDecoy(Node2D? hologram, Action interrupt)
        {
            _interruptDecoy = interrupt;
            _decoyActive = true;
            _decoyVisual = hologram;
            _treatmentRecovery = false;
            Treatment = null;
            ResetMovement();
            Velocity = Vector2.Zero;
            if (hologram == null) return;
            if (hologram.GetParent() != this) AddChild(hologram);
            if (_sprite is CanvasItem sprite) sprite.Visible = false;
            if (_outline is CanvasItem outline) outline.Visible = false;
        }

        internal void EndDecoy()
        {
            if (!_decoyActive) return;
            _decoyActive = false;
            _interruptDecoy = null;
            _decoyVisual = null;
            if (_sprite is CanvasItem sprite) sprite.Visible = true;
            if (_outline is CanvasItem outline) outline.Visible = true;
            ResetMovement();
            Velocity = Vector2.Zero;
            if (IsInsideTree() && !IsStunned && Treatment == null && Tasks is not { Active: true } && Flight == null
                && _machine?.CurrentState is not (States.P2IdleState or States.P2WalkState))
                _machine?.ChangeState("Idle");
        }

        /// <summary>解析玩家/精灵/锚点引用（三级回退：相对路径 → ../归一化 → 组回退）。</summary>
        private void ResolveReferences()
        {
            if (Player == null)
            {
                _companionAnchor = null;
                _player = GetNodeOrNull<SamplePlayer>(PlayerPath)
                    ?? GetNodeOrNull<SamplePlayer>(NormalizeRelativePath(PlayerPath));
                if (Player == null || _player!.GetWorld2D() != GetWorld2D())
                {
                    _player = null;
                    foreach (var candidate in GetTree().GetNodesInGroup("player"))
                        if (candidate is SamplePlayer player && !player.IsQueuedForDeletion() && player.GetWorld2D() == GetWorld2D())
                        {
                            _player = player;
                            break;
                        }
                }
            }

            if (_player == null)
            {
                _companionAnchor = null;
                return;
            }

            if (_companionAnchor == null || !IsInstanceValid(_companionAnchor) || !_companionAnchor.IsInsideTree())
            {
                _companionAnchor = _player.GetNodeOrNull<Node2D>(CompanionAnchorPath)
                    ?? _player.FindChild(CompanionAnchorPath.ToString(), recursive: true, owned: false) as Node2D;
            }
        }

        /// <summary>动态渲染层级：按 Y 差（或朝向）切换 ZIndex，实现前后遮挡。</summary>
        private void UpdateDynamicLayering()
        {
            if (!EnableDynamicLayering || _player == null)
            {
                return;
            }

            if (AlwaysFollowBehindPlayer)
            {
                // 跟随背后：固定在后层
                ZIndex = _player.ZIndex + BackLayerDelta;
                return;
            }

            if (LayerByFacingDirection)
            {
                // 按朝向判断前后：与玩家朝向同侧在前
                float xDiff = GlobalPosition.X - _player.GlobalPosition.X;
                if (Mathf.Abs(xDiff) > Mathf.Max(0f, LayerSwitchDeadZone))
                {
                    bool sameSideAsFacing = _player.FacingRight ? xDiff >= 0f : xDiff <= 0f;
                    _layerSign = sameSideAsFacing ? 1 : -1;
                }
            }
            else
            {
                // 按 Y 差判断前后：Y 更大（下方）在前
                float yDiff = GlobalPosition.Y - _player.GlobalPosition.Y;
                if (Mathf.Abs(yDiff) > Mathf.Max(0f, LayerSwitchDeadZone))
                {
                    _layerSign = yDiff >= 0f ? 1 : -1;
                }
            }

            int delta = _layerSign >= 0 ? FrontLayerDelta : BackLayerDelta;
            ZIndex = _player.ZIndex + delta;
        }

        /// <summary>
        /// 常规移动按自身目标判断朝向，携带飞行由飞行会话同步玩家朝向。
        /// Spine 角色翻转用 Scale.X（同 GameActor 的 spine 翻转方式），保留原缩放绝对值（P2 根 Scale 0.33）。
        /// </summary>
        private void UpdateVisualFacing(Vector2 target)
        {
            if (_player == null)
            {
                return;
            }

            // 按移动 X 轴方向朝向（垂直移动/站定保持当前朝向，不受玩家朝向影响）
            float dx = target.X - GlobalPosition.X;
            if (Mathf.Abs(dx) < 0.1f) return;
            SetVisualFacing(dx > 0f);
        }

        internal void SetVisualFacing(bool right)
        {
            float sign = right ? 1f : -1f;

            // 主精灵
            if (_sprite != null)
                _sprite.Scale = new Vector2(Mathf.Abs(_sprite.Scale.X) * sign, _sprite.Scale.Y);

            // 诱饵全息投影
            if (_decoyVisual != null && GodotObject.IsInstanceValid(_decoyVisual))
                _decoyVisual.Scale = new Vector2(Mathf.Abs(_decoyVisual.Scale.X) * sign, _decoyVisual.Scale.Y);

            // OutlineLayer 下的描边精灵同步翻转
            var outlineLayer = _outline;
            if (outlineLayer == null) return;
            foreach (Node child in outlineLayer.GetChildren())
            {
                if (child is Node2D outline)
                    outline.Scale = new Vector2(Mathf.Abs(outline.Scale.X) * sign, outline.Scale.Y);
            }
        }

        /// <summary>相对路径归一化：无 ../ 前缀时补上（相对本节点的路径统一为 ../ 形式）。</summary>
        private static NodePath NormalizeRelativePath(NodePath path)
        {
            string text = path.ToString();
            if (string.IsNullOrWhiteSpace(text) || text.StartsWith("../", System.StringComparison.Ordinal))
            {
                return path;
            }

            return new NodePath($"../{text}");
        }
    }
}
