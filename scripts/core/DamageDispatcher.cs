using Godot;
using Kuros.Core.Events;

namespace Kuros.Core
{
    [System.Flags]
    public enum TargetableFactions
    {
        None = 0,
        Player = 1 << 0,
        Enemy = 1 << 1,
        WorldItem = 1 << 2,
        All = Player | Enemy | WorldItem
    }

    /// <summary>一次接触携带的位移及减速。距离使用世界像素，接收者自行应用倍率。</summary>
    public readonly record struct PassThroughImpact(Vector2 Direction, float Distance, float Duration,
        float SlowFraction = 0f, float SlowSeconds = 0f);

    /// <summary>只响应掠过的攻击，不吸收攻击或广播伤害。</summary>
    public interface IPassThroughHitReceiver
    {
        // project.godot 层 23，只用于无实体目标的命中表现。
        const uint FeedbackLayer = 1u << 22;
        Area2D? FeedbackArea { get; }
        // 仅用于复核原攻击掩码。独立反馈区可声明它响应的身体层，无需加入这些实体物理层。
        uint FeedbackBodyLayers => this is CollisionObject2D body ? body.CollisionLayer : 0u;
        void OnAttackPassed(int damage, GameActor? attacker, TargetableFactions targets, float stunSeconds = 0f,
            PassThroughImpact impact = default);
        void ApplySlow(float fraction, float seconds, GameActor? attacker);
    }

    /// <summary>临时拦截面只消费接受的来袭，拒绝时攻击穿过。</summary>
    public interface IAttackInterceptor
    {
        bool Intercept(GameActor? attacker, Vector2? direction, Vector2? origin);
    }

    public static class DamageDispatcher
    {
        // 穿透目标不广播实际伤害。直接命中仍沿用攻击者当前的命中减速配置。
        private static PassThroughImpact WithAttackEffects(GameActor? attacker, DamageSource source, PassThroughImpact impact)
        {
            if (source is not (DamageSource.DirectAttack or DamageSource.MeleeContact) ||
                !GodotObject.IsInstanceValid(attacker) || !GodotObject.IsInstanceValid(attacker!.EffectController) ||
                attacker.EffectController!.GetEffect<Kuros.Effects.SlowOnHitEffect>() is not { } slow) return impact;
            return impact with { SlowFraction = slow.SlowPercent / 100f, SlowSeconds = slow.SlowDuration };
        }

        // 已声明受击区的穿透目标只认该实例，其他目标沿用既有的区域筛选。
        internal static bool IsHitCollider(Node collider, Node receiver, bool allowTriggerArea = true)
        {
            if (collider is not Area2D area) return true;
            if (receiver is IPassThroughHitReceiver { FeedbackArea: { } hit }) return area == hit;
            return area.Name == "HitArea" || (allowTriggerArea && area.Name == "TriggerArea");
        }

        // 物理查询只追加穿透受击区，不改变原有实体层和伤害权限。
        internal static uint IncludeFeedback(uint mask, TargetableFactions targets) =>
            mask != 0 && targets.HasFlag(TargetableFactions.Player) ? mask | IPassThroughHitReceiver.FeedbackLayer : mask;

        // 只按位置结算的技能（爆炸、突进）先做局部物理查询，再沿用技能自身的精确判定。
        internal static void NotifyPassThroughHits(GameActor? attacker, float damage, TargetableFactions targets,
            Shape2D shape, Transform2D transform, System.Func<Area2D, bool> overlaps,
            System.Func<Area2D, PassThroughImpact>? impactFor = null, float stunSeconds = 0f,
            DamageSource source = DamageSource.MeleeContact)
        {
            int amount = Mathf.RoundToInt(damage);
            if (amount <= 0 || !targets.HasFlag(TargetableFactions.Player)
                || !GodotObject.IsInstanceValid(attacker) || !attacker!.IsInsideTree()) return;
            using var query = new PhysicsShapeQueryParameters2D
            {
                Shape = shape, Transform = transform, CollisionMask = IPassThroughHitReceiver.FeedbackLayer,
                CollideWithAreas = true, CollideWithBodies = false
            };
            var notified = new System.Collections.Generic.HashSet<ulong>();
            foreach (var result in attacker.GetWorld2D().DirectSpaceState.IntersectShape(query))
            {
                if (result["collider"].As<Node>() is not Area2D area
                    || ResolveDamageReceiver(area, targets) is not IPassThroughHitReceiver receiver
                    || receiver.FeedbackArea != area || !notified.Add(area.GetInstanceId()) || !overlaps(area)) continue;
                receiver.OnAttackPassed(amount, attacker, targets, stunSeconds,
                    WithAttackEffects(attacker, source, impactFor?.Invoke(area) ?? default));
            }
        }

