using System.Collections.Generic;
using Godot;
using Kuros.Core;
using Kuros.Core.Events;

namespace Kuros.Fx;

/// <summary>光束的瞄准、遮挡和命中均按发射房间和实际受击区筛选。</summary>
internal static class BeamContact
{
    internal static bool InRoom(AttackContext? context, GameActor? attacker, Node receiver)
        => receiver is Node2D target && (context != null
            ? !context.IsCancelled && context.InSourceRoom(target)
            : attacker is not SampleEnemy { CombatProfile: not null } && AttackContext.SameRoom(attacker, target));

    // 普通角色接触一次即消耗本段。部署攻击保留穿过免伤目标的能力，成功招架则消耗本段。
    internal static bool Consumed(AttackContext? context, Node target, ulong before, bool accepted)
        => accepted || target is IAttackBlockReporter blocker && blocker.BlockSequence != before
            || target is GameActor && context?.IsRestricted != true;

    internal static bool CanHit(AttackContext? context, GameActor? attacker, Node collider, Node receiver)
    {
        if (!GodotObject.IsInstanceValid(collider) || collider.IsQueuedForDeletion()
            || !InRoom(context, attacker, receiver)) return false;
        if (receiver is GameActor actor)
            return AttackContext.Live(actor) && actor.CanBeAffected(null) && context?.Allows(actor) != false
                && collider == ((Node?)actor.CombatHitArea ?? actor);
        return context is not { IsRestricted: true } && DamageDispatcher.IsHitCollider(collider, receiver);
    }
}

/// <summary>沿地面的光束查询带负责瞄准、遮挡与结算，所有伤害通过统一入口。</summary>
public partial class LaserBeamBDamage : Area2D
{
    [Export(PropertyHint.Layers2DPhysics)] public uint TargetCollisionMask { get; set; }
    [Export(PropertyHint.Flags, "Player,Enemy,WorldItem")]
    public TargetableFactions TargetableFactions { get; set; }
    [Export] public bool AllowSelfDamage { get; set; }
    [Export(PropertyHint.Range, "0,500,1")] public int Damage { get; set; }
    [Export(PropertyHint.Range, "1,500,1")] public float HitWidth { get; set; } = 80f;
    [Export(PropertyHint.Range, "0,2000,1")] public float KnockbackDistance { get; set; }
    [Export(PropertyHint.Range, "0.01,2,0.01")] public float KnockbackDuration { get; set; } = 0.08f;

    private const float StopEdgeTolerance = 2f;
    private readonly RectangleShape2D _band = new();
    private readonly PhysicsShapeQueryParameters2D _query = new() { CollideWithAreas = true, CollideWithBodies = true };
    private readonly List<(Node Collider, Node Target, float Distance)> _contacts = new();
    private readonly HashSet<ulong> _damaged = new();
    private CollisionShape2D _hitShape = null!;
    private bool _shapeEnabled;
    private AttackContext? _context;

    internal void ConfigureAttack(AttackContext context)
    {
        _context = context;
        if (!context.IsRestricted) return;
        var factions = TargetableFactions;
        bool self = AllowSelfDamage;
        context.ApplyPermissions(ref factions, ref self, directed: true);
        TargetableFactions = factions;
        AllowSelfDamage = self;
        if (TargetCollisionMask != 0 && context.ResolveTarget() is GameActor target)
            TargetCollisionMask |= target.CollisionLayer | (target.CombatHitArea?.CollisionLayer ?? 0u);
    }

    public override void _Ready()
    {
        _hitShape = GetNode<CollisionShape2D>("CollisionShape2D");
    }

    internal void UpdateGeometry(Vector2 origin, float angle, float length, bool canHit)
    {
        GlobalPosition = origin;
        GlobalRotation = angle;
        // 矩形显示扫描带的长度，圆形等判定形状采用场景中配置的尺寸。
        if (_hitShape.Shape is RectangleShape2D band)
            band.Size = new Vector2(Mathf.Max(length, 1f), HitWidth);
        _hitShape.Position = new Vector2(length * 0.5f, 0f);
        bool enabled = canHit && length > 0f;
        if (_shapeEnabled == enabled) return;
        _shapeEnabled = enabled;
        _hitShape.SetDeferred(CollisionShape2D.PropertyName.Disabled, !enabled);
    }

