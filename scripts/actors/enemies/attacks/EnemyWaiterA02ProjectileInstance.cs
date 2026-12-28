using Godot;
using Kuros.Core;
using Kuros.Core.Events;
using Kuros.Fx;
using Kuros.Actors.Heroes;
using Kuros.Actors.Heroes.States;

namespace Kuros.Actors.Enemies.Attacks
{
    /// <summary>
    /// 单个飞碟沿轮盘给出的方向飞行。命中有效目标后造成伤害和击退，到达终点后销毁。
    /// </summary>
    public partial class EnemyWaiterA02ProjectileInstance : Node2D, IAttackContextReceiver
    {
        internal const float DefaultDistance = 800f;
        /// <summary>每个碟子的发射距离（像素）。</summary>
        [Export] public float ProjectileDistance { get; set; } = DefaultDistance;

        /// <summary>飞行总时长（秒）。</summary>
        [Export] public float Duration { get; set; } = 0.8f;

        /// <summary>抛物线峰值高度（像素，正值向上）。</summary>
        [Export] public float PeakHeight { get; set; } = 300f;

        /// <summary>飞行途中每秒旋转角度（度）。正值顺时针，负值逆时针，0 不旋转。</summary>
        [Export] public float RotationDegreesPerSecond { get; set; } = 360f;

        [Export(PropertyHint.Flags, "Player,Enemy,WorldItem")]
        public TargetableFactions TargetableFactions = TargetableFactions.Player | TargetableFactions.WorldItem;
        [Export] public bool AllowSelfDamage { get; set; } = false;

        /// <summary>命中时造成的伤害。</summary>
        [Export] public int Damage { get; set; } = 1;

        /// <summary>击退距离（像素）。</summary>
        [Export] public float KnockbackDistance { get; set; } = 50f;

        /// <summary>击退时长（秒）。</summary>
        [Export] public float KnockbackDuration { get; set; } = 0.18f;

        /// <summary>检测碰撞的 Area2D 节点路径（相对于此根节点）。</summary>
        [Export] public NodePath HitboxPath = new NodePath("Area2D");

        private Vector2 _startPos;
        private Vector2 _targetPos;
        private float _elapsed;
        private bool _launched;
        private Area2D? _hitbox;
        private bool _hasHit;

        /// <summary>飞行方向（起点→目标），供方向性屏障（FireWallA）判定。</summary>
        private Vector2 FlightDirection
        {
            get
            {
                var dir = (_targetPos - _startPos).Normalized();
                return dir == Vector2.Zero ? Vector2.Right : dir;
            }
        }
        public GameActor? Attacker { get; set; }
        public AttackContext? AttackContext { get; set; }
        private Node2D? _visual;

        public override void _Ready()
        {
            if (AttackContext != null)
            {
                var self = AllowSelfDamage;
                AttackContext.ApplyPermissions(ref TargetableFactions, ref self, directed: true);
                AllowSelfDamage = self;
            }
            _visual = GetNodeOrNull<Node2D>("Visual");

            // 获取 hitbox（用于检测碰撞）
            if (!HitboxPath.IsEmpty)
            {
                _hitbox = GetNodeOrNull<Area2D>(HitboxPath);
            }

            if (_hitbox != null && AttackContext?.IsRestricted != true)
            {
                _hitbox.CollisionMask = DamageDispatcher.IncludeFeedback(_hitbox.CollisionMask, TargetableFactions);
                _hitbox.AreaEntered += OnHitboxAreaEntered;
                _hitbox.BodyEntered += OnHitboxBodyEntered;
            }

            SetPhysicsProcess(true);
        }

        public override void _PhysicsProcess(double delta)
        {
            if (AttackContext?.IsCancelled == true || EnemyAttackLifetime.IsCancelled(this))
            {
                QueueFree();
                return;
            }
            if (!_launched)
            {
                // 第一帧：记录起点
                _startPos = GlobalPosition;
                _launched = true;
                return;
            }

            _elapsed += (float)delta;
            float t = Mathf.Clamp(_elapsed / Duration, 0f, 1f);

            GlobalPosition = _startPos.Lerp(_targetPos, t) + ArcOffset(t);
            if (AttackContext is { IsRestricted: true } context)
            {
                if (!context.Contains(this)) { QueueFree(); return; }
                foreach (var actor in context.TargetsInArea(_hitbox))
                {
                    if (!context.TryDamage(actor, Damage, GlobalPosition)) continue;
                    if (KnockbackDistance > 0f && AttackContext.Live(actor) && context.Allows(actor))
                        actor.ApplyKnockbackDisplacement(PushDirection(actor.GlobalPosition), KnockbackDistance,
                            Mathf.Max(KnockbackDuration, 0.01f));
                    QueueFree();
                    return;
                }
            }

            // 旋转只作用于视觉层（飞旋的碟子）：判定 Area2D 固定不随旋转偏移
            if (Mathf.Abs(RotationDegreesPerSecond) > 0.01f)
            {
                if (_visual != null)
                    _visual.RotationDegrees += RotationDegreesPerSecond * (float)delta;
                else
                    RotationDegrees += RotationDegreesPerSecond * (float)delta; // 兼容无 Visual 节点的旧结构
            }

            // 到达终点
            if (t >= 1f)
            {
                OnArrived();
            }
        }

