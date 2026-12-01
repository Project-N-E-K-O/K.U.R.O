using System.Collections.Generic;
using Godot;
using Kuros.Core;
using Kuros.Core.Events;

namespace Kuros.Fx;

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

        float halfHeight = length * Mathf.Tan(maxTilt) + HitWidth * 0.5f;
        float bestDistance = float.MaxValue;
        Vector2? bestOffset = null;
        foreach (var hit in ScanBand(origin, forward, length, halfHeight * 2f))
        {
            var collider = hit["collider"].As<Node>();
            if (collider == null || ResolveTarget(collider, attacker) is not GameActor target) continue;

            var hitArea = target.GetNodeOrNull<Area2D>("HitArea")
                ?? target.FindChild("HitArea", recursive: true, owned: false) as Area2D;
            var hitShape = hitArea?.GetNodeOrNull<CollisionShape2D>("CollisionShape2D");
            Vector2 offset = (hitShape?.GlobalPosition ?? hitArea?.GlobalPosition ?? target.GlobalPosition) - origin;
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

    internal float FindStopDistance(Vector2 origin, Vector2 direction, float length, GameActor? attacker)
    {
        _contacts.Clear();
        if (length <= 0f || TargetCollisionMask == 0 || Damage <= 0 || !GodotObject.IsInstanceValid(attacker))
            return length;

        float stopDistance = length;
        foreach (var hit in ScanBand(origin, direction, length, HitWidth))
        {
            var collider = hit["collider"].As<Node>();
            if (collider == null || ResolveTarget(collider, attacker) is not { } target) continue;
            if (!DamageDispatcher.AcceptsAttackDirection(collider, direction, TargetableFactions, origin))
                continue;

            float edge = LaserBeamVisualBase.DistanceAlongAxisToNearEdge(collider, origin, direction);
            edge = Mathf.Clamp(edge, 0f, length);
            stopDistance = Mathf.Min(stopDistance, edge);
            _contacts.Add((collider, target, edge));
        }

        return stopDistance;
    }

    internal bool ApplyHit(Vector2 origin, Vector2 direction, float stopDistance, GameActor? attacker)
    {
        bool hit = false;
        foreach (var (collider, target, distance) in _contacts)
        {
            if (distance > stopDistance + StopEdgeTolerance ||
                !GodotObject.IsInstanceValid(collider) || !GodotObject.IsInstanceValid(target) ||
                target.IsQueuedForDeletion()) continue;

            ulong id = target.GetInstanceId();
            if (_damaged.Contains(id)) continue;
            if (!DamageDispatcher.DealDamage(collider, Damage, origin, attacker, DamageSource.DirectAttack,
                    TargetableFactions, AllowSelfDamage, attackDirection: direction)) continue;

            _damaged.Add(id);
            hit = true;
            if (target is GameActor actor && KnockbackDistance > 0f)
                actor.ApplyKnockbackDisplacement(direction, KnockbackDistance, KnockbackDuration);
        }
        return hit;
    }

    private Node? ResolveTarget(Node collider, GameActor? attacker)
    {
        if (collider is Area2D && collider.Name != "HitArea" && collider.Name != "TriggerArea") return null;
        if (!AllowSelfDamage && DamageDispatcher.BelongsToActor(collider, attacker)) return null;

        var target = DamageDispatcher.ResolveDamageReceiver(collider, TargetableFactions);
        if (target == null || target.IsQueuedForDeletion()) return null;
        return target is GameActor actor && !actor.CanBeAffected(null) ? null : target;
    }

    private Godot.Collections.Array<Godot.Collections.Dictionary> ScanBand(
        Vector2 origin, Vector2 direction, float length, float width)
    {
        _band.Size = new Vector2(length, Mathf.Max(width, 1f));
        _query.Shape = _band;
        _query.Transform = new Transform2D(direction.Angle(), origin + direction * (length * 0.5f));
        _query.CollisionMask = TargetCollisionMask;
        return GetWorld2D().DirectSpaceState.IntersectShape(_query, 64);
    }
}
