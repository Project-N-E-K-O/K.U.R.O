using Godot;
using Kuros.Core;
using Kuros.Environments;
using Kuros.Scenes;

namespace Kuros.Companions;

internal readonly struct P2SupportPath(float groundProbeSpacing)
{
    internal bool ClearSegment(SamplePlayer player, RoomScope2D? room, Vector2 from, Vector2 to) =>
        CanTraverse(player, room, from, to) && IsPointClear(player, room, to);

    internal bool CanTraverse(SamplePlayer player, RoomScope2D? room, Vector2 from, Vector2 to)
    {
        if (from.IsEqualApprox(to)) return true;
        var transform = player.GlobalTransform;
        transform.Origin = from;
        if (player.TestMove(transform, to - from)) return false;
        // TestMove 扫掠实体，坑洞和房间边界另按间距采样。终点由调用方复核。
        int segments = Mathf.CeilToInt(from.DistanceTo(to) / Mathf.Max(1, groundProbeSpacing));
        for (int i = 1; i < segments; i++)
            if (!ValidGround(player, room, from.Lerp(to, (float)i / segments))) return false;
        return true;
    }

    private static bool ValidGround(SamplePlayer player, RoomScope2D? room, Vector2 point)
    {
        if (room != null && !room.Contains(point)) return false;
        var foot = PlatformCarryPhysics.CharacterGroundPosition(player) + point - player.GlobalPosition;
        var ground = FallPhysics.Query(player.GetWorld2D(), foot);
        return ground.Hazard == null || ground.Supported;
    }

    internal static bool IsPointClear(SamplePlayer player, RoomScope2D? room, Vector2 point)
    {
        if (!ValidGround(player, room, point)) return false;
        var space = player.GetWorld2D().DirectSpaceState;
        var transform = player.GlobalTransform;
        transform.Origin = point;
        using var query = new PhysicsShapeQueryParameters2D {
            CollisionMask = player.CollisionMask, Exclude = new() { player.GetRid() }
        };
        foreach (uint owner in player.GetShapeOwners())
        {
            if (player.IsShapeOwnerDisabled(owner)) continue;
            query.Transform = transform * player.ShapeOwnerGetTransform(owner);
            for (int i = 0; i < player.ShapeOwnerGetShapeCount(owner); i++)
            {
                query.Shape = player.ShapeOwnerGetShape(owner, i);
                if (space.IntersectShape(query, 1).Count > 0) return false;
            }
        }
        return true;
    }
}
