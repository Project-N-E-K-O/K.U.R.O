using System;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using Kuros.Actors.Heroes;
using Kuros.Actors.Heroes.States;
using Kuros.Items.World;
using Kuros.Items.Pickups;
using Kuros.Scenes;
using Kuros.Systems.Inventory;

public partial class PickupGateProbe : Node2D
{
    private async Task Frames(int count)
    {
        for (int i = 0; i < count; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
    }

    private async Task Click()
    {
        Input.ActionPress("take_up");
        await Frames(2);
        Input.ActionRelease("take_up");
        await Frames(2);
    }

    private static void Check(bool ok, string message)
    {
        if (!ok) throw new InvalidOperationException(message);
    }

    private Node2D Room()
    {
        var room = new Node2D { Position = new(340, -160), Scale = Vector2.One * .85f };
        AddChild(room);
        room.AddChild(new RoomScope2D { Bounds = new Rect2(-1000, -1000, 2000, 2000) });
        return room;
    }

    private static WorldItemEntity Spawn(Node room, Vector2 position)
    {
        var item = GD.Load<PackedScene>("res://scenes/weapons/Weapon_Stab_umbrella.tscn").Instantiate<WorldItemEntity>();
        item.Position = position;
        room.AddChild(item);
        return item;
    }

    private async Task CheckCoins(Node2D room, MainCharacter player)
    {
        var chest = GD.Load<PackedScene>("res://scenes/environments/reward_chest.tscn").Instantiate<Node2D>();
        chest.Name = "OtherContainer";
        room.AddChild(chest);
        var shape = chest.GetChildren().OfType<StaticBody2D>().Single().GetChildren().OfType<CollisionShape2D>().Single();
        chest.GlobalPosition += player.GlobalPosition + Vector2.Up * 220 - shape.GlobalPosition;
        var scene = GD.Load<PackedScene>("res://resources/effects/Coin.tscn");
        int credits = 0, before = player.GetGold();
        Coin Drop(Vector2 point)
        {
            var coin = scene.Instantiate<Coin>();
            coin.Position = room.ToLocal(point);
            coin.Collected += (_, amount) => credits += amount;
            room.AddChild(coin);
            return coin;
        }
        var center = shape.GlobalPosition;
        var wall = new StaticBody2D { Position = room.ToLocal(center + Vector2.Down * 100) };
        wall.AddChild(new CollisionShape2D { Shape = new RectangleShape2D { Size = new(350, 12) } });
        room.AddChild(wall);
        var trapped = Drop(center);
        await Frames(32);
        Check(trapped.GlobalPosition.IsEqualApprox(center) && credits == 0, "coin crossed a separate wall");
        wall.QueueFree();
        await Frames(20);
        Check(credits == 1 && player.GetGold() == before + 1, "coin inside chest stayed trapped after wall removal");
        player.GlobalPosition += Vector2.Up * 55;
        var behind = Drop(center + Vector2.Up * 72);
        await Frames(35);
        Check(credits == 1 && !behind.IsCollected, "chest no longer blocks a coin behind it");
        chest.QueueFree();
        await Frames(40);
        Check(credits == 2 && player.GetGold() == before + 2, "coin credit after chest unload");
        GD.Print("PROBE Coin inside chest, separate wall, unload and single credit OK");
    }

    public override async void _Ready()
    {
        try
        {
            var room = Room();
            var player = GD.Load<PackedScene>("res://scenes/actors/characters/main_character.tscn").Instantiate<MainCharacter>();
            var interaction = player.GetChildren().OfType<PlayerItemInteractionComponent>().Single();
            var area = interaction.GetNode<Area2D>(interaction.InteractionAreaPath!);
            area.Name = "OtherSensor";
            interaction.InteractionAreaPath = interaction.GetPathTo(area);
            room.AddChild(player);
            var bar = new InventoryContainer { Name = "OtherBar", SlotCount = 3 };
            room.AddChild(bar);
            var inventory = player.InventoryComponent!;
            inventory.ReserveQuickBarSlot0ForDefaultWeapon = true;
            inventory.SetQuickBar(bar);
            player.ConnectQuickBarSignals();
            player.TrySwitchQuickBarSlot(0);
            await Frames(6);
            await CheckCoins(room, player);
            var machine = player.StateMachine;
            var pickup = interaction.PickupState!;
            pickup.SpinePickAnimation = player.IdleAnimationName;
            pickup.PickUpAnimationTotalTime = .2f;

            Check(!machine.ChangeState(pickup.Name) && !interaction.TryRequestPickup(), "empty pickup");
            await Click();
            Check(machine.CurrentState is PlayerIdleState, "empty click interrupted idle");
            Input.ActionPress("move_right");
            await Click();
            Check(machine.CurrentState is PlayerWalkState, "empty click interrupted movement");
            Input.ActionRelease("move_right");
            await Frames(5);
            var other = Spawn(Room(), player.Position);
            var item = Spawn(room, player.Position + Vector2.Right * 60);
            var attack = item.GetNode<Area2D>("AttackArea");
            attack.CollisionLayer = 1;
            item.TriggerArea.Position = Vector2.Right * 1500;
            await Frames(5);
            Check(area.OverlapsArea(attack) && area.OverlapsArea(other.TriggerArea)
                && !area.OverlapsArea(item.TriggerArea) && !interaction.TryRequestPickup(), "wrong area or room");
            interaction.AimInteractRadius = player.GetGlobalMousePosition().DistanceTo(item.GlobalPosition) + 10;
            Check(interaction.TryRequestPickup() && machine.CurrentState == pickup, "remote pickup");
            interaction.AimInteractRadius = 0;
            await Frames(20);
            Check(IsInstanceValid(item) && bar.GetStack(1) == null, "lost remote pickup permission");
            item.TriggerArea.Position = Vector2.Zero;
            await Frames(4);
            item.IsBeingCarried = true;
            Check(!interaction.TryRequestPickup(), "already carried");
            item.IsBeingCarried = false;
            await Frames(4);
            Check(area.OverlapsArea(item.TriggerArea) && WorldItemEntity.CurrentHighlightedEntity == item, "preview");
            interaction.PickupState = null;
            Check(!interaction.TryRequestPickup() && bar.GetStack(1) == null, "missing state bypassed pickup");
            interaction.PickupState = pickup;
            GD.Print("PROBE Empty, overlap and room checks OK");

            foreach (string state in new[] { "Attack", "Throw", "Hit", "Frozen" })
            {
                Check(machine.ChangeState(state) && machine.CurrentState.Name == state, "enter " + state);
                if (state == "Attack") await Click();
                Check(!interaction.TryRequestPickup() && machine.CurrentState.Name == state, "pickup during " + state);
                if (machine.CurrentState is PlayerFrozenState frozen) frozen.EndExternalHold();
                else machine.ChangeState("Idle");
            }
            await Frames(4);
            await Click();
            Check(machine.CurrentState == pickup && !interaction.TryRequestPickup(), "animated entry or repeated request");
            Check(machine.ChangeState("Hit"), "interrupt");
            await Frames(20);
            Check(IsInstanceValid(item) && bar.GetStack(1) == null, "picked up after interruption");
            machine.ChangeState("Idle");
            await Frames(4);
            GD.Print("PROBE State restrictions and interruption OK");

            var second = Spawn(room, player.Position + Vector2.Left * 90);
            await Frames(5);
            Check(interaction.TryRequestPickup() && machine.CurrentState == pickup, "start with multiple targets");
            item.Position += Vector2.Right * 700;
            await Frames(20);
            Check(IsInstanceValid(item) && IsInstanceValid(second) && bar.GetStack(1) == null, "target left");
            item.Position = player.Position;
            await Frames(5);
            Check(interaction.TryRequestPickup(), "start before unloading");
            item.QueueFree();
            await Frames(20);
            Check(IsInstanceValid(second) && bar.GetStack(1) == null, "target replaced on unload");
            var definition = second.CurrentStack!.Item;
            Check(interaction.TryRequestPickup() && bar.GetStack(1) == null, "premature pickup");
            await Frames(20);
            Check(!IsInstanceValid(second) && bar.GetStack(1)?.Item == definition, "delayed pickup");
            var last = Spawn(room, player.Position);
            await Frames(5);
            pickup.SpinePickAnimation = string.Empty;
            Check(interaction.TryRequestPickup() && machine.CurrentState == pickup, "empty animation skipped state");
            await Frames(4);
            Check(!IsInstanceValid(last) && bar.GetStack(2)?.Item == definition, "instant pickup");
            var overflow = Spawn(room, player.Position);
            await Frames(4);
            Check(area.OverlapsArea(overflow.TriggerArea) && !interaction.TryRequestPickup(), "full bar");
            GD.Print("PROBE Target lock, unload, commit and capacity OK");

            inventory.ReserveQuickBarSlot0ForDefaultWeapon = false;
            var dash = machine.GetChildren().OfType<PlayerDashState>().Single();
            Check(machine.ChangeState(dash.Name), "enter dash");
            await Frames(Mathf.CeilToInt(dash.BurstDuration * Engine.PhysicsTicksPerSecond) + 2);
            overflow.Position = player.Position;
            await Frames(3);
            await Click();
            Check(machine.CurrentState == dash && bar.GetStack(0)?.Item == definition, "dash recovery pickup");
            GD.Print("PROBE Dash recovery OK");
            await Frames(35);

            var chair = GD.Load<PackedScene>("res://scenes/items/Furniture_B_chairA.tscn").Instantiate<RigidBodyWorldItemEntity>();
            chair.Position = player.Position + Vector2.Right * 220;
            room.AddChild(chair);
            await Frames(5);
            Check(area.OverlapsArea(chair.GrabArea!) && interaction.TryRequestPickup()
                && machine.CurrentState == pickup, "nested furniture pickup area");
            await Frames(4);
            Check(inventory.HasFurnitureItem && machine.CurrentState is PlayerIdleHoldingState, "furniture holding");
            GD.Print("PROBE Furniture OK");
            GD.Print("PROBE PASS");
            GetTree().Quit();
        }
        catch (Exception error)
        {
            GD.Print($"PROBE FAIL {error}");
            GetTree().Quit(1);
        }
    }
}