    internal float ResolveAngle(Vector2 origin, bool facingRight, float length, float maxTilt, GameActor? attacker)
    {
        Vector2 forward = facingRight ? Vector2.Right : Vector2.Left;
        float angle = forward.Angle();
        if (maxTilt <= 0f || length <= 0f || TargetCollisionMask == 0) return angle;
        if (_context is { IsRestricted: true } deployment)
        {
            if (deployment.ResolveTarget() is not GameActor selected) return angle;
            var offset = AttackContext.AimCenter(selected) - origin;
            float ahead = offset.Dot(forward);
            return ahead <= 0f || ahead > length ? angle : angle + Mathf.Clamp(forward.AngleTo(offset), -maxTilt, maxTilt);
        }

        float halfHeight = length * Mathf.Tan(maxTilt) + HitWidth * 0.5f;
        float bestDistance = float.MaxValue;
        Vector2? bestOffset = null;
        foreach (var hit in ScanBand(origin, forward, length, halfHeight * 2f))
        {
            var collider = hit["collider"].As<Node>();
            if (collider == null || ResolveTarget(collider, attacker) is not GameActor target) continue;

            Vector2 offset = AttackContext.AimCenter(target) - origin;
            float distance = offset.LengthSquared();
            if (offset.Dot(forward) <= 0f || distance >= bestDistance) continue;
            if (!DamageDispatcher.AcceptsAttackDirection(collider, offset.Normalized(), TargetableFactions, origin))
                continue;

            bestDistance = distance;
            bestOffset = offset;
        }

        return bestOffset is Vector2 aim
            ? angle + Mathf.Clamp(forward.AngleTo(aim), -maxTilt, maxTilt)
            : angle;
    }

    internal bool Sweep(Vector2 origin, Vector2 direction, float length, GameActor? attacker, out float reach)
    {
        _contacts.Clear();
        reach = length;
        if (length <= 0f || TargetCollisionMask == 0 || Damage <= 0 || !GodotObject.IsInstanceValid(attacker))
            return false;

        foreach (var contact in ScanBand(origin, direction, length, HitWidth))
        {
            var collider = contact["collider"].As<Node>();
            if (collider == null || ResolveTarget(collider, attacker) is not { } target) continue;
            if (!DamageDispatcher.AcceptsAttackDirection(collider, direction, TargetableFactions, origin))
                continue;

            float edge = LaserBeamVisualBase.DistanceAlongAxisToNearEdge(collider, origin, direction);
            edge = Mathf.Clamp(edge, 0f, length);
            _contacts.Add((collider, target, edge));
        }

        // 先遇到的目标先结算。普通免伤允许部署弹继续扫描本步剩余距离，招架则在前缘截停。
        _contacts.Sort(static (a, b) => a.Distance.CompareTo(b.Distance));
        bool hit = false;
        foreach (var (collider, target, distance) in _contacts)
        {
            if (distance > reach + StopEdgeTolerance || EnemyAttackLifetime.IsCancelled(this)) break;
            if (!BeamContact.CanHit(_context, attacker, collider, target)) continue;

            ulong id = target.GetInstanceId();
            if (_damaged.Contains(id)) continue;
            ulong before = (target as IAttackBlockReporter)?.BlockSequence ?? 0;
            bool dealt = _context is { IsRestricted: true } deployment
                ? target is GameActor enemy && deployment.TryDamage(enemy, Damage, origin)
                : DamageDispatcher.DealDamage(collider, Damage, origin, attacker, DamageSource.DirectAttack,
                    TargetableFactions, AllowSelfDamage, attackDirection: direction,
                    impact: new(direction, KnockbackDistance, KnockbackDuration), requireAcceptedDamage: true);
            if (target is IPassThroughHitReceiver) { _damaged.Add(id); continue; }
            if (!BeamContact.Consumed(_context, target, before, dealt)) continue;

            _damaged.Add(id);
            hit = true;
            reach = Mathf.Min(reach, distance);
            if (dealt && target is GameActor actor && KnockbackDistance > 0f
                && BeamContact.InRoom(_context, attacker, actor) && _context?.Allows(actor) != false)
                actor.ApplyKnockbackDisplacement(direction, KnockbackDistance, KnockbackDuration);
        }
        return hit;
    }

    private Node? ResolveTarget(Node collider, GameActor? attacker)
    {
        if (!AllowSelfDamage && DamageDispatcher.BelongsToActor(collider, attacker)) return null;

        var target = DamageDispatcher.ResolveDamageReceiver(collider, TargetableFactions, TargetCollisionMask);
        return target != null && BeamContact.CanHit(_context, attacker, collider, target) ? target : null;
    }

    private Godot.Collections.Array<Godot.Collections.Dictionary> ScanBand(
        Vector2 origin, Vector2 direction, float length, float width)
    {
        _band.Size = new Vector2(length, Mathf.Max(width, 1f));
        _query.Shape = _band;
        _query.Transform = new Transform2D(direction.Angle(), origin + direction * (length * 0.5f));
        _query.CollisionMask = DamageDispatcher.IncludeFeedback(TargetCollisionMask, TargetableFactions);
        return GetWorld2D().DirectSpaceState.IntersectShape(_query, 64);
    }
}
