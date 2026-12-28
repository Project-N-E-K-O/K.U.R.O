using System.Linq;
using System.Threading.Tasks;
using Godot;
using Kuros.Actors.Heroes;
using Kuros.Actors.Heroes.States;
using Kuros.Builds.Throw;
using Kuros.Controllers;
using Kuros.Items;
using Kuros.Items.World;
using Kuros.Managers;
using Kuros.Scenes;

public partial class HeldFurnitureHitProbe
{
    private async Task CheckPrinterRoll()
    {
        var origin = _player.GlobalPosition;
        var world = _player.GetParent<Node2D>();
        var interaction = _player.GetChildren().OfType<PlayerItemInteractionComponent>().Single();
        var definition = GD.Load<ItemDefinition>("res://resources/items/Furniture_D_PrinterMachineA.tres");
        var scene = WorldItemSpawner.ResolveScene(definition)!;
        var original = scene.Instantiate<RigidBodyWorldItemEntity>();
        original.Name = "OfficeDevice";
        original.Position = world.ToLocal(origin + Vector2.Right * 400);
        var trigger = original.GetChildren().OfType<EnemyDelayedSpawner>().Single();
        trigger.Name = "OtherTrigger";
        trigger.SpawnChance = 0;
        world.AddChild(original);
        await Frames(6);
        Check(trigger.TriggerArea!.GetOverlappingAreas().Any(a => a.GetParent() == _player),
            "player actually entered the printer trigger");

        // 首次必定不变形。之后只要再次掷骰，必定生成正式的变形场景。
        string animation = trigger.EnemyScene.ResourcePath;
        int animations = 0;
        Node? transforming = null;
        void Observe(Node node)
        {
            if (node is EnemyDelayedSpawner { TriggerArea: not null } next) next.SpawnChance = 100;
            if (node.SceneFilePath == animation)
            {
                transforming = node;
                animations++;
            }
        }
        async Task<RigidBodyWorldItemEntity> ThrowAndLand()
        {
            Input.ActionPress("throw");
            await Frames(2);
            Input.ActionRelease("throw");
            await Frames(18);
            var thrown = Items().Single();
            Check(thrown.InThrowFlight, "printer released by the throw animation");
            var sensor = thrown.GetChildren().OfType<EnemyDelayedSpawner>().Single().TriggerArea!;
            string last = "";
            for (int frame = 0; frame < 110; frame++)
            {
                if (IsInstanceValid(thrown))
                {
                    string now = $"flight={thrown.IsInThrowLifecycle} offset={sensor.GlobalPosition - _player.GlobalPosition} " +
                        $"overlap={sensor.GetOverlappingAreas().Any(a => a.GetParent() == _player)} decision={thrown.CurrentStack?.TransformState}";
                    if (last != now) GD.Print($"[Printer] +{frame} {now}");
                    last = now;
                }
                await Frames(1);
            }
            Check(animations == 0 && Items().Length == 1 && Items()[0].IsPickupAvailable,
                "recalled printer survives the full flight and bounce");
            return Items().Single();
        }
        async Task PickUp(RigidBodyWorldItemEntity item)
        {
            Input.ActionPress("take_up");
            await Frames(2);
            Input.ActionRelease("take_up");
            await Frames(25);
            Check(!IsInstanceValid(item) && _inventory.FurnitureSlotStack?.Item == definition
                && _player.StateMachine.CurrentState is PlayerIdleHoldingState, "printer pickup via input");
        }
        trigger.SpawnChance = 100;
        GetTree().NodeAdded += Observe;
        try
        {
            var localScope = new RoomScope2D { Bounds = new Rect2(-2000, -2000, 4000, 4000) };
            world.AddChild(localScope);
            var otherRoom = new Node2D { Position = origin, Scale = Vector2.One * .9f };
            AddChild(otherRoom);
            otherRoom.AddChild(new RoomScope2D { Bounds = localScope.Bounds });
            var neighbor = scene.Instantiate<RigidBodyWorldItemEntity>();
            neighbor.Position = Vector2.Left * 450;
            otherRoom.AddChild(neighbor);
            await Frames(16);
            Check(animations == 0 && IsInstanceValid(neighbor) && neighbor.GetChildren().OfType<EnemyDelayedSpawner>()
                .Single().TriggerArea!.GetOverlappingAreas().Any(a => a.GetParent() == _player),
                "overlapping printer in a different room does not consume its roll");
            localScope.QueueFree();
            otherRoom.QueueFree();
            await Frames(3);
            Check(animations == 0 && IsInstanceValid(original), "original printer rolled only once");
            await PickUp(original);
            Input.ActionPress("place");
            await Frames(36);
            Input.ActionRelease("place");
            await Frames(14);
            Check(animations == 0 && !_inventory.HasFurnitureItem && Items().Length == 1,
                "placed printer must not roll again");
            var placed = Items().Single();
            Check(placed.GetChildren().OfType<EnemyDelayedSpawner>().Single().TriggerArea!
                .GetOverlappingAreas().Any(a => a.GetParent() == _player), "placed printer is in detection range");
            Capture("printer-placed");
            _player.GlobalPosition = placed.GlobalPosition + Vector2.Left * 400;
            await Frames(5);
            await PickUp(placed);
            var recall = Card<ThrowRecallEffect>("B_006");
            var landed = await ThrowAndLand();
            _player.GlobalPosition = landed.GlobalPosition + Vector2.Left * 400;
            await Frames(20);
            Check(animations == 0 && IsInstanceValid(landed) && landed.ThrowCountUsed == 1,
                "approaching the landed printer must not roll again");
            await PickUp(landed);
            var transit = InventoryTransitData.CaptureFrom(_inventory);
            _inventory.ClearFurnitureSlot(_player);
            _player.GlobalPosition = origin;
            transit.RestoreTo(_inventory, _player);
            Check(interaction.TryPlaceHeldItem(), "placed the printer after inventory transit");
            await Frames(20);
            Check(animations == 0 && Items().Length == 1, "inventory transit preserves the printer decision");

            // 同一资源的另一台打印机在范围外被隔空抓起，落地后才有第一次判定机会。
            var fresh = scene.Instantiate<RigidBodyWorldItemEntity>();
            fresh.Position = world.ToLocal(origin + Vector2.Right * 1500);
            world.AddChild(fresh);
            await Frames(5);
            Check(!fresh.GetChildren().OfType<EnemyDelayedSpawner>().Single().TriggerArea!
                .GetOverlappingAreas().Any(a => a.GetParent() == _player), "second printer starts outside the trigger");
            Items().Single().QueueFree();
            await Frames(2);
            interaction.AimInteractRadius = _player.GetGlobalMousePosition().DistanceTo(fresh.GlobalPosition) + 10;
            await PickUp(fresh);
            interaction.AimInteractRadius = 0;
            var uncheckedPrinter = await ThrowAndLand();
            _player.GlobalPosition = uncheckedPrinter.GlobalPosition + Vector2.Left * 400;
            await Frames(4);
            Check(animations == 0 && !uncheckedPrinter.CanPickupByActor(_player) && !interaction.TryRequestPickup(),
                "successful roll prevents pickup during the transform delay");
            await Frames(14);
            Check(animations == 1 && !IsInstanceValid(uncheckedPrinter) && IsInstanceValid(transforming),
                "a different, previously unchecked printer transforms once after landing");
            if (DisplayServer.GetName() != "headless")
            {
                var viewport = GetViewport();
                var prior = viewport.CanvasTransform;
                viewport.CanvasTransform = new Transform2D(0, viewport.GetVisibleRect().GetCenter() - _player.GlobalPosition);
                await Frames(40);
                Capture("printer-transforming");
                viewport.CanvasTransform = prior;
            }
            _player.EffectController.RemoveEffect(recall);
        }
        finally
        {
            GetTree().NodeAdded -= Observe;
            if (IsInstanceValid(transforming)) transforming!.QueueFree();
            interaction.AimInteractRadius = 0;
            _player.GlobalPosition = origin;
        }
        await Frames(5);
    }
}
