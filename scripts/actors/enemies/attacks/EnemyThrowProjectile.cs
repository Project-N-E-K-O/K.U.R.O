using System;
using Godot;
using Kuros.Core;
using Kuros.Core.Effects;
using Kuros.Effects;
using Kuros.Fx;

namespace Kuros.Actors.Enemies.Attacks
{
    /// <summary>
    /// 敌方与友方共用的抛物线投掷物。
    ///
    /// 工作流程：
    ///   1. _Ready() 时快照行动目标。外部指定表现落点时，改由调用方推进飞行，落地效果自行结算。
    ///   2. 第一帧 _PhysicsProcess 记录实际生成位置（GlobalPosition 已由外部设置）
    ///   3. 后续帧按参数化抛物线公式移动，不触发任何碰撞/伤害检测
    ///   4. 到达落点后：生成 ImpactEffectScene（若已配置），然后 QueueFree 自身
    ///
    /// 抛物线公式（来自 RigidBodyWorldItemEntity）：
    ///   x = lerp(startX, targetX, t)
    ///   y = lerp(startY, targetY, t) - sin(t * π) * PeakHeight
    ///   其中 t = elapsed / Duration ∈ [0, 1]
    /// </summary>
    public partial class EnemyThrowProjectile : Node2D, IAttackContextReceiver
    {
        /// <summary>飞行总时长（秒）。</summary>
        [Export] public float Duration { get; set; } = 0.8f;

        /// <summary>抛物线峰值高度（像素，正值向上）。</summary>
        [Export] public float PeakHeight { get; set; } = 300f;

        /// <summary>飞行途中每秒旋转角度（度）。正值顺时针，负值逆时针，0 不旋转。</summary>
        [Export] public float RotationDegreesPerSecond { get; set; } = 360f;

        /// <summary>落地后依次生成的特效场景列表（Node2D）。为空时跳过。</summary>
        [Export] public PackedScene[] ImpactEffectScenes { get; set; } = Array.Empty<PackedScene>();

        /// <summary>落点指示器预制体（可选）。设置后会在目标位置提前显示落点警告。</summary>
        [Export] public PackedScene? LandingIndicatorPrefab = null;

        /// <summary>落点相对目标当前位置的随机散布半径（像素）。0 表示精确落在目标位置。
        /// 多个敌人同时投掷时避免所有投掷物叠在同一个落点；落点指示器跟随散布后的真实落点。</summary>
        [Export(PropertyHint.Range, "0,600,1")] public float ScatterRadius { get; set; } = 0f;

        /// <summary>散布的最小半径（像素）。大于 0 时在目标周围作环形分布。</summary>
        [Export(PropertyHint.Range, "0,600,1")] public float ScatterMinRadius { get; set; } = 0f;

        public GameActor? Attacker { get; set; }
        public AttackContext? AttackContext { get; set; }

        /// <summary>本次投掷的最终落点（散布后），供调试/探针读取。</summary>
        public Vector2 TargetPosition => _targetPos;
        public Vector2 LaunchPosition => _startPos;

        private Vector2 _startPos;
        private Vector2 _targetPos;
        private float _elapsed;
        private bool _explicitTarget;
        private bool _launched;
        private Node? _landingIndicator;

        /// <summary>外部给出已散布的世界落点。保留预制体的飞行参数和完整落地效果。</summary>
        internal void ConfigureFlight(Vector2 target)
        {
            _targetPos = target;
            _explicitTarget = true;
        }

        internal Vector2 SampleScatter(RandomNumberGenerator? rng = null)
        {
            if (ScatterRadius <= 0) return Vector2.Zero;
            float radius = Mathf.Max(Mathf.Sqrt(rng?.Randf() ?? GD.Randf()) * ScatterRadius, ScatterMinRadius);
            return Vector2.FromAngle((rng?.Randf() ?? GD.Randf()) * Mathf.Tau) * radius;
        }

