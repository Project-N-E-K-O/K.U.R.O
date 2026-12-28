using System.Collections.Generic;
using Godot;
using Kuros.Core;
using Kuros.Core.Events;

namespace Kuros.Fx
{
    /// <summary>
    /// 爆炸范围伤害脚本。
    /// 生成后立即对半径内的玩家/敌人造成伤害+径向击退，完成后销毁自身。
    /// 挂载在 BoomDmgEffect.tscn 根节点上。
    /// </summary>
    public partial class BoomDmgEffect : Node2D, IAttackContextReceiver
    {
        /// <summary>伤害来源，由实例化方在 AddChild 前设置。</summary>
        public GameActor? Attacker { get; set; }
        public AttackContext? AttackContext { get; set; }
        internal WorldAttackRoom? OriginRoom { get; set; }
        private bool _exited;

        [ExportCategory("Damage")]
        [Export(PropertyHint.Range, "0,9999,1")] public int Damage { get; set; } = 5;
        /// <summary>爆炸范围的**横向**半径（px）。纵向半径 = 本值 × <see cref="VerticalSquash"/>。</summary>
        [Export(PropertyHint.Range, "0,2000,1")] public float Radius { get; set; } = 400f;
        /// <summary>纵向压缩：1 = 正圆（默认，老场景行为不变）；俯视关卡里地面上的爆炸应是"X 长 Y 短"的椭圆，
        /// 0.65 ≈ 45° 俯视的地面透视（与液团 aspect 1.55 同源）。判定范围与视觉因此对得上。</summary>
        [Export(PropertyHint.Range, "0.1,1,0.01")] public float VerticalSquash { get; set; } = 1f;

        [ExportCategory("Knockback")]
        /// <summary>击退位移距离（像素）——目标 Hit 状态在 KnockbackDuration 内匀减速滑完。</summary>
        [Export(PropertyHint.Range, "0,2000,1")] public float KnockbackDistance { get; set; } = 300f;
        /// <summary>击退位移时长（秒）。</summary>
        [Export(PropertyHint.Range, "0.01,2,0.01")] public float KnockbackDuration { get; set; } = 0.18f;

        [ExportCategory("Debug")]
        [Export] public bool ShowDebugRadius { get; set; } = false;
        [Export] public Color DebugRadiusColor { get; set; } = new Color(1f, 0f, 0f, 0.5f);

        [ExportCategory("Targets")]
        [Export(PropertyHint.Flags, "Player,Enemy,WorldItem")]
        public TargetableFactions TargetableFactions = TargetableFactions.Player | TargetableFactions.WorldItem;
        [Export] public bool AllowSelfDamage { get; set; } = false;
        /// <summary>局部查询角色身体和受击区，最终仍按角色位置判断椭圆。</summary>
        [Export(PropertyHint.Layers2DPhysics)] public uint TargetCollisionMask { get; set; } = 1u | 2u | 4u;
        [Export(PropertyHint.Layers2DPhysics)] public uint WorldItemCollisionMask { get; set; } = 1u;
        /// <summary>显式要求来源。所有爆炸均限原房间，未勾选时允许无源爆炸按自身位置锁房。</summary>
        [Export] public bool SameRoomOnly { get; set; } = false;

        public override void _Ready()
        {
            ApplyAttackLimits();
            if (AttackContext == null && Attacker != null && Attacker is not RoomBlastSource)
                OriginRoom ??= new WorldAttackRoom(this, Attacker);
            if (ShowDebugRadius)
                QueueRedraw();
            Callable.From(Execute).CallDeferred();
        }

        public override void _ExitTree() => _exited = true;

        public override void _Draw()
        {
            if (!ShowDebugRadius) return;

            // 绘制用非等比缩放是安全的（纯几何，不进物理世界）——一个圆被压成椭圆
            DrawSetTransform(Vector2.Zero, 0f, new Vector2(1f, VerticalSquash));
            DrawCircle(Vector2.Zero, Radius, DebugRadiusColor);
            DrawSetTransform(Vector2.Zero, 0f, Vector2.One);
        }

