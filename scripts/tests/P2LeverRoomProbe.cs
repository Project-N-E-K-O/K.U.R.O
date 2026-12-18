using System;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using Kuros.Companions;
using Kuros.Environments;
using Kuros.Items.Pickups;
using Kuros.Scenes;
using Kuros.Systems.Stage;
using Kuros.Systems.Rewards;

public partial class P2TaskProbe
{
    private const string LeverRoomPath = "res://scenes/newlevels/C_challenge_04.tscn";

    private async Task CheckLeverPreview()
    {
        var preview = GD.Load<PackedScene>("res://scenes/tests/LeverRoomPreview.tscn").Instantiate<Node2D>();
        var viewport = GetViewport();
        var canvas = viewport.CanvasTransform;
        preview.GetNode<P2DialogueController>("World/P2/AI_Dialogue").EnableHints = false;
        AddChild(preview);
        var world = preview.GetNode<Node2D>("World");
        var player = world.GetNode<SamplePlayer>("MainCharacter");
        var p2 = world.GetNode<P2CompanionController>("P2");
        var commands = p2.GetNode<P2CommandController>("Commands");
        var cursor = viewport.GetVisibleRect().GetCenter();
        commands.VirtualCursor = cursor;
        var lever = world.GetNode<ReboundLever>("Room/ReboundLever");
        var chest = world.GetNode<RewardChest>("Room/RewardChest");
        await Frames(30);
        Check(lever.CanInteract(player) && p2.Player == player, "F6 preview uses production player, room and partner");
        if (DisplayServer.GetName() != "headless")
        {
            SavePreview("preview-lever");
        }
        var dialogue = p2.GetNode<P2DialogueController>("AI_Dialogue");
        dialogue.EnableHints = true;
        var target = chest.GetChildren().OfType<CompanionChestTarget>().Single();
        Check(!p2.Tasks!.TryCommand(P2TaskKind.OpenChest, target:target), "no delegation without cracking");
        commands.Skills!.AllowLoadoutChanges = true;
        Check(commands.Skills.EquipSlot(0,commands.Skills.SupportSkills.Single(s=>s.Handler is P2IntrusionSkillHandler).SkillId),
            "cracking enables delegation");
        commands.VirtualCursor = target.GetGlobalTransformWithCanvas().Origin;
        await Frames(2);
        var outline = (ShaderMaterial)chest.GetNode<AnimatedSprite2D>(chest.OutlineAnimatedPath).Material;
        Check(outline.GetShaderParameter("outline_color").AsColor().IsEqualApprox(Colors.White),
            "pointed chest uses its existing proximity outline");
        Input.ActionPress(commands.ActionName);
        await Frames(3);
        Input.ActionRelease(commands.ActionName);
        await Frames(14);
        Check(p2.Tasks!.HasPlayerOrder && p2.Tasks.Kind == P2TaskKind.OpenChest && !chest.IsUnlocked,
            "short interaction explicitly orders the pointed chest without bypassing its lock");
        Check(commands.Marker!.Visible && commands.Marker.GlobalPosition.IsEqualApprox(target.GlobalPosition),
            "marker stays at the original chest during travel");
        Check(GetNode("/root/Dialogic").Get("current_timeline").VariantType != Variant.Type.Nil,
            "order starts a Dialogic bubble");
        if (DisplayServer.GetName() != "headless") SavePreview("order-chest");
        string BubbleText() => GetNode("/root/Dialogic").Get("Text").AsGodotObject().Get("dialog_text").AsString();
        var firstLine = BubbleText();
        p2.Tasks.TryCommand(P2TaskKind.Recall);
        Check(!commands.Marker.Visible, "recall clears the destination");
        await Frames(20);
        Check(firstLine.Length > 0 && BubbleText().Length > 0 && BubbleText() != firstLine
            && GetNode("/root/Dialogic").Get("current_timeline").VariantType != Variant.Type.Nil,
            "recall replaces the current Dialogic line after timeline cleanup");
        dialogue.CancelActiveHint();
        dialogue.EnableHints = false;
        await Until(() => !p2.Tasks.Active);
        Input.ActionPress(commands.ActionName);
        await Frames(30);
        Check(commands.Menu.Visible && !commands.Menu.HasNode("ContextAction") && !commands.Menu.HasNode("Standby"),
            "context actions stay outside wheel");
        if (DisplayServer.GetName() != "headless") SavePreview("order-menu");
        Input.ActionRelease(commands.ActionName);
        await Frames(3);
        Check(!p2.Tasks.Active, "neutral release keeps chest locked");
        world.GetNode<Camera2D>("Camera2D").Enabled = false;
        commands.VirtualCursor = cursor;
        await Frames(2);
        var knob = lever.GlobalPosition + new Vector2(-88, -252);
        viewport.CanvasTransform = new Transform2D(0, cursor - knob);
        Input.ActionPress(commands.ActionName);
        await Frames(3);
        Input.ActionRelease(commands.ActionName);
        await Until(() => lever.Held);
        Check(lever.CompanionHandle?.Holder == p2, "short press on the lever knob uses its separate standing point");
        p2.Tasks.TryCommand(P2TaskKind.Recall);
        await Frames(3);
        Check(!lever.Held && lever.Fraction < 1, "recall starts lever return");
        p2.GetNode<P2DialogueController>("AI_Dialogue").CancelActiveHint();
        preview.QueueFree();
        await Frames(10);
        viewport.CanvasTransform = canvas;
    }

