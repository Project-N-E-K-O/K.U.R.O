using Godot;
using System.Collections.Generic;
using Kuros.Environments;
using Kuros.Items.World;
using Kuros.Scenes;

namespace Kuros.Companions;

internal sealed partial class P2FlightSession
{
    private Vector2? _lastClear;

    private void TrackLanding()
    {
        if (_lastClear != _player.GlobalPosition && ClearAt(_player.GlobalPosition))
            _lastClear = _player.GlobalPosition;
    }

    private bool AbovePit(Vector2 point)
    {
        var foot = PlatformCarryPhysics.CharacterGroundPosition(_player) + point - _player.GlobalPosition;
        var ground = FallPhysics.Query(_player.GetWorld2D(), foot);
        return ground.Hazard != null && !ground.Supported;
    }

    // 直接查询玩家真实形状，包含飞行时正在忽略的碰撞体。
    private bool ClearAt(Vector2 point, HashSet<RigidBodyWorldItemEntity>? breakables = null)
    {
        var space = _player.GetWorld2D().DirectSpaceState;
        var transform = _player.GlobalTransform;
        transform.Origin = point;
        using var query = new PhysicsShapeQueryParameters2D {
            CollisionMask = _player.CollisionMask, Exclude = new() { _player.GetRid() }
        };
        foreach (uint owner in _player.GetShapeOwners())
        {
            if (_player.IsShapeOwnerDisabled(owner)) continue;
            query.Transform = transform * _player.ShapeOwnerGetTransform(owner);
            for (int i = 0; i < _player.ShapeOwnerGetShapeCount(owner); i++)
            {
                query.Shape = _player.ShapeOwnerGetShape(owner, i);
                foreach (var hit in space.IntersectShape(query))
                {
                    if (breakables == null) return false;
                    if (hit["collider"].AsGodotObject() is not PhysicsBody2D body || !_ignored.TryGetValue(body, out var item))
                        continue;
                    if (item is not { Destructible:true, IsPickupAvailable:true, ItemDefinition.IsFurniture:true }
                        || !item.IsVisibleInTree()) return false;
                    breakables.Add(item);
                }
            }
        }
        return breakables != null || !AbovePit(point);
    }

    private void Land()
    {
        var origin = _player.GlobalPosition;
        if (AbovePit(origin)) return; // 坑洞交还原坠落逻辑。
        var breakables = new HashSet<RigidBodyWorldItemEntity>();
        if (ClearAt(origin, breakables))
        {
            foreach (var item in breakables) item.RequestDestroy();
            return;
        }
        // 保留飞行例外做路径扫掠，禁止纠偏穿越闸门或墙壁。
        if (!RoomScope2D.TryResolve(_player, out var room)) return;
        bool TryLand(Vector2 point)
        {
            if ((room != null && !room.Contains(point)) || !ClearAt(point)
                || _player.TestMove(_player.GlobalTransform, point - origin)) return false;
            _player.GlobalPosition = point;
            return true;
        }
        var back = _lastClear.GetValueOrDefault(origin) - origin;
        var direction = back.IsZeroApprox() ? Vector2.Right : back.Normalized();
        if (_lastClear.HasValue && back.Length() <= _settings.LandingStep * _settings.LandingRings && TryLand(_lastClear.Value)) return;
        for (int ring = 1; ring <= _settings.LandingRings; ring++)
            for (int i = 0; i < _settings.LandingDirections; i++)
                if (TryLand(origin + direction.Rotated(Mathf.Tau * i / _settings.LandingDirections) * ring * _settings.LandingStep)) return;
        if (_lastClear.HasValue) TryLand(_lastClear.Value);
    }
}