        public override void _Ready()
        {
            if (_explicitTarget)
            {
                _startPos = GlobalPosition;
                SetPhysicsProcess(false);
                SpawnLandingIndicator();
                return;
            }

            // 只在发射时取样一次。换目标或目标离场不改变已预警的落点。
            if (AttackContext == null && Attacker is SampleEnemy enemy)
                AttackContext = AttackContext.Capture(enemy);
            var target = AttackContext?.ResolveTarget();
            if (target == null)
            {
                SetPhysicsProcess(false);
                QueueFree();
                return;
            }
            _targetPos = target.GlobalPosition + SampleScatter();

            SpawnLandingIndicator();

            SetPhysicsProcess(true);
        }

        private void SpawnLandingIndicator()
        {
            if (LandingIndicatorPrefab == null) return;

            var indicator = LandingIndicatorPrefab.Instantiate<Node>();
            Kuros.Fx.EnemyAttackLifetime.Inherit(indicator, this);
            _landingIndicator = indicator;
            GetParent()?.AddChild(indicator);

            if (indicator is Node2D indicator2D)
                indicator2D.GlobalPosition = _targetPos;

            if (indicator is LandingIndicator li)
            {
                li.WarningDuration = Duration;
                li.Start();
            }
            else
            {
                var childLi = indicator.GetNodeOrNull<LandingIndicator>(".");
                if (childLi != null)
                {
                    childLi.WarningDuration = Duration;
                    childLi.Start();
                }
            }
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
                // 第一帧：GlobalPosition 已由 SpawnEffectAtEnemy 设置完毕，记录起点
                _startPos = GlobalPosition;
                _launched = true;
                return;
            }

            AdvanceFlight((float)delta);
        }

        /// <summary>真实敌人和外部机关共用同一条抛物线和落地时刻。</summary>
        internal bool AdvanceFlight(float delta)
        {
            _elapsed += delta;
            float t = Mathf.Clamp(_elapsed / Duration, 0f, 1f);

            GlobalPosition = t >= 1f ? _targetPos
                : _startPos.Lerp(_targetPos, t) + Vector2.Up * Mathf.Sin(t * Mathf.Pi) * PeakHeight;
            RotationDegrees += RotationDegreesPerSecond * delta;
            if (t < 1f) return false;
            OnArrived();
            return true;
        }

        private void OnArrived()
        {
            if (IsQueuedForDeletion() || EnemyAttackLifetime.IsCancelled(this)
                || AttackContext is { } context && (context.IsCancelled || !context.Contains(this)))
            {
                QueueFree();
                return;
            }
            SetPhysicsProcess(false);

            foreach (var scene in ImpactEffectScenes)
            {
                if (scene == null) continue;
                var fx = scene.Instantiate<Node>();
                // 外部指定落点不改动效果的绘制层。需要覆盖的实例由机关自行配置。
                Kuros.Fx.EnemyAttackLifetime.Inherit(fx, this);

                if (!AttackContext.TryBind(fx, Attacker, AttackContext)) { fx.Free(); continue; }

                // 仅逻辑效果交给宿主，定时炸弹使用下方独立世界节点分支。
                if (fx is ActorEffect actorEffect && Attacker?.EffectController != null)
                {
                    if (actorEffect is IWorldSpawnable worldSpawnable)
                        worldSpawnable.WorldSpawnPosition = GlobalPosition;
                    Attacker.ApplyEffect(actorEffect);
                    continue;
                }

                if (fx is Node2D fx2d)
                {
                    var parent = GetParent();
                    if (parent == null) { fx2d.Free(); continue; }
                    Kuros.Fx.DestructionVisuals.Configure(fx2d, this, GetNodeOrNull<Node2D>("Sprite2D"));
                    Kuros.Fx.DestructionVisuals.PlaceAndAdd(fx2d, parent, GlobalPosition);
                }
                else
                {
                    GetParent()?.AddChild(fx);
                    foreach (var child in fx.GetChildren())
                    {
                        if (child is Node2D childNode2D)
                        {
                            childNode2D.GlobalPosition = GlobalPosition;
                            break;
                        }
                    }
                }
            }

            if (GodotObject.IsInstanceValid(_landingIndicator)) _landingIndicator!.QueueFree();
            QueueFree();
        }

        public override void _ExitTree()
        {
            if (GodotObject.IsInstanceValid(_landingIndicator)) _landingIndicator!.QueueFree();
            base._ExitTree();
        }
    }
}