        private void ApplyAttackLimits()
        {
            if (AttackContext is { } context)
            {
                Attacker = context.Attacker;
                // 只收窄当前实例应用落地覆盖后的权限。原版仍使用爆炸场景自身的配置。
                bool allowSelfDamage = AllowSelfDamage;
                context.ApplyPermissions(ref TargetableFactions, ref allowSelfDamage);
                AllowSelfDamage = allowSelfDamage;
            }
        }

        private async void Execute()
        {
            if (_exited || !IsInstanceValid(this) || !IsInsideTree() || IsQueuedForDeletion()) return;
            // 即使其他脚本在入树后调整了导出属性，延迟执行也不能超出本次攻击的权限。
            ApplyAttackLimits();
            // 旧生成器可能在 AddChild 后才写位置和来源。
            if (AttackContext == null && Attacker is not RoomBlastSource && (Attacker != null || !SameRoomOnly))
                OriginRoom ??= new WorldAttackRoom(this, Attacker);
            if (CanResolve() && (Attacker is not RoomBlastSource room || room.Active))
                ApplyExplosion();
            if (ShowDebugRadius && CanResolve())
            {
                var timer = GetTree().CreateTimer(1.0);
                await ToSignal(timer, SceneTreeTimer.SignalName.Timeout);
            }
            if (!_exited && IsInstanceValid(this) && IsInsideTree() && !IsQueuedForDeletion()) QueueFree();
        }

        // 同帧内前一个目标的受击事件也可能触发清场。每次派发前重新检查。
        private bool CanResolve()
        {
            if (_exited || !IsInstanceValid(this) || !IsInsideTree()
                || EnemyAttackLifetime.IsCancelled(this) || AttackContext?.IsCancelled == true) return false;
            // 卸载父容器时，子节点自身未必已经标记删除。
            for (Node? node = this; node != null; node = node.GetParent())
                if (node.IsQueuedForDeletion()) return false;
            return SameRoomWithAttacker(this);
        }

        private bool Allows(Node receiver, Node2D? contact = null)
        {
            if (!CanResolve() || !IsInstanceValid(receiver) || !receiver.IsInsideTree() || receiver.IsQueuedForDeletion())
                return false;
            if (!AllowSelfDamage && DamageDispatcher.BelongsToActor(receiver, Attacker)) return false;
            if (receiver is Kuros.Environments.DestructibleStageController staged
                && !staged.AcceptsDamageFrom(AttackContext?.Attacker ?? Attacker)) return false;
            if (contact != null && !SameRoomWithAttacker(contact)) return false;
            if (AttackContext is { IsRestricted: true } context)
                return IsInstanceValid(Attacker) && context.Allows(receiver);

            return receiver is Node2D target && SameRoomWithAttacker(target);
        }

        private void ApplyExplosion()
        {
            Vector2 origin = GlobalPosition;
            var damaged = new HashSet<ulong>();

            if (TargetableFactions.HasFlag(TargetableFactions.Player))
            {
                using var bounds = new CircleShape2D { Radius = Mathf.Max(.001f, Radius) };
                DamageDispatcher.NotifyPassThroughHits(Attacker, Damage, TargetableFactions, bounds,
                    new Transform2D(0f, origin), hit => IsWithinRadius(hit.GlobalPosition, origin)
                        && DamageDispatcher.ResolveDamageReceiver(hit, TargetableFactions) is { } receiver && Allows(receiver, hit),
                    hit => new(BlastDirection(hit.GlobalPosition, origin), KnockbackDistance, KnockbackDuration),
                    source: DamageSource.AreaEffect);
            }

            if (!CanResolve()) return;
            DealDamageToLocalActors(origin, damaged);

            if (TargetableFactions.HasFlag(TargetableFactions.WorldItem) && CanResolve())
                DealDamageToWorldItemsInRadius(origin, damaged);
        }

