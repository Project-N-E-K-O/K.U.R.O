using System;
using Godot;
using Kuros.Core;
using Kuros.Environments;
using Kuros.Managers;
using Kuros.Scenes;

namespace Kuros.Builds.Replica;

internal static class ReplicaPlacement
{
    private enum Placement { Exact, Nearby, Opposite, Adjacent }

    internal static bool TryPlace(SamplePlayer player, GameActor replica, RoomScope2D? room,
        Vector2 cursor, float minimum, float maximum, float verticalRatio)
        => Place(player, replica, room, cursor, minimum, maximum, verticalRatio, Placement.Exact);

    internal static bool TryPlaceGiant(SamplePlayer player, PlayerReplica replica, RoomScope2D? room,
        Vector2 cursor, float minimum, float maximum, float verticalRatio)
        => !replica.Attached && Place(player, replica, room, cursor, minimum, maximum, verticalRatio, Placement.Nearby);

    internal static bool TryPlaceSecond(SamplePlayer player, PlayerReplica replica, RoomScope2D? room,
        PlayerReplica first, float minimum, float maximum, float verticalRatio)
        => !replica.Attached && Place(player, replica, room, first.Position, minimum, maximum, verticalRatio, Placement.Opposite, first);

    internal static bool TryPlaceReinforcement(SamplePlayer player, SampleEnemy replica, RoomScope2D? room,
        SampleEnemy first, float minimum, float maximum, float verticalRatio)
        => Place(player, replica, room, first.Position, minimum, maximum, verticalRatio, Placement.Adjacent, first);

    private static bool Place(SamplePlayer player, GameActor replica, RoomScope2D? room,
        Vector2 target, float minimum, float maximum, float verticalRatio, Placement placement, GameActor? first = null)
    {
        // 将椭圆还原成圆，仅改变沿鼠标射线的距离。第二具沿第一具的反向射线部署。
        var origin = player.GlobalPosition;
        var scale = new Vector2(1, Mathf.Clamp(verticalRatio, .1f, 1f));
        var parent = player.GetParent();
        var parentTransform = parent is Node2D node ? node.GlobalTransform : Transform2D.Identity;
        var offset = ((first != null ? parentTransform * first.Position : target) - origin) / scale;
        if (placement == Placement.Opposite) offset = -offset;
        if (!offset.IsFinite() || (placement == Placement.Opposite && offset.IsZeroApprox())) return false;
        var direction = placement != Placement.Opposite && offset.LengthSquared() < .25f
            ? (player.FacingRight ? Vector2.Right : Vector2.Left) : offset.Normalized();
        float distance = Mathf.Clamp(offset.Length(), minimum, maximum);
        var desired = origin + direction * distance * scale;
        var basis = parentTransform * replica.Transform;
        var world = player.GetWorld2D();
        var footOffset = PlatformCarryPhysics.CharacterGroundPosition(player) - origin;
        // 巨像和第二具还需避开同层的脚底。普通玩家分身保留同点叠加残影的能力。
        using var query = new PhysicsShapeQueryParameters2D
        {
            CollisionMask = replica.CollisionMask | player.CollisionLayer
                | (placement == Placement.Exact ? 0u : replica.CollisionLayer)
        };
        bool TryAt(Vector2 point, PhysicsRayQueryParameters2D? line = null)
        {
            if (room != null && !room.Contains(point)) return false;
            var transform = basis;
            transform.Origin = point;
            if (!Clear(world, replica, query, transform, first, parentTransform)) return false;
            if (line != null)
            {
                line.To = point;
                if (world.DirectSpaceState.IntersectRay(line).Count != 0) return false;
            }
            var ground = FallPhysics.Query(world, point + footOffset);
            if (ground.Hazard != null && !ground.Supported) return false;
            replica.Position = parentTransform.AffineInverse() * point;
            return true;
        }

        if (placement == Placement.Adjacent)
        {
            // 主体还没入树，按同型号的脚底跨度在邻排找位置，再回退到部署环搜索。
            var step = Vector2.Down * FootprintSpan(replica, basis);
            if (offset.Y > 0) step = -step;
            bool InRing(Vector2 point)
            {
                float r = ((point - origin) / scale).Length();
                return r >= minimum && r <= maximum && TryAt(point);
            }
            if (InRing(desired + step) || InRing(desired - step)) return true;
        }
        else if (TryAt(desired)) return true;
        if (placement == Placement.Exact) return false;

        const int sectors = 16;
        if (placement == Placement.Nearby)
        {
            // 仅在一具巨像的脚底跨度内寻找空地。优先沿准星方向回退，避免平白错开一排。
            float radius = FootprintSpan(replica, basis);
            if (radius <= 0) return false;
            var retreat = (origin - desired).Normalized();
            using var line = PhysicsRayQueryParameters2D.Create(origin, desired, 1u | BattleExitGate.PlayerBarrierLayer);
            const int rings = 5;
            for (int ring = 1; ring <= rings; ++ring)
            {
                float step = radius * ring / rings;
                for (int i = 0; i < sectors; ++i)
                {
                    var point = desired + retreat.Rotated(Mathf.Tau * i / sectors) * step;
                    float range = ((point - origin) / scale).Length();
                    if (range >= minimum && range <= maximum && TryAt(point, line)) return true;
                }
            }
            return false;
        }

        // 对称点受阻才搜索。椭圆内、中、外三圈共最多 48 点，按世界距离由近到远尝试。
        float middle = Mathf.IsEqualApprox(distance, minimum) || Mathf.IsEqualApprox(distance, maximum)
            ? (minimum + maximum) * .5f : distance;
        Span<Vector2> points = stackalloc Vector2[sectors * 3];
        int count = 0;
        for (int i = 0; i < sectors; i++)
        {
            var ray = direction.Rotated(Mathf.Tau * i / sectors) * scale;
            if (i != 0 || !Mathf.IsEqualApprox(distance, minimum)) points[count++] = origin + ray * minimum;
            if (Mathf.IsEqualApprox(minimum, maximum)) continue;
            if (i != 0 || !Mathf.IsEqualApprox(distance, middle)) points[count++] = origin + ray * middle;
            if (i != 0 || !Mathf.IsEqualApprox(distance, maximum)) points[count++] = origin + ray * maximum;
        }
        var candidates = points[..count];
        candidates.Sort((a, b) => a.DistanceSquaredTo(desired).CompareTo(b.DistanceSquaredTo(desired)));
        foreach (var point in candidates)
            if (TryAt(point)) return true;
        return false;
    }