        public static bool DealDamage(Node target, float damage,
            Vector2? origin = null, GameActor? attacker = null,
            DamageSource source = DamageSource.DirectAttack,
            TargetableFactions allowedFactions = TargetableFactions.All,
            bool allowSelfDamage = false,
            Area2D? attackerArea = null,
            Vector2? attackDirection = null,
            bool bypassDirectionCheck = false,
            float passThroughStunSeconds = 0f, PassThroughImpact impact = default, bool requireAcceptedDamage = false)
        {
            Node? current = target;
            while (current != null)
            {
                if (current is GameActor { AcceptsAttackContact: false }) return false;
                var faction = GetFaction(current);
                if (faction != TargetableFactions.None && !allowedFactions.HasFlag(faction) && !AcceptsAnyAttack(current))
                {
                    current = current.GetParentOrNull<Node>();
                    continue;
                }

                // 目标侧方向过滤：非接收方向的攻击拒绝（返回 false → 攻击方视为未命中 → 子弹/光束穿透）。
                // bypassDirectionCheck：全方位区域效果（爆炸）无视方向性屏障的方向限制
                if (!bypassDirectionCheck && RejectsDirection(current, attackDirection, origin))
                {
                    return false;
                }

                if (current is IAttackInterceptor barrier)
                    return damage > 0 && !bypassDirectionCheck && (source is DamageSource.DirectAttack or DamageSource.MeleeContact)
                        && allowedFactions.HasFlag(TargetableFactions.Player) && barrier.Intercept(attacker, attackDirection, origin);

                if (current is IPassThroughHitReceiver receiver)
                {
                    if (receiver.FeedbackArea == null || IsHitCollider(target, current))
                        receiver.OnAttackPassed(Mathf.RoundToInt(damage), attacker, allowedFactions, passThroughStunSeconds,
                            WithAttackEffects(attacker, source, impact));
                    return false;
                }

                if (current is GameActor actor)
                {
                    if (attacker == null) { current = current.GetParentOrNull<Node>(); continue; }
                    if (!allowSelfDamage && BelongsToActor(current, attacker)) { current = current.GetParentOrNull<Node>(); continue; }
                    if (attackerArea != null && !actor.IsHitByArea(attackerArea)) return false;
                    bool accepted = DealToGameActor(actor, damage, origin, attacker, source);
                    return !requireAcceptedDamage || accepted;
                }

                if (current.HasMethod("TakeDamage"))
                {
                    DealViaCall(current, damage, attacker);
                    return true;
                }

                current = current.GetParentOrNull<Node>();
            }

            return false;
        }

        /// <summary>单节点方向过滤：该节点是方向性接收者（FireWallA 等屏障）且拒收此方向时返回 true。
        /// 优先用攻击方向向量（命中点可能已深入目标内部，位置差丢失来源侧信息）；无则回退 origin 位置差。</summary>
        private static bool RejectsDirection(Node node, Vector2? attackDirection, Vector2? origin)
        {
            if (node is not IDirectionalDamageReceiver dirReceiver) return false;

            bool accepted = attackDirection.HasValue
                ? dirReceiver.AcceptsAttackFromDirection(attackDirection.Value)
                : origin.HasValue && dirReceiver.AcceptsAttackFrom(origin.Value);
            return !accepted;
        }

        /// <summary>方向性接收预判（只读，DealDamage 方向过滤的同款判据）：沿目标父链按
        /// 阵营过滤 → 方向过滤顺序判定该方向的攻击是否会被接收——false = 攻击方视为未命中 → 穿透
        /// （不结算伤害、不构成遮挡）。供攻击效果在结算前预判命中/遮挡（如激光束"首个目标截断"），
        /// 避免"打不动却挡住"。</summary>
        public static bool AcceptsAttackDirection(Node target, Vector2 attackDirection,
            TargetableFactions allowedFactions = TargetableFactions.All, Vector2? origin = null)
        {
            Node? current = target;
            while (current != null)
            {
                if (current is GameActor { AcceptsAttackContact: false }) return false;
                var faction = GetFaction(current);
                if (faction != TargetableFactions.None && !allowedFactions.HasFlag(faction) && !AcceptsAnyAttack(current))
                {
                    current = current.GetParentOrNull<Node>();
                    continue;
                }

                if (RejectsDirection(current, attackDirection, origin)) return false;

                // 已到结算点（该节点接管伤害）：其后不再有方向过滤（与 DealDamage 同序）
                if (current is IPassThroughHitReceiver) return IsHitCollider(target, current);
                if (current is GameActor || current.HasMethod("TakeDamage")) return true;

                current = current.GetParentOrNull<Node>();
            }
            return true;
        }

        private static bool DealToGameActor(GameActor actor, float damage,
            Vector2? origin, GameActor? attacker, DamageSource source)
        {
            int intDamage = Mathf.RoundToInt(damage);
            return intDamage > 0 && actor.TakeDamage(intDamage, origin, attacker, source);
        }

        private static void DealViaCall(Node target, float damage, GameActor? attacker)
        {
            if (damage <= 0f) return;
            int intDamage = Mathf.RoundToInt(damage);
            target.Call("TakeDamage", damage);
            GameActor.BroadcastDamage(null, attacker, intDamage);
        }