        private void DealDamageToLocalActors(Vector2 origin, HashSet<ulong> damaged)
        {
            var actors = TargetableFactions & (TargetableFactions.Player | TargetableFactions.Enemy);
            if (actors == TargetableFactions.None || TargetCollisionMask == 0) return;

            using var bounds = new CircleShape2D { Radius = Mathf.Max(.001f, Radius) };
            using var query = new PhysicsShapeQueryParameters2D
            {
                Shape = bounds,
                Transform = new Transform2D(0f, origin),
                CollisionMask = TargetCollisionMask,
                CollideWithAreas = true,
                CollideWithBodies = true
            };
            foreach (var hit in QueryAll(query))
            {
                if (hit["collider"].As<Node>() is not Node collider || !IsInstanceValid(collider)
                    || !collider.IsInsideTree() || collider.IsQueuedForDeletion()) continue;
                if (DamageDispatcher.ResolveDamageReceiver(collider, actors, TargetCollisionMask) is not GameActor actor
                    || (collider != actor && collider != actor.CombatHitArea)) continue;
                var faction = DamageDispatcher.GetFaction(actor);
                if ((faction & actors) == 0 || (faction == TargetableFactions.Player
                    && Attacker is RoomBlastSource room && actor != room.Player)) continue;
                TryHitActor(actor, origin, damaged);
            }
        }

        private Godot.Collections.Array<Godot.Collections.Dictionary> QueryAll(PhysicsShapeQueryParameters2D query)
        {
            var space = GetWorld2D().DirectSpaceState;
            int limit = 128;
            var hits = space.IntersectShape(query, limit);
            while (hits.Count == limit) hits = space.IntersectShape(query, limit *= 2);
            return hits;
        }

        /// <summary>
        /// WorldItem 伤害：物理查询（半径 Radius 的形状）——碰撞体任意部位进入爆炸范围即命中，
        /// 与视觉接触一致（"中心点距离"判定对大碰撞体（中心到边缘可达数百像素）会在
        /// 爆炸碰到边缘时漏判）。解析接收者（FireWallA/家具）后无视方向限制结算。
        /// <see cref="VerticalSquash"/> &lt; 1 时用凸多边形近似椭圆（Godot 2D 没有椭圆碰撞形状）。
        /// </summary>
        private void DealDamageToWorldItemsInRadius(Vector2 origin, HashSet<ulong> damaged)
        {
            var space = GetWorld2D()?.DirectSpaceState;
            if (space == null || WorldItemCollisionMask == 0) return;

            using Shape2D areaShape = VerticalSquash >= 0.999f
                ? new CircleShape2D { Radius = Radius }
                : BuildEllipseShape(Radius, Radius * VerticalSquash);

            using var query = new PhysicsShapeQueryParameters2D
            {
                Shape = areaShape,
                Transform = new Transform2D(0f, origin),
                CollisionMask = WorldItemCollisionMask,
                CollideWithAreas = true,
                CollideWithBodies = true
            };

            foreach (var result in QueryAll(query))
            {
                if (!result.TryGetValue("collider", out var collider)) continue;
                if (collider.As<GodotObject>() is not Node2D node || !IsInstanceValid(node)
                    || node.IsQueuedForDeletion() || !node.IsInsideTree()) continue;

                var receiver = DamageDispatcher.ResolveDamageReceiver(node, TargetableFactions.WorldItem);
                if (receiver == null || !Allows(receiver, node)) continue;
                // DestructibleStageController 同时是 GameActor 和 WorldItem，必须走统一伤害入口。
                // 普通 Actor 仍由上面的对应分支处理；非 Actor 可破坏物保持原有解析方式。
                if ((receiver is GameActor || AttackContext is { IsRestricted: true })
                    && DamageDispatcher.GetFaction(receiver) != TargetableFactions.WorldItem) continue;
                if (!damaged.Add(receiver.GetInstanceId())) continue;

                // 爆炸是全方位区域效果：无视方向性屏障的方向限制（bypassDirectionCheck）
                DamageDispatcher.DealDamage(receiver, Damage, origin, IsInstanceValid(Attacker) ? Attacker : null, DamageSource.AreaEffect,
                    TargetableFactions.WorldItem, AllowSelfDamage, null, null, bypassDirectionCheck: true);
            }
        }

        private bool SameRoomWithAttacker(Node2D target)
        {
            if (Attacker is RoomBlastSource room)
                return IsInstanceValid(room) && room.Contains(target) && AttackContext.InRoom(target, GetWorld2D(), room.Scope);
            if (AttackContext is { } context) return context.InSourceRoom(target);
            return OriginRoom?.Allows(this, target) == true;
        }