    private async Task CheckLeverRoom(Node2D world, SamplePlayer player, P2CompanionController p2)
    {
        var config = GD.Load<StageConfig>("res://resources/stages/stage_2a.tres");
        var catalog = GD.Load<RoomCatalog>("res://resources/stages/hotel_room_catalog.tres");
        var pool = GridFloorGenerator.RoomSources.FromDefinitions(catalog.Rooms, config.FloorTheme);
        bool planned = false;
        for (int seed = 1; !planned && seed <= 12; seed++)
        {
            var grid = new GridFloorGenerator(config.GridFloor!, seed, pool);
            if (!grid.TryPlan(player, out var error, config)) throw new InvalidOperationException(error);
            planned = grid.RoomPaths.Contains(LeverRoomPath);
        }
        Check(planned, "hotel C floor planner can select the two-cell lever room");

        var scene = GD.Load<PackedScene>(LeverRoomPath);
        var tasks = p2.Tasks!;
        var speed = p2.FollowSpeed;
        p2.FollowSpeed = 1500;
        var viewport = GetViewport();
        var canvas = viewport.CanvasTransform;
        foreach (var path in new[] { "solo", "hold", "reward", "coins", "cancel" })
        {
            var room = scene.Instantiate<GridRoomContent>();
            room.Position = new(3900, 5100);
            world.AddChild(room);
            var lever = room.GetNode<ReboundLever>("ReboundLever");
            var chest = room.GetNode<RewardChest>("RewardChest");
            var target = chest.GetNode<CompanionChestTarget>("CompanionTarget");
            var handle = lever.CompanionHandle!;
            var start = lever.GlobalPosition + new Vector2(50, 100);
            var finish = chest.GlobalPosition + new Vector2(0, 120);
            var bounds = new Rect2(start, Vector2.Zero).Expand(finish).Grow(600);
            RoomScope2D.Attach(room, bounds);
            player.GlobalPosition = start;
            p2.SnapToPlayer();
            await Frames(5);
            Check(lever.CanInteract(player) && !chest.TryUnlockAndOpen(player) && !chest.IsUnlocked,
                path + " starts locked, with real lever overlap");

            int opens = 0;
            int starts = 0;
            chest.Opened += () => opens++;
            chest.OpeningStarted += _ => starts++;
            var production = chest.RewardProfile!;
            var entry = production.Entries.First(e => e.Rarity == RewardRarity.Common && (path switch {
                "coins" => e.Reward is CurrencyRewardDefinition,
                "cancel" => e.EntryId == "build_reserve",
                _ => e.Reward is ExperienceRewardDefinition
            }));
            chest.RewardProfile = new ChestRewardProfile {
                ProfileId = "probe", BaseRareChance = 0, PickupScene = production.PickupScene,
                CoinScene = production.CoinScene, Presentation = production.Presentation,
                Entries = new() { entry }
            };
            RewardPickup? reward = null;
            RewardDefinition? original = null;
            chest.DropSpawned += node => { if (node is RewardPickup item) { reward = item; original = item.Reward; } };
            if (path == "solo")
            {
                p2.Hide();
                Input.ActionPress(lever.ActionName);
                await Frames(8);
                Check(lever.WindowOpen && lever.Held && lever.Fraction == 1, "player holds using the real interaction action");
                Input.ActionRelease(lever.ActionName);
                await Frames(5);
                float time = lever.Remaining;
                GetTree().Paused = true;
                await Frames(5);
                GetTree().Paused = false;
                Check(!lever.Held && time > 0 && time < lever.ReturnSeconds && lever.Remaining == time, "release starts return and pause freezes it");
                lever.Interact(player);
                Check(lever.Cycle == 1 && lever.Fraction == 1, "re-press refills the same cycle");
                Input.ActionPress("move_back");
                Input.ActionPress("move_right");
                await Until(() => player.GlobalPosition.Y >= finish.Y, 240);
                Input.ActionRelease("move_back");
                await Until(() => chest.CanInteract(player), 240);
                Input.ActionRelease("move_right");
                await Frames(12);
                Check(starts == 0 && chest.CanInteract(player), $"solo walk without dash or companion, reaction margin {lever.Remaining:F2}s");
                await Until(() => lever.Remaining < 0.12f, 360);
                Check(lever.IsWarning, "final second warns before the deadline");
                Input.ActionPress(chest.ActionName);
                await Frames(3);
                Input.ActionRelease(chest.ActionName);
                Check(starts == 1 && !chest.TryUnlockAndOpen(player), "last-moment player interaction commits exactly once");
                await Until(() => chest.IsOpened);
                Check(opens == 1 && !lever.IsEnabled, "opening finishes after the original deadline");
                p2.Show();
            }
            else if (path == "hold")
            {
                player.GlobalPosition = finish;
                lever.ReturnSeconds = 0.25f;
                Check(tasks.TryCommand(handle.Kind, target: handle), "partner can hold");
                await Until(() => lever.Held);
                await Frames(25);
                Check(chest.CanInteract(player) && lever.Fraction == 1 && !chest.IsUnlocked, "holding permits but never auto-opens");
                p2.Stun(0.15f);
                await Frames(20);
                Check(!lever.WindowOpen && !chest.CanInteract(player) && !tasks.Active, "stun releases and relocks");
                Check(tasks.TryCommand(handle.Kind, target: handle), "hold can retry");
                await Until(() => lever.Held);
                chest.Interact(player);
                Check(starts == 1 && handle.Holder == null && !tasks.Active && tasks.Stage == P2TaskStage.Completed,
                    "player opening completes the companion hold");
                await Until(() => chest.IsOpened);
            }
            else
            {
                if (path == "reward")
                {
                    lever.ReturnSeconds = 0.15f;
                    Check(tasks.TryCommand(target.Kind, target: target), "explicit early open command");
                    lever.Interact(player);
                    await Frames(15);
                    Check(!tasks.Active && starts == 0 && !lever.WindowOpen, "en route authorization expires");
                    lever.Interact(player);
                    await Frames(15);
                    Check(starts == 0 && !chest.IsUnlocked, "next cycle does not inherit an order");
                    lever.ReturnSeconds = 5;
                    Check(tasks.TryCommand(P2TaskKind.HoldPosition, target.Point), "standby at chest");
                    await Until(() => tasks.Stage == P2TaskStage.Holding);
                    lever.Interact(player);
                    await Frames(12);
                    Check(starts == 0 && !chest.IsUnlocked, "standby is not permission");
                    if (DisplayServer.GetName() != "headless")
                    {
                        var size = viewport.GetVisibleRect().Size;
                        var view = Transform2D.Identity.Scaled(Vector2.One * Mathf.Min(size.X / 3100, size.Y / 1744));
                        view.Origin = size / 2 - view * (start.Lerp(finish, 0.5f) + new Vector2(0,-145));
                        viewport.CanvasTransform = view;
                        await Frames(4);
                        SavePreview("lever");
                        viewport.CanvasTransform = canvas;
                    }
                }
                int gold = player.GetGold();
                int score = player.Score;
                Check(tasks.TryCommand(target.Kind, target: target), "authorized " + path);
                if (path != "reward")
                {
                    await Until(() => tasks.Stage == P2TaskStage.Waiting);
                    Check(starts == 0 && !tasks.TryCommand(target.Kind, target: target), "waiting order does not renew");
                    player.GlobalPosition = bounds.End + Vector2.One * 50;
                    await Frames(4);
                    Check(!tasks.Active, "leaving the room revokes permission");
                    player.GlobalPosition = start;
                    await Frames(5);
                    Check(tasks.TryCommand(target.Kind, target: target), "can issue a fresh order");
                    await Until(() => tasks.Stage == P2TaskStage.Waiting);
                    lever.Interact(player);
                }
                await Until(() => chest.IsOpened);
                Check(opens == 1 && starts == 1, "authorized opening resolves once");
                if (path == "coins")
                {
                    await Until(() => !tasks.Active, 1000);
                    Check(chest.GetChildren().OfType<CompanionChestTarget>().Count() == 1
                        && p2.GlobalPosition.DistanceTo(target.ToGlobal(target.AfterOpenOffset)) < 1,
                        "wait at the shared chest landing point without chasing individual coins");
                    Check(tasks.Stage == P2TaskStage.Completed && player.GetGold() == gold + 10, $"collect all ten actual coins once (got {player.GetGold()-gold})");
                }
                else
                {
                    await Until(() => reward?.IsBeingCarried == true);
                    Check(p2.GetNode<Kuros.Systems.FSM.StateMachine>(p2.StateMachinePath).CurrentState.Name == "Carry",
                        "chest rewards share the carry state");
                    var cargo = reward!;
                    var identity = cargo.GetInstanceId();
                    Check(!cargo.TryClaim(player) && !cargo.CanProcess(), "no claiming during transfer");
                    await Frames(15);
                    if (path == "cancel")
                    {
                        tasks.TryCommand(P2TaskKind.Recall);
                        await Frames(4);
                        Check(!cargo.IsBeingCarried && cargo.CanProcess() && cargo.GlobalPosition.DistanceTo(finish) < 400
                            && tasks.TryCommand(P2TaskKind.Carry, target: cargo), "recall restores original pickup for another explicit retrieval");
                    }
                    await Until(() => !tasks.Active, 500);
                    await Frames(5);
                    Check(tasks.Stage == P2TaskStage.Completed && cargo.GetInstanceId() == identity && !cargo.IsClaimed
                        && cargo.IsInteractionAvailable(player) && cargo.GlobalPosition.DistanceTo(player.GlobalPosition) < 5
                        && cargo.Reward == original && player.Score == score, "same unclaimed reward snapshot delivered to player feet");
                    if (path == "reward")
                    {
                        await Frames(25);
                        Input.ActionPress(cargo.ActionName);
                        await Frames(3);
                        Input.ActionRelease(cargo.ActionName);
                        await Frames(5);
                        Check(original is ExperienceRewardDefinition xp && player.Score == score + xp.Amount,
                            "interaction after delivery awards the selected data amount");
                    }
                    else Check(original is IInteractiveReward && !cargo.IsClaiming,
                        "a delivered card choice stays closed until player confirmation");
                }
            }
            room.QueueFree();
            await Frames(6);
        }
        p2.FollowSpeed = speed;
        player.GlobalPosition = Vector2.Zero;
        p2.SnapToPlayer();
        await Frames(5);
    }
}
