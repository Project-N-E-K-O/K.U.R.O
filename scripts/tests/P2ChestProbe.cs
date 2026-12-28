using System.Linq;
using System.Threading.Tasks;
using Godot;
using Kuros.Companions;
using Kuros.Controllers;
using Kuros.Environments;
using Kuros.Items.Pickups;
using Kuros.Items.World;
using Kuros.Scenes;
using Kuros.Systems.Loot;
using Kuros.Systems.Rewards;

public partial class P2TaskProbe
{
    private async Task CheckSharedChests(Node2D world, SamplePlayer player, P2CompanionController p2)
    {
        var tasks = p2.Tasks!;
        var commands = p2.GetNode<P2CommandController>("Commands");
        var viewport = GetViewport();
        var canvas = viewport.CanvasTransform;
        async Task<bool> OffscreenMenu()
        {
            viewport.CanvasTransform = new Transform2D(0, viewport.GetVisibleRect().Size / 2 - player.GlobalPosition);
            Input.ActionPress(commands.ActionName);
            await Frames(30);
            bool offers = commands.Menu.Visible && commands.Menu.GetChildren().OfType<Label>().Any(l=>l.Visible && l.Text=="交互");
            Input.ActionRelease(commands.ActionName);
            await Frames(3);
            viewport.CanvasTransform = canvas;
            return offers;
        }

        // 使用实际摆放与实例覆盖，不运行测试关其它机关。
        var source = GD.Load<PackedScene>("res://scenes/levels/Test_begin.tscn").Instantiate<Node2D>();
        var row = new Node2D { Position = new Vector2(6000, 3200) };
        var corridor = GD.Load<PackedScene>("res://scenes/newlevels/C_challenge_03.tscn").Instantiate<Node2D>();
        var boxes = source.GetChildren().Concat(corridor.GetChildren()).OfType<RewardChest>().Where(c => !c.StartsLocked).ToArray();
        foreach (var box in boxes)
        {
            box.Owner = null;
            box.Reparent(row, false);
        }
        source.Free();
        corridor.Free();
        world.AddChild(row);
        var bounds = new Rect2(boxes[0].GlobalPosition, Vector2.Zero);
        foreach (var box in boxes) bounds = bounds.Expand(box.GlobalPosition);
        bounds = bounds.Grow(2200);
        RoomScope2D.Attach(row, bounds);
        player.GlobalPosition = bounds.Position + Vector2.One * 250;
        p2.SnapToPlayer();
        await Frames(5);
        Check(boxes.Length > 1 && boxes.All(b => b.GetChildren().OfType<CompanionChestTarget>().Count() == 1),
            "Test_begin and C03 chests inherit exactly one command target each");
        Check(!await OffscreenMenu(), "several offscreen chests never select one implicitly");
        var first = boxes[0];
        var target = first.GetChildren().OfType<CompanionChestTarget>().Single();
        bool Order() => tasks.TryCommand(P2TaskKind.OpenChest, target: target);
        first.AllowCompanionOpen = false;
        Check(!Order() && first.IsUnlocked, "per-instance opt-out keeps the ordinary chest unlocked");
        first.AllowCompanionOpen = true;
        Check(Order(), "ordinary chest accepts explicit order without a room script");
        first.AllowCompanionOpen = false;
        await Frames(3);
        Check(!tasks.Active && !first.IsOpened && !first.IsOpening, "revoking access while travelling cancels before opening");
        first.AllowCompanionOpen = true;
        first.RewardProfile = DataReward(first);
        RewardPickup? delivered = null;
        first.DropSpawned += item => delivered = item as RewardPickup;
        Check(Order(), "re-enabled chest accepts a new order");
        await Until(() => !tasks.Active, 800);
        await Frames(5); // 搬运结束后延迟恢复碰撞，等待物理世界重新建立重叠。
        Check(first.IsOpened && delivered?.IsInteractionAvailable(player) == true
            && boxes.Skip(1).All(b => !b.IsOpened && !b.IsOpening), "only the designated ordinary box opens and returns its own drop");
        delivered!.QueueFree();
        await Frames(8);
        var second = boxes[1];
        second.RewardProfile = null;
        second.LootTable = new LootDropTable { Pools = new[] { new LootDropPool {
            Presentation = first.RewardProfile.Presentation,
            Entries = new[] { new LootDropEntry { Content = new ItemLootContent {
                Items = new[] { GD.Load<Kuros.Items.ItemDefinition>("res://resources/items/Weapon_Slash_Baguette.tres") }
            } } }
        } } };
        Node2D? cargo = null;
        second.DropSpawned += node => cargo = node;
        Check(tasks.TryCommand(P2TaskKind.OpenChest, target: second.GetNode<CompanionChestTarget>("CompanionTarget")),
            "a chest using a normal item loot table also accepts delegation");
        await Until(() => !tasks.Active, 800);
        await Frames(5);
        Check(second.IsOpened && cargo is ICompanionCarryable item && !item.IsBeingCarried
            && item.CarryPoint.DistanceTo(player.GlobalPosition) < 6, "world item factory returns the original eligible item");
        cargo!.QueueFree();
        row.QueueFree();
        await Frames(8);

        foreach (var path in new[] { "C_challenge_01", "C_challenge_02" })
        {
            var locked = GD.Load<PackedScene>($"res://scenes/newlevels/{path}.tscn").Instantiate<Node2D>();
            world.AddChild(locked);
            var chest = locked.GetNode<RewardChest>("RewardChest");
            var special = chest.GetChildren().OfType<CompanionChestTarget>().Single();
            Check(chest.AccessPolicy is ChallengeChestAccess && !special.CanUse(p2)
                && !tasks.TryCommand(special.Kind, target: special) && !chest.IsUnlocked, path + " cannot bypass combat");
            locked.QueueFree();
            await Frames(4);
        }

        foreach (string gate in new[] { "LeftGate", "RightGate" })
        {
            var room = GD.Load<PackedScene>("res://scenes/tests/BarrageCorridorFixture.tscn").Instantiate<Node2D>();
            room.Position = new Vector2(24000, 12500);
            world.AddChild(room);
            var chest = room.GetNode<RewardChest>("RewardChest");
            var waves = room.GetNode<WaveSpawnManager>("WaveSpawnManager");
            var gates = room.GetNode<CorridorGateController>("CorridorGates");
            var door = gates.GetNode<Node2D>(gate);
            var trigger = waves.TriggerArea!.GetNode<CollisionShape2D>("CollisionShape2D");
            var origin = door.GlobalPosition + (door.GlobalPosition - trigger.GlobalPosition).Normalized() * 350;
            RoomScope2D.Attach(room, new Rect2(origin, Vector2.Zero).Expand(chest.GlobalPosition).Grow(800));
            player.GlobalPosition = origin;
            p2.SnapToPlayer();
            await Frames(5);
            Check(!waves.TriggerArea.OverlapsBody(player), gate + " player starts outside the trigger");
            Check(!await OffscreenMenu(), gate + " ignores a single distant chest");
            Check(!tasks.Active, gate + " neutral release keeps the companion idle");
            var remote = chest.GetChildren().OfType<CompanionChestTarget>().Single();
            chest.RewardProfile = DataReward(chest);
            RewardPickup? returned = null;
            chest.DropSpawned += item => returned = item as RewardPickup;
            Check(tasks.TryCommand(remote.Kind, target: remote), gate + " accepts the ordinary chest order");
            await Until(() => !tasks.Active, 1100);
            await Frames(5);
            Check(tasks.Stage == P2TaskStage.Completed && chest.IsOpened && waves.IsEncounterCompleted
                && waves.SpawnedEnemyIds.Count == 0 && !gates.IsLocked && returned?.IsInteractionAvailable(player) == true,
                gate + " companion crosses trigger without spawning, completes and delivers to the entrance");
            room.QueueFree();
            await Frames(5);
        }
        player.GlobalPosition = Vector2.Zero;
        p2.SnapToPlayer();
        await Frames(5);
    }

    private static ChestRewardProfile DataReward(RewardChest chest)
    {
        var profile = chest.RewardProfile!;
        return new ChestRewardProfile {
            ProfileId = "delivery_test", BaseRareChance = 0, PickupScene = profile.PickupScene,
            CoinScene = profile.CoinScene, Presentation = profile.Presentation,
            Entries = new() { profile.Entries.First(e => e.Rarity == RewardRarity.Common && e.Reward is ExperienceRewardDefinition) }
        };
    }
}
