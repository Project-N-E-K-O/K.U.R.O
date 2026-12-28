using System.Linq;
using Godot;
using Kuros.Actors.Heroes;
using Kuros.Core;
using Kuros.Environments;
using Kuros.Managers;

namespace Kuros.Builds.Replica;

/// <summary>换位只交换世界位置。双方全部检查通过后才提交，免伤与冷却由调用者结算。</summary>
internal static class ReplicaSwap
{
    // 可以越过夹击中的角色，但完整身体不得穿越环境实体和关闭的战斗出口。
    private const uint Barriers = 1u | BattleExitGate.PlayerBarrierLayer;

    internal static bool TrySwap(SamplePlayer player, PlayerReplica twin)
    {
        if (!Ready(player) || !Ready(twin) || !AttackContext.SameRoom(player, twin)
            || player.IsFalling || player.InCompanionFlight
            || player.LockFacing && player.FacingRight != twin.FacingRight) return false;

        var fall = player.GetChildren().OfType<PlayerFallController>().FirstOrDefault();
        if (fall is { HasPendingFall: true } || fall is { IsFalling: true }) return false;

        var from = player.GlobalPosition;
        var to = twin.GlobalPosition;
        var motion = to - from;
        if (!motion.IsFinite() || motion.IsZeroApprox() || Overlap(player, twin, motion)) return false;

        var world = player.GetWorld2D();
        var foot = fall != null ? PlatformCarryPhysics.GroundPosition(player, fall.GroundProbePath)
            : PlatformCarryPhysics.CharacterGroundPosition(player);
        if (!SafeGround(world, foot + motion)
            || !SafeGround(world, PlatformCarryPhysics.CharacterGroundPosition(twin) - motion)) return false;

        var exclude = new Godot.Collections.Array<Rid> { player.GetRid(), twin.GetRid() };
        using var query = new PhysicsShapeQueryParameters2D
        {
            Exclude = exclude,
            CollisionMask = player.CollisionMask | twin.CollisionMask | player.CollisionLayer | twin.CollisionLayer | Barriers
        };
        // 换位时双方都离开原脚位。只排除这两个实例，其他分身及敌人的脚位仍然不可用。
        if (!ReplicaPlacement.Clear(world, player, query, player.GlobalTransform.Translated(motion))
            || !ReplicaPlacement.Clear(world, twin, query, twin.GlobalTransform.Translated(-motion))
            || PlatformCarryPhysics.ClipMotion(player, motion, Barriers, exclude) != motion
            || PlatformCarryPhysics.ClipMotion(twin, -motion, Barriers, exclude) != -motion) return false;

        player.GlobalPosition = to;
        twin.GlobalPosition = from;
        player.FlipFacing(twin.FacingRight);
        player.ForceUpdateTransform();
        twin.ForceUpdateTransform();
        player.ResetPhysicsInterpolation();
        twin.ResetPhysicsInterpolation();
        fall?.ResetSafeHistory();
        return true;
    }

    private static bool Ready(GameActor actor) => AttackContext.Live(actor) && actor.CanProcess()
        && actor.IsVisibleInTree() && actor.CollisionLayer != 0 && actor.CollisionMask != 0
        && PlatformCarryPhysics.HasEnabledBodyShape(actor);

    private static bool SafeGround(World2D world, Vector2 point)
    {
        var ground = FallPhysics.Query(world, point);
        return ground.Hazard == null || ground.Supported;
    }

    // 空间查询排除了双方，故单独校验两副可能尺寸、偏移不同的身体，避免换位后相互挤出。
    private static bool Overlap(GameActor player, GameActor twin, Vector2 motion)
    {
        foreach (uint a in player.GetShapeOwners())
        foreach (uint b in twin.GetShapeOwners())
        {
            if (player.IsShapeOwnerDisabled(a) || twin.IsShapeOwnerDisabled(b)) continue;
            var x = player.GlobalTransform * player.ShapeOwnerGetTransform(a);
            var y = twin.GlobalTransform * twin.ShapeOwnerGetTransform(b);
            for (int i = 0; i < player.ShapeOwnerGetShapeCount(a); i++)
            for (int j = 0; j < twin.ShapeOwnerGetShapeCount(b); j++)
            {
                var left = player.ShapeOwnerGetShape(a, i);
                var right = twin.ShapeOwnerGetShape(b, j);
                if (left.Collide(x, right, y)
                    || left.Collide(x.Translated(motion), right, y.Translated(-motion))) return true;
            }
        }
        return false;
    }
}