        public static void DealDamageFromArea(Area2D area, float damage, GameActor? attacker,
            TargetableFactions allowedFactions = TargetableFactions.All,
            bool allowSelfDamage = false, float passThroughStunSeconds = 0f,
            System.Func<Area2D, PassThroughImpact?>? passThroughImpact = null)
        {
            var damaged = new System.Collections.Generic.HashSet<ulong>();

            // 玩家：直接用 area.OverlapsArea(HitArea) 精确判断
            if (allowedFactions.HasFlag(TargetableFactions.Player))
            {
                var playerNode = area.GetTree()?.GetFirstNodeInGroup("player");
                if (playerNode is GameActor player
                    && player.IsHitByArea(area)
                    && (allowSelfDamage || !BelongsToActor(player, attacker))
                    && damaged.Add(player.GetInstanceId()))
                {
                    DealToGameActor(player, damage, area.GlobalPosition, attacker, DamageSource.MeleeContact);
                }
            }

            // 其他阵营：IntersectShape 扫描
            // 形状查找兜底：默认名 "CollisionShape2D" 找不到时遍历子节点（场景里形状可能命名为
            // CollisionShape2D2 等——如 guard1 的 OnePunchAttackArea——否则扫描直接 return 打不到 WorldItem/Enemy）
            var shapeNode = area.GetNodeOrNull<CollisionShape2D>("CollisionShape2D");
            if (shapeNode?.Shape == null)
                shapeNode = FindFirstCollisionShape(area);
            if (shapeNode?.Shape == null) return;

            var spaceState = area.GetWorld2D()?.DirectSpaceState;
            if (spaceState == null) return;

            uint mask = area.CollisionMask == 0 ? uint.MaxValue : area.CollisionMask;
            using var query = new PhysicsShapeQueryParameters2D
            {
                Shape = shapeNode.Shape,
                Transform = shapeNode.GlobalTransform,
                CollisionMask = IncludeFeedback(mask, allowedFactions),
                CollideWithAreas = true,
                CollideWithBodies = true
            };
            var results = spaceState.IntersectShape(query, 32);

            foreach (var result in results)
            {
                var collider = result["collider"].As<Node>();
                if (collider == null) continue;

                if (!allowSelfDamage && BelongsToActor(collider, attacker)) continue;

                var root = ResolveDamageReceiver(collider, allowedFactions, mask);
                if (root == null || !damaged.Add(root.GetInstanceId())) continue;

                PassThroughImpact impact = default;
                if (root is IPassThroughHitReceiver && collider is Area2D contact && passThroughImpact != null)
                {
                    // 冲刺已在途中处理过同一目标时，落点不再重复结算。
                    if (passThroughImpact(contact) is not { } accepted) continue;
                    impact = accepted;
                }
                DealDamage(collider, damage, area.GlobalPosition, attacker,
                    DamageSource.DirectAttack, allowedFactions, allowSelfDamage, area,
                    passThroughStunSeconds: passThroughStunSeconds, impact: impact);
            }
        }

        public static Node? ResolveDamageReceiver(Node target, TargetableFactions allowedFactions, uint collisionMask = uint.MaxValue)
        {
            Node? current = target;
            while (current != null)
            {
                if (current is GameActor { AcceptsAttackContact: false }) return null;
                var faction = GetFaction(current);
                if (faction != TargetableFactions.None && !allowedFactions.HasFlag(faction) && !AcceptsAnyAttack(current))
                {
                    current = current.GetParentOrNull<Node>();
                    continue;
                }

                if (current is IPassThroughHitReceiver { FeedbackArea: { } hit } receiver && target is Area2D area)
                {
                    if (area != hit || !current.IsAncestorOf(hit) || hit.IsQueuedForDeletion()) return null;
                    uint layers = hit.CollisionLayer | receiver.FeedbackBodyLayers;
                    return (layers & collisionMask) != 0 ? current : null;
                }
                if (current is IAttackInterceptor or GameActor or IPassThroughHitReceiver) return current;
                if (current.HasMethod("TakeDamage")) return current;

                current = current.GetParentOrNull<Node>();
            }
            return null;
        }

        public static bool BelongsToActor(Node node, GameActor? actor)
        {
            if (actor == null) return false;

            Node? current = node;
            while (current != null)
            {
                if (current == actor) return true;
                current = current.GetParentOrNull<Node>();
            }
            return false;
        }

        /// <summary>目标侧声明（damage_receivable 组）：无视攻击方分类过滤，接收任何攻击方的伤害（可破坏屏障等）。</summary>
        private static bool AcceptsAnyAttack(Node node) => node.IsInGroup("damage_receivable");

        /// <summary>遍历节点子节点找第一个 CollisionShape2D（默认名查找失败的兜底）。</summary>
        private static CollisionShape2D? FindFirstCollisionShape(Node node)
        {
            foreach (Node child in node.GetChildren())
            {
                if (child is CollisionShape2D shape) return shape;
            }
            return null;
        }

        internal static TargetableFactions GetFaction(Node node)
        {
            if (node.IsInGroup("player")) return TargetableFactions.Player;
            if (node.IsInGroup("enemies")) return TargetableFactions.Enemy;
            if (node.IsInGroup("world_items")) return TargetableFactions.WorldItem;
            return TargetableFactions.None;
        }
    }
}