        private Vector2 ArcOffset(float t) => Vector2.Up * (Mathf.Sin(t * Mathf.Pi) * PeakHeight);

        /// <summary>用飞碟实际抛物线求出穿过目标的出射角，只在第一发时取样。</summary>
        internal float OpeningAngle(Vector2 aim)
        {
            Vector2 offset = aim - GlobalPosition;
            if (offset.LengthSquared() >= ProjectileDistance * ProjectileDistance || offset.IsZeroApprox())
                return offset.Angle();

            // 时刻 t 的整圈飞碟以弧线偏移为圆心，半径为射程乘 t。二分求目标落在圈上的时刻。
            float low = 0f, high = 1f;
            for (int i = 0; i < 12; i++)
            {
                float t = (low + high) * 0.5f;
                float radius = ProjectileDistance * t;
                if ((offset - ArcOffset(t)).LengthSquared() > radius * radius) low = t;
                else high = t;
            }
            return (offset - ArcOffset(high)).Angle();
        }

        public void SetAttacker(GameActor attacker)
        {
            Attacker = attacker;
        }

        /// <summary>
        /// 初始化落点。由创建者（EnemyWaiterA02WheelAttackController）调用。
        /// </summary>
        public void SetTargetPosition(Vector2 targetPos)
        {
            _targetPos = targetPos;
        }

        /// <summary>
        /// 初始化发射方向。由创建者调用，用于计算落点。
        /// </summary>
        public void SetDirectionAndDistance(Vector2 direction, float distance)
        {
            _targetPos = GlobalPosition + direction.Normalized() * distance;
        }

        public override void _ExitTree()
        {
            if (_hitbox != null && AttackContext?.IsRestricted != true)
            {
                _hitbox.AreaEntered -= OnHitboxAreaEntered;
                _hitbox.BodyEntered -= OnHitboxBodyEntered;
            }

            base._ExitTree();
        }

        private void OnHitboxAreaEntered(Area2D area)
        {
            if (_hasHit) return;

            if (!AllowSelfDamage && DamageDispatcher.BelongsToActor(area, Attacker)) return;

            bool dealt = DamageDispatcher.DealDamage(area, Damage, GlobalPosition, Attacker,
                DamageSource.DirectAttack, TargetableFactions, AllowSelfDamage, _hitbox, FlightDirection,
                impact: new(PushDirection(area.GlobalPosition), KnockbackDistance, KnockbackDuration));
            if (!dealt) return;

            if (DamageDispatcher.ResolveDamageReceiver(area, TargetableFactions) is SamplePlayer player)
                TryApplyPlayerKnockback(player);

            _hasHit = true;
            QueueFree();
        }

        private void OnHitboxBodyEntered(Node body)
        {
            if (_hasHit) return;

            if (!AllowSelfDamage && DamageDispatcher.BelongsToActor(body, Attacker)) return;

            bool dealt = DamageDispatcher.DealDamage(body, Damage, GlobalPosition, Attacker,
                DamageSource.DirectAttack, TargetableFactions, AllowSelfDamage, _hitbox, FlightDirection,
                impact: body is Node2D target ? new(PushDirection(target.GlobalPosition), KnockbackDistance, KnockbackDuration) : default);
            if (!dealt) return;

            if (body is SamplePlayer player)
                TryApplyPlayerKnockback(player);

            _hasHit = true;
            QueueFree();
        }

        private Vector2 PushDirection(Vector2 position)
            => position == GlobalPosition ? Vector2.Right : (position - GlobalPosition).Normalized();

        private void TryApplyPlayerKnockback(SamplePlayer player)
        {
            Vector2 knockbackDir = PushDirection(player.GlobalPosition);

            float clampedDuration = Mathf.Max(KnockbackDuration, 0.01f);
            float clampedDistance = Mathf.Max(0f, KnockbackDistance);
            if (clampedDistance <= 0f)
            {
                return;
            }

            // 对于 MainCharacter，先只读地看一眼这一下允不允许被击退（无敌帧/护盾格挡时为 false）——
            // 决定下面的 Frozen 外部位移跟不跟；真正的放行与消费在 ApplyKnockbackDisplacement 内部
            // （EFFECT_STANDARD 第四条）。
            if (player is Kuros.Actors.Heroes.MainCharacter mainCharacter
                && !mainCharacter.HasPendingHitKnockback)
            {
                return;
            }

            // 位移驱动击退：受击方 Hit 状态在 clampedDuration 内匀减速滑完 clampedDistance
            player.ApplyKnockbackDisplacement(knockbackDir, clampedDistance, clampedDuration);

            // 如果玩家在 Frozen 状态，应用外部位移（平均速度 = distance/duration）
            ApplyFrozenExternalDisplacement(player,
                knockbackDir * (clampedDistance / clampedDuration), clampedDuration);
        }

        private void ApplyFrozenExternalDisplacement(SamplePlayer player, Vector2 velocity, float duration)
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

        private void OnArrived()
        {
            // 到达落点后销毁
            SetPhysicsProcess(false);
            QueueFree();
        }
    }
}
