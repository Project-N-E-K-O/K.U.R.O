#if DEBUG
using Godot;
using Kuros.Actors.Enemies;
using Kuros.Builds.BuildCore;
using Kuros.Builds.Replica;
using Kuros.Managers;
using System.Linq;
using System.Threading.Tasks;

public partial class ReplicaCoreProbe
{
    private async Task PursuitChecks(Node2D room, Node2D other, SamplePlayer player, ReplicaCoreEffect core)
    {
        var manager = BuildSelectionManager.Instance;
        var definition = manager.FindEffectById("BuildReplica_C_002")!;
        void Pick(float cooldown)
        {
            Check(manager.DebugPick(player, manager.EffectPool.IndexOf(definition))
                && player.EffectController.GetEffect<ReplicaPursuitEffect>() is { Radius: 600, Delay: .5f } card
                && card.Cooldown == cooldown, $"C002 picked through manager, cooldown {cooldown}");
        }
        Pick(5);
        Aim(player, new(400, 0));
        var ally = await Summon(room, player, core, "Normal_guard1");
        // 暂停自主行走与主动起手，模拟一直没走进拳距。仍由实际核心推进选敌、时间与跃迁。
        static void Hold(SampleEnemy copy)
        {
            copy.StateMachine.ProcessMode = ProcessModeEnum.Disabled;
            copy.AttackTimer = 100;
            foreach (var move in copy.GetChildren().OfType<EnemyChaseMovement>())
                move.ProcessMode = ProcessModeEnum.Disabled;
        }
        Hold(ally);
        var origin = ally.GlobalPosition;
        var guardOwner = Guard(room, origin + new Vector2(-370, -350));
        var nearest = Guard(room, origin + new Vector2(370, 240));
        var foreign = Guard(other, origin + Vector2.Down * 220);
        await Frames(26);
        Check(ally.CombatTarget == guardOwner && ally.GlobalPosition.IsEqualApprox(origin),
            "guard still protects its owner before 0.5s");
        await Frames(24);
        Check(ally.CombatTarget == nearest && ally.IsPlayerInAttackRange()
            && ally.GlobalPosition.DistanceTo(nearest.GlobalPosition) < 300,
            $"C002 picks closest same-room target and lands within fist range, position {ally.GlobalPosition}");
        Capture("pursuit-melee");
        var arrived = ally.GlobalPosition;
        nearest.GlobalPosition = arrived + Vector2.Down * 380;
        await Frames(60);
        Check(ally.GlobalPosition.IsEqualApprox(arrived), "moving target cannot bypass 5s cooldown");
        guardOwner.QueueFree();
        nearest.QueueFree();
        foreign.QueueFree();
        await Key();
        await Frames(65);
        Pick(4);
        Pick(3);
        core.State.Battery = 1;
        ally = await Summon(room, player, core, "Normal_guard3");
        Hold(ally);
        origin = ally.GlobalPosition;
        var target = Guard(room, origin + Vector2.Up * 650);
        await Frames(58);
        Check(ally.GlobalPosition.IsEqualApprox(origin), "outside 600px, no jump");
        target.GlobalPosition = origin + Vector2.Up * 480;
        var obstruction = new StaticBody2D { Position = room.ToLocal(target.GlobalPosition) };
        obstruction.AddChild(new CollisionShape2D { Shape = new RectangleShape2D { Size = new(1700, 280) } });
        room.AddChild(obstruction);
        await Frames(58);
        Check(ally.GlobalPosition.IsEqualApprox(origin), "blocked landing cancels teleport");
        obstruction.QueueFree();
        await Frames(37);
        Check(ally.IsPlayerInAttackRange() && ally.CombatTarget == target
            && ally.GlobalPosition.DistanceTo(target.GlobalPosition) > ally.BehaviorConfig!.MinComfortDistance,
            $"ranged jump retains comfort distance once unblocked, position {ally.GlobalPosition}");
        Capture("pursuit-ranged");
        arrived = ally.GlobalPosition;
        await Frames(228);
        Check(ally.GlobalPosition.IsEqualApprox(arrived), "already in range, no repeat after cooldown");
        ally.StateMachine.ProcessMode = ProcessModeEnum.Inherit;
        ally.AttackTimer = 0;
        for (int i = 0; i < 230 && target.CurrentHealth == target.MaxHealth; ++i) await Frames();
        Check(target.CurrentHealth < target.MaxHealth, "post-jump AI attacks through ordinary controller");
        target.QueueFree();
        await Key();
        await Frames(65);
        var reinforcement = manager.FindEffectById("BuildReplica_C_006")!;
        Check(manager.DebugPick(player, manager.EffectPool.IndexOf(reinforcement)), "picked C006 with C002");
        core.State.Battery = 1;
        Aim(player, new(340, 0));
        ally = await Summon(room, player, core, "Normal_guard1", pair: true);
        var otherAlly = room.GetChildren().OfType<SampleEnemy>().Single(a => a != ally && a.CombatProfile != null);
        Hold(ally);
        Hold(otherAlly);
        target = Guard(room, ally.GlobalPosition + new Vector2(300, 390));
        await Frames(52);
        var a = ally.GetChildren().OfType<CollisionShape2D>().Single();
        var b = otherAlly.GetChildren().OfType<CollisionShape2D>().Single();
        Check(ally.IsPlayerInAttackRange() && otherAlly.IsPlayerInAttackRange() &&
            !a.Shape.Collide(a.GlobalTransform, b.Shape, b.GlobalTransform),
            $"C002 pair jumps to separate positions in attack range {a.GlobalPosition} / {b.GlobalPosition}");
        Capture("pursuit-pair");
        target.QueueFree();
        await Key();
        manager.ClearBuildState();
    }
}
#endif
