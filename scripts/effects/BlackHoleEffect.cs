using Godot;
using System.Collections.Generic;
using Kuros.Core;
using Kuros.Core.Events;
using Kuros.Fx;

namespace Kuros.Effects
{
    /// <summary>
    /// 黑洞效果（世界空间 Node2D 效果，非 ActorEffect）：
    /// Area2D 为伤害区域（从 .tscn 获取），目标进入后按 DamageInterval 结算伤害。
    /// AdsorbRadius 为吸附范围；受损物和家具通过 IGravityPullable 决定是否接受牵引。
    /// 支持多个黑洞重叠。
    ///
    /// 使用 Node2D 而非 ActorEffect：投掷落点的世界效果，不参与 EffectId 去重与
    /// Actor 生命周期绑定——多投掷各自独立。
    /// </summary>
    [GlobalClass]
    public partial class BlackHoleEffect : Node2D, IAttackerProvider
    {
        [ExportGroup("Damage")]
        [Export(PropertyHint.Flags, "Player,Enemy,WorldItem")]
        public TargetableFactions TargetableFactions = TargetableFactions.Enemy | TargetableFactions.WorldItem;

        /// <summary>物理目标发现层：Environment/HitArea、Actor、WorldItem；伤害阵营仍由 DamageDispatcher 过滤。</summary>
        [Export(PropertyHint.Layers2DPhysics)] public uint TargetCollisionMask { get; set; } = 1u | 2u | 8u;

        /// <summary>每次造成的伤害量。</summary>
        [Export(PropertyHint.Range, "1,999,1")]
        public int DamagePerTick { get; set; } = 10;

        /// <summary>伤害间隔（秒）。</summary>
        [Export(PropertyHint.Range, "0.1,10,0.1")]
        public float DamageInterval { get; set; } = 1.0f;

        [Export(PropertyHint.Range, "0,600,0.1")] public float Duration { get; set; } = 5.0f;

        [ExportGroup("Adsorb")]
        /// <summary>普通 Actor 的牵引阵营；显式实现 IGravityPullable 的对象使用自己的 AllowGravityPull。</summary>
        [Export(PropertyHint.Flags, "Player,Enemy,WorldItem")]
        public TargetableFactions ActorPullFactions { get; set; } = TargetableFactions.Enemy;
        /// <summary>牵引地面位移的障碍层；默认使用环境层，碰到墙体时截短移动。</summary>
        [Export(PropertyHint.Layers2DPhysics)] public uint GravityPullObstacleMask { get; set; } = 1u;
        /// <summary>吸附范围半径（物理吸附）。</summary>
        [Export(PropertyHint.Range, "50,1000,10")]
        public float AdsorbRadius { get; set; } = 300f;

        /// <summary>吸附速度拉扯力量。</summary>
        [Export(PropertyHint.Range, "100,2000,50")]
        public float AdsorbForce { get; set; } = 400f;

        /// <summary>吸附时的速度衰减（<1 减速）。</summary>
        [Export(PropertyHint.Range, "0.5,1,0.01")]
        public float AdsorbVelocityDamping { get; set; } = 0.95f;

        /// <summary>直接位置牵引最小速度（像素/秒），保证可见吸附效果。</summary>
        [Export(PropertyHint.Range, "10,2000,10")]
        public float PullMinPixelsPerSecond { get; set; } = 420f;

        /// <summary>进入中心区后快速收束的半径。</summary>
        [Export(PropertyHint.Range, "0,200,1")]
        public float CenterSnapRadius { get; set; } = 72f;

        /// <summary>中心区额外速度衰减。</summary>
        [Export(PropertyHint.Range, "0.5,0.99,0.01")]
        public float CenterSnapDamping { get; set; } = 0.72f;

        /// <summary>初始强吸阶段持续时间（不造成伤害）。</summary>
        [Export(PropertyHint.Range, "0,3,0.05")]
        public float PullOnlyDuration { get; set; } = 0.0f;

