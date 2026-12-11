using System;
using Godot;

namespace Kuros.Core;

/// <summary>投掷实体与轨迹预览共用的永久空气墙查询，不修改墙体或物品的物理层。</summary>
public static class ThrowWallCollision
{
    /// <summary>标记在实际参与碰撞的 PhysicsBody2D 上，不能标记在美术容器上。</summary>
    public const string GroupName = "throw_blocking_wall";

    private static bool IsWall(PhysicsBody2D body)
        => body is not GameActor && (body.IsInGroup(GroupName)
            || string.Equals(body.Name.ToString(), "AirWall", StringComparison.OrdinalIgnoreCase));

    /// <summary>沿原有前视射线查墙；非墙物体只排除，不使后方的墙漏检。</summary>
    public static bool Intersects(PhysicsDirectSpaceState2D space, Vector2 from, Vector2 to)
    {
        var excluded = new Godot.Collections.Array<Rid>();
        var query = new PhysicsRayQueryParameters2D
        {
            From = from,
            To = to,
            CollideWithBodies = true,
            CollideWithAreas = false
        };

        while (true)
        {
            var hit = space.IntersectRay(query);
            if (!hit.TryGetValue("collider", out var collider)
                || collider.AsGodotObject() is not PhysicsBody2D body)
                return false;
            if (IsWall(body)) return true;

            excluded.Add(body.GetRid());
            query.Exclude = excluded;
        }
    }
}