    private static float FootprintSpan(GameActor replica, Transform2D basis)
    {
        var size = FootprintSize(replica, basis);
        return Mathf.Max(size.X, size.Y);
    }

    internal static Vector2 FootprintSize(GameActor replica, Transform2D basis)
    {
        Rect2 bounds = default;
        foreach (uint id in replica.GetShapeOwners())
        {
            if (replica.IsShapeOwnerDisabled(id)) continue;
            var transform = basis * replica.ShapeOwnerGetTransform(id);
            for (int i = 0; i < replica.ShapeOwnerGetShapeCount(id); ++i)
            {
                var rect = transform * replica.ShapeOwnerGetShape(id, i).GetRect();
                bounds = bounds.HasArea() ? bounds.Merge(rect) : rect;
            }
        }
        return bounds.Size;
    }

    internal static bool Clear(World2D world, GameActor actor, PhysicsShapeQueryParameters2D query, Transform2D transform,
        GameActor? first = null, Transform2D parentTransform = default)
    {
        // 同一物理步内连续跃迁、背刺时，空间索引可能仍指向前一具的旧位置。
        // 仅在投影选落点时补查本房实例的即时脚位，不改变普通移动、索敌和受击查询。
        var peers = actor is SampleEnemy { CombatProfile.SolidReplica: true } && actor.IsInsideTree()
            ? actor.GetTree().GetNodesInGroup(SampleEnemy.ReplicaBodyGroup) : null;
        foreach (uint id in actor.GetShapeOwners())
        {
            if (actor.IsShapeOwnerDisabled(id)) continue;
            query.Transform = transform * actor.ShapeOwnerGetTransform(id);
            for (int i = 0; i < actor.ShapeOwnerGetShapeCount(id); ++i)
            {
                var shape = actor.ShapeOwnerGetShape(id, i);
                query.Shape = shape;
                if (world.DirectSpaceState.IntersectShape(query, 1).Count != 0) return false;
                // 扣费前两具都还没入树，物理世界查不到第一具的脚底。
                if (first != null && Overlaps(shape, query.Transform, first, parentTransform * first.Transform)) return false;
                if (peers == null) continue;
                foreach (var peer in peers)
                    if (peer is SampleEnemy other && other != actor && (other.CollisionLayer & query.CollisionMask) != 0
                        && AttackContext.SameRoom(actor, other) && Overlaps(shape, query.Transform, other, other.GlobalTransform))
                        return false;
            }
        }
        return true;
    }

    private static bool Overlaps(Shape2D shape, Transform2D transform, GameActor other, Transform2D basis)
    {
        foreach (uint owner in other.GetShapeOwners())
        {
            if (other.IsShapeOwnerDisabled(owner)) continue;
            var at = basis * other.ShapeOwnerGetTransform(owner);
            for (int j = 0; j < other.ShapeOwnerGetShapeCount(owner); ++j)
                if (shape.Collide(transform, other.ShapeOwnerGetShape(owner, j), at)) return true;
        }
        return false;
    }
}