        /// <summary>初始强吸阶段吸附力倍率。</summary>
        [Export(PropertyHint.Range, "1,6,0.1")]
        public float PullBurstMultiplier { get; set; } = 3.6f;

        /// <summary>投掷者（由投掷系统 IAttackerProvider 注入）。</summary>
        public GameActor? Attacker { get; set; }
        private WorldAttackRoom _origin;

        private Area2D? _damageArea;
        private bool _areaSignalsConnected;
        private double _elapsed = 0.0;
        private readonly Dictionary<Node, float> _damageTimers = new();
        // 多个碰撞体可属于同一家具，最后一个碰撞体退出时才停止该接收者的伤害计时。
        private readonly Dictionary<Node2D, Node> _damageBodyReceivers = new();
        private Vector2 _blackHoleCenter = Vector2.Zero;

        public override void _Ready()
        {
            _origin = new WorldAttackRoom(this, Attacker);
            ProcessPhysicsPriority = 100;

            _damageArea = GetNodeOrNull<Area2D>("Area2D");
            if (_damageArea == null) return;

            _damageArea.CollisionMask = TargetCollisionMask;
            _damageArea.Monitoring = true;
            _damageArea.BodyEntered += OnBodyEntered;
            _damageArea.BodyExited += OnBodyExited;
            _areaSignalsConnected = true;
        }

        public override void _Process(double delta)
        {
            // 位置可能在 _Ready 之后才被生成器设置（AddChild → 设 GlobalPosition 的顺序），
            // 不能缓存初始位置——伤害/吸附查询统一使用实时中心。
            _blackHoleCenter = GlobalPosition;
            _elapsed += delta;

            if (_elapsed >= PullOnlyDuration && _damageTimers.Count > 0)
            {
                foreach (var target in new List<Node>(_damageTimers.Keys))
                {
                    if (!CanAffect(target))
                    {
                        _damageTimers.Remove(target);
                        continue;
                    }
                    _damageTimers[target] += (float)delta;
                    if (_damageTimers[target] >= DamageInterval)
                    {
                        _damageTimers[target] = 0f;
                        DealDamageToTarget(target);
                    }
                }
            }

            if (Duration > 0f && _elapsed >= Duration)
            {
                Cleanup();
                QueueFree();
            }
        }

        public override void _PhysicsProcess(double delta)
        {
            _blackHoleCenter = GlobalPosition;
            AttractNearbyTargets(delta);
        }

        public override void _ExitTree()
        {
            Cleanup();
            base._ExitTree();
        }

        private void OnBodyEntered(Node2D body)
        {
            var target = DamageDispatcher.ResolveDamageReceiver(body, TargetableFactions);
            if (target == null || !CanAffect(target)) return;
            _damageBodyReceivers[body] = target;
            if (_damageTimers.ContainsKey(target)) return;
            _damageTimers[target] = 0f;
            if (_elapsed >= PullOnlyDuration) DealDamageToTarget(target);
        }

        private void OnBodyExited(Node2D body)
        {
            if (!_damageBodyReceivers.Remove(body, out var target)) return;
            if (!_damageBodyReceivers.ContainsValue(target)) _damageTimers.Remove(target);
        }

        private bool CanAffect(Node target) => target is Node2D node && _origin.Allows(this, node)
            && !DamageDispatcher.BelongsToActor(target, Attacker)
            && (target is not GameActor actor || actor.AcceptsAttackContact && AttackContext.Live(actor));

        private void DealDamageToTarget(Node target)
        {
            if (!CanAffect(target)) return;
            DamageDispatcher.DealDamage(target, DamagePerTick, GlobalPosition, IsInstanceValid(Attacker) ? Attacker : null,
                DamageSource.AreaEffect, TargetableFactions);
        }