        /// <summary>椭圆范围判定：X 半轴 = <see cref="Radius"/>、Y 半轴 = Radius × <see cref="VerticalSquash"/>。
        /// VerticalSquash = 1 时退化成原来的圆形判定（distance ≤ Radius）。</summary>
        private bool IsWithinRadius(Vector2 position, Vector2 origin)
        {
            float xRadius = Mathf.Max(0.001f, Radius);
            float yRadius = Mathf.Max(0.001f, xRadius * VerticalSquash);
            Vector2 delta = position - origin;
            float nx = delta.X / xRadius;
            float ny = delta.Y / yRadius;
            return nx * nx + ny * ny <= 1f;
        }

        /// <summary>用 N 边凸多边形近似椭圆（Godot 2D 没有椭圆碰撞形状；椭圆恒为凸，凸多边形足够）。</summary>
        private static ConvexPolygonShape2D BuildEllipseShape(float xRadius, float yRadius, int segments = 24)
        {
            var points = new Vector2[segments];
            for (int i = 0; i < segments; i++)
            {
                float t = Mathf.Tau * i / segments;
                points[i] = new Vector2(Mathf.Cos(t) * xRadius, Mathf.Sin(t) * yRadius);
            }
            return new ConvexPolygonShape2D { Points = points };
        }

        private static Vector2 BlastDirection(Vector2 position, Vector2 origin)
            => position == origin ? Vector2.Up : (position - origin).Normalized();

        private void TryHitActor(GameActor actor, Vector2 origin, HashSet<ulong> damaged)
        {
            if (!IsInstanceValid(actor) || !actor.IsInsideTree() || !actor.AcceptsAttackContact || actor.IsDead || actor.IsDeathSequenceActive
                || !IsWithinRadius(actor.GlobalPosition, origin) || !damaged.Add(actor.GetInstanceId()) || !Allows(actor)) return;

            var source = Attacker is RoomBlastSource ? DamageSource.AreaEffect : DamageSource.DirectAttack;
            if (IsInstanceValid(Attacker))
            {
                if (!DamageDispatcher.DealDamage(actor, Damage, origin, Attacker, source, TargetableFactions,
                    AllowSelfDamage, bypassDirectionCheck: true, requireAcceptedDamage: true)) return;
            }
            else
            {
                // 旧无源爆炸仍按原值结算。普通投手已释放时用出手快照，不传失效对象。
                // 有效投手的倍率由 GameActor.TakeDamage 处理，不能在两处重复乘算。
                int damage = GameActor.ScaleOutgoingDamage(Damage, AttackContext?.OutgoingDamageMultiplier ?? 1f);
                if (damage <= 0 || !actor.TakeDamage(damage, origin, null, source)) return;
            }

            if (KnockbackDistance <= 0f || !Allows(actor)) return;

            Vector2 dirNormalized = BlastDirection(actor.GlobalPosition, origin);

            // 位移请求：目标 Hit 状态在 KnockbackDuration 内匀减速滑完 KnockbackDistance。
            // 玩家侧先"只读地"看一眼这一下允不允许被击退（不消费）——要决定冰冻位移跟不跟；
            // 真正的放行与消费在 GameActor.ApplyKnockbackDisplacement 内部（EFFECT_STANDARD 第四条）。
            if (actor is Actors.Heroes.MainCharacter mainCharacter)
            {
                if (Damage <= 0 || !mainCharacter.HasPendingHitKnockback) return;
                mainCharacter.ApplyKnockbackDisplacement(dirNormalized, KnockbackDistance, KnockbackDuration);

                // 若玩家处于 Frozen 状态且允许外力位移，同步通知（平均速度 = distance/duration）
                var frozenState = mainCharacter.StateMachine?
                    .GetNodeOrNull<Actors.Heroes.States.PlayerFrozenState>("Frozen");
                if (frozenState != null
                    && mainCharacter.StateMachine?.CurrentState == frozenState
                    && frozenState.AllowExternalDisplacementWhileFrozen)
                {
                    frozenState.ApplyExternalDisplacement(
                        dirNormalized * (KnockbackDistance / Mathf.Max(KnockbackDuration, 0.01f)),
                        KnockbackDuration);
                }
            }
            else
            {
                actor.ApplyKnockbackDisplacement(dirNormalized, KnockbackDistance, KnockbackDuration);
            }
        }
    }
}
