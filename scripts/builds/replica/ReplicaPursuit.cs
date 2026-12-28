using Godot;
using Kuros.Actors.Enemies;
using Kuros.Actors.Enemies.States;
using Kuros.Core;
using Kuros.Environments;
using Kuros.Managers;
using Kuros.Scenes;

namespace Kuros.Builds.Replica;

/// <summary>C002 的计时与选敌仅属于这一具投影。收回转为残留时沿用，实际退场后一起释放。</summary>
internal sealed class ReplicaPursuit
{
    private double _waiting;
    private double _cooldown;
    private GameActor? _locked;

    // true 表示已接管本帧选敌。不强制进入 Attack，出招条件、冷却和动画仍由型号控制器处理。
    internal bool Tick(SampleEnemy projection, SamplePlayer player, ReplicaPursuitEffect card, float dt)
    {
        _cooldown = System.Math.Max(0, _cooldown - dt);
        if (projection.CombatProfile is not { IsCancelled: false } profile || profile.Beneficiary != player
            || !AttackContext.SameRoom(projection, player)) return false;

        var current = projection.CombatTarget;
        var state = projection.StateMachine?.CurrentState;
        if (_locked != null)
        {
            // 一旦真正起手，常规 Retarget 已能保持出招目标。目标失效也应立即解除锁定。
            if (state is not EnemyAttackState && _cooldown > 1e-6 && current == _locked) return true;
            _locked = null;
        }
        if (_cooldown > 1e-6 || current == null || projection.AttackArea is not { } area
            || !GodotObject.IsInstanceValid(area) || !area.IsInsideTree()
            || state is not (EnemyIdleState or EnemyWalkState or EnemyCloseInState)
            || projection.IsPlayerInAttackRange())
        {
            _waiting = 0;
            return false;
        }
        _waiting += dt;
        if (_waiting + 1e-6 < card.Delay) return false;
        _waiting = 0;

        // 等待期结束后再取最近合法目标。转移前不改动型号原有的护主/切后排选择。
        if (projection.CanStartAttack() || !RoomScope2D.TryResolveMember(projection, out var room)) return false;
        var origin = projection.GlobalPosition;
        var target = ReplicaModel.FindTarget(projection, profile, room, origin);
        if (target == null || origin.DistanceSquaredTo(target.GlobalPosition) > card.Radius * card.Radius
            || !TryLanding(projection, player, area, target, room, card.Radius, out var point)) return false;

        profile.SetTarget(target);
        _locked = target;
        _cooldown = card.Cooldown;
        projection.GlobalPosition = point;
        projection.Velocity = Vector2.Zero;
        projection.FlipFacing(target.GlobalPosition.X > point.X);
        projection.ForceUpdateTransform();
        projection.ResetPhysicsInterpolation();
        return true;
    }

    private static bool TryLanding(SampleEnemy projection, SamplePlayer player, Area2D area, GameActor target,
        RoomScope2D? room, float radius, out Vector2 point)
    {
        var origin = projection.GlobalPosition;
        point = origin;
        var world = projection.GetWorld2D();
        var foot = PlatformCarryPhysics.CharacterGroundPosition(projection) - origin;
        var destination = target.GlobalPosition;
        float preferredSide = origin.X < destination.X ? -1 : 1;
        float comfort = projection.BehaviorConfig is { Positioning: EnemyBehaviorConfig.PositioningStrategy.KeepDistance } config
            ? config.MinComfortDistance : 0;
        const uint walls = 1u | BattleExitGate.PlayerBarrierLayer;
        using var query = new PhysicsShapeQueryParameters2D
        {
            Exclude = new() { projection.GetRid() },
            CollisionMask = projection.CollisionMask | target.CollisionLayer | player.CollisionLayer | walls
        };
        using var line = PhysicsRayQueryParameters2D.Create(destination, destination, walls);

        // 由当前型号实际攻击区的世界尺寸推导横向射程，近战与远程都优先落在目标同排。
        foreach (uint id in area.GetShapeOwners())
        {
            if (area.IsShapeOwnerDisabled(id)) continue;
            var at = area.GlobalTransform * area.ShapeOwnerGetTransform(id);
            for (int i = 0; i < area.ShapeOwnerGetShapeCount(id); ++i)
            {
                var shape = area.ShapeOwnerGetShape(id, i);
                var bounds = at * shape.GetRect();
                // 检测半径只决定能追谁。打印机等型号的安全射程可能比检测半径还大。
                float reach = Mathf.Max(Mathf.Abs(bounds.Position.X - origin.X), Mathf.Abs(bounds.End.X - origin.X));
                if (comfort < radius) reach = Mathf.Min(radius, reach);
                if (reach <= 0) continue;
                foreach (float side in new[] { preferredSide, -preferredSide })
                {
                    bool flip = projection.FacingRight != (side < 0);
                    if (flip && projection.LockFacing) continue;
                    var offset = at.Origin - origin;
                    var attack = at;
                    if (flip)
                    {
                        offset.X = -offset.X;
                        attack.X = new(-at.X.X, at.X.Y);
                        attack.Y = new(-at.Y.X, at.Y.Y);
                    }
                    foreach (float fraction in new[] { .75f, .95f, .55f, .35f })
                    {
                        float range = reach * fraction;
                        if (range <= Mathf.Min(comfort, reach * .9f)) continue;
                        var candidate = destination + Vector2.Right * (side * range);
                        if (room != null && !room.Contains(candidate)) continue;
                        attack.Origin = candidate + offset;
                        if (!Touches(shape, attack, target.CombatHitArea ?? (CollisionObject2D)target)) continue;
                        var basis = projection.GlobalTransform;
                        basis.Origin = candidate;
                        if (!ReplicaPlacement.Clear(world, projection, query, basis)) continue;
                        var ground = FallPhysics.Query(world, candidate + foot);
                        if (ground.Hazard != null && !ground.Supported) continue;
                        line.To = candidate;
                        if (world.DirectSpaceState.IntersectRay(line).Count != 0) continue;
                        point = candidate;
                        return true;
                    }
                }
            }
        }
        return false;
    }

    private static bool Touches(Shape2D attack, Transform2D at, CollisionObject2D target)
    {
        foreach (uint id in target.GetShapeOwners())
        {
            if (target.IsShapeOwnerDisabled(id)) continue;
            var transform = target.GlobalTransform * target.ShapeOwnerGetTransform(id);
            for (int i = 0; i < target.ShapeOwnerGetShapeCount(id); i++)
                if (attack.Collide(at, target.ShapeOwnerGetShape(id, i), transform)) return true;
        }
        return false;
    }
}