        /// <summary>
        /// 仅发出牵引请求；目标自己的入口处理免疫、碰撞和家具刚体同步。
        /// </summary>
        private void AttractNearbyTargets(double delta)
        {
            var targets = CollectTargetsInRadius();
            bool inPullOnlyPhase = _elapsed < PullOnlyDuration;
            float dt = (float)delta;

            foreach (var target in targets)
            {
                if (!CanAffect(target)) continue;
                var pullable = target as IGravityPullable;
                if (pullable != null && !pullable.CanBeGravityPulled) continue;
                Vector2 position = pullable?.GravityPullPosition ?? target.GlobalPosition;

                Vector2 direction = (_blackHoleCenter - position).Normalized();
                float distance = _blackHoleCenter.DistanceTo(position);
                if (distance > AdsorbRadius) continue;

                float effectiveRadius = Mathf.Max(AdsorbRadius, 1f);
                float t = 1.0f - Mathf.Clamp(distance / effectiveRadius, 0, 1);
                float attractForce = Mathf.Lerp(AdsorbForce * 0.38f, AdsorbForce, t);
                if (inPullOnlyPhase) attractForce *= PullBurstMultiplier;

                float pullSpeed = Mathf.Lerp(PullMinPixelsPerSecond, Mathf.Max(PullMinPixelsPerSecond, AdsorbForce), t);
                if (inPullOnlyPhase) pullSpeed *= PullBurstMultiplier;
                Vector2 destination = position.MoveToward(_blackHoleCenter, pullSpeed * dt);
                float damping = AdsorbVelocityDamping;
                if (distance <= CenterSnapRadius * 1.5f)
                {
                    destination = destination.Lerp(_blackHoleCenter, 0.5f);
                    damping *= CenterSnapDamping;
                }
                if (pullable != null)
                    pullable.ApplyGravityPull(destination - position, direction * attractForce * dt, damping, GravityPullObstacleMask);
                else if (target is GameActor actor)
                    actor.ApplyGravityPull(destination - position, direction * attractForce * dt, damping, GravityPullObstacleMask);
            }
        }

        /// <summary>
        /// 通过物理形状发现目标，沿父链解析家具包装根节点；同一对象只牵引一次。
        /// </summary>
        private List<Node2D> CollectTargetsInRadius()
        {
            var targets = new List<Node2D>();
            var seen = new HashSet<ulong>();
            var space = GetWorld2D()?.DirectSpaceState;
            if (space != null)
            {
                using var shape = new CircleShape2D { Radius = AdsorbRadius };
                using var query = new PhysicsShapeQueryParameters2D
                {
                    Shape = shape,
                    Transform = new Transform2D(0, _blackHoleCenter),
                    CollisionMask = TargetCollisionMask,
                    CollideWithBodies = true,
                    CollideWithAreas = true
                };

                foreach (var hit in space.IntersectShape(query, 256))
                {
                    if (!hit.TryGetValue("collider", out Variant v)) continue;
                    if (v.As<GodotObject>() is not Node collider || !IsInstanceValid(collider) || collider.IsQueuedForDeletion()) continue;
                    for (Node? current = collider; current != null; current = current.GetParent())
                    {
                        if (current is not Node2D target) continue;
                        if (target is not IGravityPullable && target is not GameActor) continue;
                        // 显式能力优先：固定受损物即使属于 Actor，也不得落回普通角色牵引路径。
                        if (target is not IGravityPullable
                            && DamageDispatcher.ResolveDamageReceiver(target, ActorPullFactions) != target) break;
                        if (seen.Add(target.GetInstanceId()))
                            targets.Add(target);
                        break;
                    }
                }
            }

            return targets;
        }

        private void Cleanup()
        {
            if (_areaSignalsConnected && _damageArea != null && IsInstanceValid(_damageArea))
            {
                _damageArea.BodyEntered -= OnBodyEntered;
                _damageArea.BodyExited -= OnBodyExited;
            }
            _areaSignalsConnected = false;
            _damageTimers.Clear();
            _damageBodyReceivers.Clear();
        }
    }
}
