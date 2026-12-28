using Godot;
using Kuros.Builds.Replica;
using Kuros.Core;
using Kuros.Environments;
using Kuros.Scenes;

namespace Kuros.Actors.Enemies;

// 瞬移可以越过角色，但实体投影的落点必须容纳当前形态的脚底。
internal static class GeishaReplicaLanding
{
    internal static bool Clear(SampleEnemy actor, Vector2 point, uint mask)
    {
        if (!RoomScope2D.TryResolveMember(actor, out var room) || room != null && !room.Contains(point)) return false;
        var world = actor.GetWorld2D();
        using var query = new PhysicsShapeQueryParameters2D
        {
            CollisionMask = mask | GameActor.ReplicaBodyMask,
            Exclude = new() { actor.GetRid() }
        };
        var basis = actor.GlobalTransform;
        basis.Origin = point;
        if (!ReplicaPlacement.Clear(world, actor, query, basis)) return false;
        var ground = FallPhysics.Query(world, point + (PlatformCarryPhysics.CharacterGroundPosition(actor) - actor.GlobalPosition));
        return ground.Hazard == null || ground.Supported;
    }

    internal static Vector2 Resolve(SampleEnemy actor, Vector2 desired, uint mask, bool alongPath)
    {
        if (actor.CombatProfile?.SolidReplica != true || Clear(actor, desired, mask)) return desired;
        var origin = actor.GlobalPosition;
        var size = ReplicaPlacement.FootprintSize(actor, actor.GlobalTransform);
        if (size.X <= 0 || size.Y <= 0) return origin;
        var step = size + Vector2.One * (2 * actor.SafeMargin);
        if (alongPath)
        {
            // 突进只沿已通过障碍扫掠的线段后退，避免改变沿途命中走廊。
            float stride = Mathf.Min(step.X, step.Y) * .5f;
            float length = desired.DistanceTo(origin);
            for (float d = stride; d < length; d += stride)
            {
                var shorter = desired.MoveToward(origin, d);
                if (Clear(actor, shorter, mask)) return shorter;
            }
            return origin;
        }
        // 背刺优先错开一排。隐身期间原位也可能被占，无法接近目标时在原位附近现身。
        foreach (var center in new[] { desired, origin })
        {
            if (center == origin && Clear(actor, center, mask)) return center;
            foreach (var direction in new[] { Vector2.Up, Vector2.Down, Vector2.Left, Vector2.Right })
                if (Clear(actor, center + direction * step, mask)) return center + direction * step;
        }
        return origin;
    }
}
