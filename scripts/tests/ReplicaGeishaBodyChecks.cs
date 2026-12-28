#if DEBUG
using System.Linq;
using System.Threading.Tasks;
using Godot;
using Kuros.Actors.Enemies;
using Kuros.Actors.Enemies.Attacks;
using Kuros.Builds.BuildCore;
using Kuros.Managers;

public partial class ReplicaCoreProbe
{
    private async Task GeishaBodyChecks(Node2D room, SamplePlayer player, ReplicaCoreEffect core)
    {
        var manager = BuildSelectionManager.Instance;
        foreach (int n in new[] { 5, 6 })
        {
            var card = manager.FindEffectById($"BuildReplica_C_{n:000}");
            Check(card != null && manager.DebugPick(player, manager.EffectPool.IndexOf(card)), $"picked C{n:000}");
        }
        foreach (string type in new[] { "A", "B" })
        {
            var model = core.Catalog!.Models.Single(m => m.EnemyScene.ResourcePath.EndsWith($"/Enemy_E1_geisha{type}.tscn"));
            core.State.Sample = model;
            core.State.Battery = 1;
            Aim(player, new(340, 0));
            await Key(32);
            var pair = room.GetChildren().OfType<EnemyE1GeishaBase>().Where(a => a.CombatProfile != null).ToArray();
            Check(pair.Length == 2, $"C006 deploys two Geisha {type}");
            foreach (var copy in pair) copy.EnterSpiderForm();
            await Frames(3);
            // 背刺瞄准相同的背后位置，直线突进的原终点则落在目标脚下。
            var target = Guard(room, pair[0].GlobalPosition + Vector2.Right * 1160);
            var attacks = pair.Select(a => a.GetNode<EnemyAttackTemplate>(model.SignatureAttackPath)).ToArray();
            for (int i = 0; i < 270 && !attacks.All(a => a.CurrentPhase == EnemyAttackTemplate.AttackPhase.Active); ++i)
                await Frames();
            Check(attacks.All(a => a.CurrentPhase == EnemyAttackTemplate.AttackPhase.Active)
                  && pair.All(a => a.CombatTarget == target && a.GlobalPosition.DistanceTo(target.GlobalPosition) < 250),
                $"C005 both Geisha {type} land in reach of {target.GlobalPosition}, " +
                string.Join(", ", pair.Select((copy, i) => $"{attacks[i].CurrentPhase} {copy.GlobalPosition}")));
            var one = pair[0].GetNode<CollisionShape2D>("SpiderBodyShape");
            var two = pair[1].GetNode<CollisionShape2D>("SpiderBodyShape");
            var feet = target.GetChildren().OfType<CollisionShape2D>().Single();
            Check(!one.Disabled && !two.Disabled && !one.Shape.Collide(one.GlobalTransform, two.Shape, two.GlobalTransform)
                && !feet.Shape.Collide(feet.GlobalTransform, one.Shape, one.GlobalTransform)
                && !feet.Shape.Collide(feet.GlobalTransform, two.Shape, two.GlobalTransform),
                $"simultaneous Geisha {type} strikes keep distinct feet {one.GlobalPosition} / {two.GlobalPosition}");
            if (GetViewport().GetCamera2D() is { } camera)
                camera.GlobalPosition = target.GlobalPosition + Vector2.Up * 200;
            await Frames(8);
            Capture($"enemy-body-flash-{type}");
            await Key();
            target.QueueFree();
            await Frames(65);
        }
        manager.ClearBuildState();
    }
}
#endif
