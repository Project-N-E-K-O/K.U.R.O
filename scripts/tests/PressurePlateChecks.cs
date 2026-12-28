using Godot;
using Kuros.Companions;
using Kuros.Environments;
using Kuros.Items.World;
using System.Linq;
using System.Threading.Tasks;

public partial class PitChallengeProbe
{
    private void CheckPlateGauge(int lit, int count)
    {
        var gauge = ChestGauge;
        bool full = lit == count;
        Check(gauge.Visible && gauge.Access == Trial.Chest.AccessPolicy
            && Mathf.IsEqualApprox(gauge.Progress, (float)lit / count) && gauge.ShowsOpenLock == full
            && gauge.Accent == (full ? new Color("57baff") : new Color("ff7362")),
            $"plate gauge shows {lit}/{count} with the matching lock and color");
    }

    private async Task CheckPlates()
    {
        var lobby = (PressurePlateRoom)Trial.Room;
        var chairs = lobby.GetChildren().OfType<RigidBodyWorldItemEntity>().ToArray();
        Check(lobby.SceneFilePath == "res://scenes/newlevels/B_challenge_03.tscn"
            && lobby.Footprint == new Vector2I(2, 1) && lobby.Scope == Trial.Scope && lobby.PlateCount == 2 && lobby.LitCount == 0
            && chairs.Length == 8 && chairs.All(c => c.CanRidePlatform && c.ItemDefinition!.IsFurniture)
            && lobby.GetChildren().OfType<Kuros.Effects.SpikeB>().Count(s => !s.Permanent) == 6,
            "lobby starts with two empty plates, eight pieces of furniture and six cycling spike grids");
        CheckPlateScenes(lobby);
        await Views("plates");
        Check(!ChestGauge.Visible, "plate gauge stays hidden before first contact");
        var nw = lobby.Plates.MinBy(p => p.GlobalPosition.Y)!;
        await CheckPlateGaugeExpiry(nw, chairs[0]);
        var visual = nw.Visual!;
        var savedPerspective = visual.Perspective;
        visual.Perspective = 0;
        var face = visual.ProjectedSize;
        Check(face.X > 0 && Mathf.IsEqualApprox(face.X, face.Y), "zero perspective gives a circular plate");
        visual.Perspective = .5f;
        Check(visual.ProjectedSize.IsEqualApprox(new Vector2(face.X, face.X / 2)),
            "half perspective halves height without changing width");
        visual.Perspective = savedPerspective;
        if (Rendered)
        {
            _preview.Overview.ButtonPressed = true;
            Player.GlobalPosition = nw.GlobalPosition;
            await Frames(35);
            Check(nw.Lit && lobby.LitCount == 1, "only the occupied plate lights up");
            CheckPlateGauge(1, 2);
            Save("plates-pressed");
            var idle = lobby.Plates.Single(p => p != nw);
            var edge = idle.ToGlobal(new Vector2(0, 160));
            var outside = nw.ToGlobal(new Vector2(0, 221));
            nw.Visual!.Perspective = 0;
            idle.Visual!.Perspective = .6f;
            await Frames(5);
            Check(!nw.ContainsFoot(outside) && idle.ContainsFoot(edge) && nw.Lit && !idle.Lit,
                "perspective changes leave both pressure areas intact");
            Save("plates-perspective");
            chairs[0].GlobalPosition += idle.GlobalPosition - chairs[0].PlatformGroundPosition;
            await Frames(8);
            CheckPlateGauge(2, 2);
            Save("plates-full");
            chairs[0].QueueFree();
            await Frames(5);
            CheckPlateGauge(1, 2);
            await PreviewPlateMorph(idle);
            await CheckPlateLayouts();
            // 全景开关在切房时保留，截图后恢复常规视野，避免影响下个房型的相机检查。
            _preview.Overview.ButtonPressed = false;
            await Frames(3);
            return;
        }
        var se = lobby.Plates.MaxBy(p => p.GlobalPosition.Y)!;
        CheckPlateArea(nw, se);
        var start = Player.GlobalPosition;
        Check(Trial.Companion.Tasks!.TryCommand(P2TaskKind.HoldPosition, nw.GlobalPosition),
            "Yui accepts lobby guard order");
        await Until(() => nw.Lit, 520);
        await Frames(25);
        Check(visual.Morph == 1 && se.Visual!.Morph == 0, "only the occupied marker converges");
        CheckPlateGauge(1, 2);
        Check(!lobby.Chest.TryUnlockAndOpen(Player), "one occupied lobby plate cannot open chest");
        await CarryLobbyChair(lobby, se, start.Y);
        await Run("move_left", () => Player.GlobalPosition.X <= start.X + 470, 300);
        Check(lobby.AllLit && se.Lit && nw.Lit, "lobby chair and Yui hold both plates after player leaves");
        CheckPlateGauge(2, 2);
        await Run("move_forward", () => Player.GlobalPosition.Y <= lobby.Chest.GlobalPosition.Y + 160, 160);
        await Run("move_left", () => lobby.Chest.CanInteract(Player));
        await Open();
        Check(!ChestGauge.Visible, "opening the chest hides the plate gauge");
        GetChildren().OfType<RigidBodyWorldItemEntity>().Single(c => c.ItemDefinition!.IsFurniture).QueueFree();
        await Frames(5);
        Check(!se.Lit && lobby.Chest.IsOpened, "lobby plate releases after payout");
        await Reset();
        Check(Trial.Room is PressurePlateRoom { PlateCount: 2, LitCount: 0 }, "lobby reset clears both plates");
        await CheckPlateLayouts();

        // 旧四踏板场景只在回归测试中装载，不占用试玩菜单。
        var option = _preview.Rooms.Single(o => o.Kind == Kuros.Tests.ChallengeRoomPreview.Kind.Plates);
        var original = option.RoomScene;
        var scopePath = option.ScopePath;
        try
        {
            option.ScopePath = new NodePath("Scope");
            option.RoomScene = GD.Load<PackedScene>("res://scenes/newlevels/C_challenge_plates.tscn");
            await Reset();
            await CheckFourPlates();
        }
        finally { option.RoomScene = original; option.ScopePath = scopePath; }
    }

    private async Task CheckPlateGaugeExpiry(PressurePlate plate, RigidBodyWorldItemEntity chair)
    {
        var start = chair.GlobalPosition;
        chair.GlobalPosition += plate.GlobalPosition - chair.PlatformGroundPosition;
        await Frames(5);
        CheckPlateGauge(1, 2);
        chair.GlobalPosition = start;
        await Frames(30);
        CheckPlateGauge(0, 2);
        Save("plates-released");
        chair.GlobalPosition += plate.GlobalPosition - chair.PlatformGroundPosition;
        await Frames(42);
        CheckPlateGauge(1, 2);
        chair.GlobalPosition = start;
        await Frames(51);
        CheckPlateGauge(0, 2);
        await Frames(16);
        Check(!ChestGauge.Visible, "one second after last release the plate gauge disappears");
        Save("plates-expired");
    }

    private async Task PreviewPlateMorph(PressurePlate plate)
    {
        // 把同一踏面的连续阶段并排显示，避免玩家遮挡中心图案。
        var layer = new CanvasLayer { Layer = 120 };
        AddChild(layer);
        var size = GetViewport().GetVisibleRect().Size;
        var samples = new PressurePlateVisual[4];
        var scene = GD.Load<PackedScene>(plate.SceneFilePath);
        for (int i = 0; i < samples.Length; i++)
        {
            var sample = scene.Instantiate<PressurePlate>();
            layer.AddChild(sample);
            sample.Position = new Vector2(size.X * (i + .5f) / 4, size.Y / 2);
            samples[i] = sample.Visual!;
            sample.Scale = Vector2.One * (size.X * .19f / samples[i].Diameter);
        }
        samples[3].ShowState(true);
        await Frames(30);
        samples[2].ShowState(true);
        await Frames(5);
        samples[1].ShowState(true);
        await Frames(5);
        Check(samples[0].Morph == 0 && samples[1].Morph > 0 && samples[1].Morph < samples[2].Morph
            && samples[2].Morph < 1 && samples[3].Morph == 1, "plate marker advances through distinct stages");
        Save("plates-morph");
        float before = samples[2].Morph;
        samples[2].ShowState(false);
        await Frames(3);
        Check(samples[2].Morph > 0 && samples[2].Morph < before, "interrupted marker reverses from current shape");
        samples[2].ShowState(true);
        samples[3].ShowState(false);
        await Frames(32);
        Check(samples[2].Morph == 1 && samples[3].Morph == 0 && !samples[3].IsProcessing(),
            "repress and release settle independently");
        layer.QueueFree();
    }

    private void CheckPlateArea(PressurePlate plate, PressurePlate other)
    {
        var area = plate.GetChildren().OfType<Area2D>().SingleOrDefault();
        Check(area != null, "plate exposes an independent detection area");
        var shape = area!.GetChildren().OfType<CollisionShape2D>().Single();
        var visual = plate.Visual!.GlobalTransform;
        var transform = area.Transform;
        var original = shape.Shape;
        Check(plate.ContainsFoot(plate.ToGlobal(new(263, 0))) && plate.ContainsFoot(plate.ToGlobal(new(0, 219)))
            && !plate.ContainsFoot(plate.ToGlobal(new(265, 0))) && !plate.ContainsFoot(plate.ToGlobal(new(0, 221))),
            "current lobby plate uses a 264 by 220 contact radius");
        area.Scale = new Vector2(1.5f, 1);
        shape.Shape = new CircleShape2D { Radius = 170 };
        Check(plate.ContainsFoot(plate.ToGlobal(new(254, 0))) && plate.ContainsFoot(plate.ToGlobal(new(0, 169)))
            && !plate.ContainsFoot(plate.ToGlobal(new(256, 0))) && !plate.ContainsFoot(plate.ToGlobal(new(0, 171)))
            && !plate.ContainsFoot(plate.ToGlobal(new(220, 130))), "original ellipse remains configurable");
        area.Name = "OffsetSensor";
        area.Transform = new Transform2D(.4f, new Vector2(480, 60)).ScaledLocal(new Vector2(2, 1));
        shape.Shape = new RectangleShape2D { Size = new Vector2(100, 80) };
        Check(!plate.ContainsFoot(plate.GlobalPosition) && plate.ContainsFoot(area.ToGlobal(new(49, 39)))
            && !plate.ContainsFoot(area.ToGlobal(new(51, 0))) && plate.Visual.GlobalTransform == visual
            && other.ContainsFoot(other.GlobalPosition), "renamed and transformed rectangle only changes its plate footprint");
        shape.Disabled = true;
        Check(!plate.ContainsFoot(area.GlobalPosition), "disabled plate shape cannot apply pressure");
        shape.Disabled = false;
        shape.Shape = original;
        area.Transform = transform;
    }

    private void CheckPlateScenes(PressurePlateRoom room)
    {
        Check(room.Plates.All(p => p.SceneFilePath == "res://scenes/environments/pressure_plate.tscn"
            && p.FindChildren("*", "StaticBody2D", true, false).Count == 0),
            "plates are reusable scene instances without blocking bodies");
    }

    private async Task CheckFourPlates()
    {
        var room = (PressurePlateRoom)Trial.Room;
        Check(room.Footprint == Vector2I.One && room.Scope == Trial.Scope && room.Chest == Trial.Chest
            && room.PlateCount == 4 && room.LitCount == 0 && !room.AllLit
            && room.Chest.AccessPolicy is PressurePlateChestAccess { CompanionWindow: null },
            "four unlit plates share the trial scope and a locked chest");

        CheckPlateScenes(room);
        var ordered = room.Plates.OrderBy(p => p.GlobalPosition.Y).ThenBy(p => p.GlobalPosition.X).ToArray();
        var (nw, ne, sw, se) = (ordered[0], ordered[1], ordered[2], ordered[3]);
        Check(Trial.Companion.Tasks!.TryCommand(P2TaskKind.HoldPosition, Trial.Companion.GlobalPosition),
            "Yui stays clear for the solo route");
        await Run("move_left", () => Player.GlobalPosition.X <= sw.GlobalPosition.X, 260);
        Check(sw.Lit && room.LitCount == 1, "player presses the southwest plate");
        await Run("move_forward", () => Player.GlobalPosition.Y <= nw.GlobalPosition.Y, 260);
        Check(!sw.Lit && nw.Lit && room.LitCount == 1, "leaving the last contact releases the southwest plate");
        await Run("move_right", () => Player.GlobalPosition.X >= ne.GlobalPosition.X, 460);
        Check(!sw.Lit && !nw.Lit && ne.Lit && !se.Lit && room.LitCount == 1
            && !room.Chest.TryUnlockAndOpen(Player), "walking across plates cannot accumulate progress");
        await Run("move_back", () => Player.GlobalPosition.Y >= se.GlobalPosition.Y, 260);
        Check(se.Lit && room.LitCount == 1 && !room.AllLit, "visiting all corners alone cannot unlock");
        var chairs = room.GetChildren().OfType<RigidBodyWorldItemEntity>()
            .OrderBy(c => c.GlobalPosition.DistanceSquaredTo(se.GlobalPosition)).ToArray();
        Check(chairs.Length == 5 && chairs.All(c => c.ItemDefinition!.IsFurniture && c.CanRidePlatform),
            "five grounded pieces of furniture");
        Player.GlobalPosition = chairs[0].PlatformGroundPosition + Vector2.Left * 180;
        await Frames(8);
        await Tap("take_up");
        await Until(() => Player.InventoryComponent!.HasFurnitureItem, 90);
        await Frames(35);
        Player.GlobalPosition = se.GlobalPosition;
        await Frames(5);
        Input.ActionPress("place");
        try { await Until(() => !Player.InventoryComponent!.HasFurnitureItem, 90); }
        finally { Input.ActionRelease("place"); }
        await Frames(40);
        Player.GlobalPosition = room.ToGlobal(new Vector2(0, 1220));
        await Frames(5);
        Check(se.Lit && room.LitCount == 1, "placed chair keeps pressure after player leaves");
        // 探针是当前场景，动态物品生成在探针下，需在换房前清理。
        var placed = GetChildren().OfType<RigidBodyWorldItemEntity>().Single(c => c.ItemDefinition!.IsFurniture);
        for (int i = 0; i < 3; i++)
            chairs[i + 1].GlobalPosition += ordered[i].GlobalPosition - chairs[i + 1].PlatformGroundPosition;
        await Frames(6);
        Check(room.AllLit, "four grounded chairs enable the chest");
        CheckPlateGauge(4, 4);
        chairs[1].QueueFree();
        await Frames(5);
        CheckPlateGauge(3, 4);
        Check(!nw.Lit && room.LitCount == 3 && !room.Chest.TryUnlockAndOpen(Player)
            && room.Chest.AccessPolicy!.CompanionWindow == null, "last contact removed closes both opening routes");
        chairs[4].GlobalPosition += nw.GlobalPosition - chairs[4].PlatformGroundPosition;
        await Frames(5);
        var target = room.Chest.GetChildren().OfType<CompanionChestTarget>().Single();
        Check(se.Lit && room.AllLit && room.Chest.AccessPolicy!.CanUnlock(Player)
            && !Trial.Companion.Tasks!.TryCommand(target.Kind, target: target),
            "fourth plate enables opening but does not grant the cracking skill");

        var host = new Node2D { Name = "Annex", Position = new(15800, 4100), Rotation = .37f };
        var copy = GD.Load<PackedScene>(room.SceneFilePath).Instantiate<PressurePlateRoom>();
        copy.Name = "SecondHall";
        copy.Plates[0].Name = "OffsetPlate";
        copy.Plates[0].Position += new Vector2(320, 120);
        host.AddChild(copy);
        AddChild(host);
        var start = Player.GlobalPosition;
        Player.GlobalPosition = copy.Plates[0].GlobalPosition;
        await Frames(5);
        Check(copy.LitCount == 1 && copy.Plates[0].Lit && room.AllLit && !room.Chest.TryUnlockAndOpen(Player),
            "renamed plate follows its transformed room and cross-room opening fails");
        Check(!ChestGauge.Visible && copy.FindChildren("*", "", true, false)
            .OfType<Kuros.UI.TimedChestIndicator>().Single().Visible, "only the occupied room presents a plate gauge");
        Player.GlobalPosition = start;
        var original = room.Plates[0];
        room.Plates[0] = copy.Plates[0];
        Check(!room.AllLit && !room.Chest.TryUnlockAndOpen(Player), "borrowing a lit plate cannot satisfy this room");
        room.Plates[0] = original;
        host.QueueFree();
        await Frames(5);
        Check(!IsInstanceValid(copy) && room.AllLit, "unloading the second room preserves the first");
        await Run("move_forward", () => room.Chest.CanInteract(Player), 160);
        await Open();
        chairs[4].QueueFree();
        await Frames(5);
        Check(!nw.Lit && room.Chest.IsOpened, "plates still release after payout");
        placed.QueueFree();

        _preview.Cracking.ButtonPressed = true;
        await Frames(10);
        room = (PressurePlateRoom)Trial.Room;
        var tasks = Trial.Companion.Tasks!;
        target = room.Chest.GetChildren().OfType<CompanionChestTarget>().Single();
        Check(room.LitCount == 0 && !tasks.TryCommand(target.Kind, target: target),
            "fresh plate room rejects premature delegation even with cracking");
        var near = room.Plates.OrderBy(p => p.GlobalPosition.DistanceSquaredTo(Trial.Companion.GlobalPosition)).First();
        Check(tasks.TryCommand(P2TaskKind.HoldPosition, near.GlobalPosition), "send Yui to an unlit plate");
        await Until(() => near.Lit, 440);
        Check(room.LitCount == 1 && !room.AllLit, "companion foot presses a plate");
        Check(tasks.TryCommand(P2TaskKind.HoldPosition, Player.GlobalPosition), "recall Yui from plate");
        await Until(() => !near.Lit, 180);
        foreach (var (plate, chair) in room.Plates.Zip(room.GetChildren().OfType<RigidBodyWorldItemEntity>()))
            chair.GlobalPosition += plate.GlobalPosition - chair.PlatformGroundPosition;
        await Frames(6);
        Check(room.AllLit && tasks.TryCommand(target.Kind, target: target),
            "cracking enables Yui to open the fully lit chest");
        await Until(() => room.Chest.IsOpened, 520);
        _preview.Cracking.ButtonPressed = false;
        await Frames(10);
        Check(!IsInstanceValid(room) && Trial.Room is PressurePlateRoom { LitCount: 0 } && !Trial.Chest.IsUnlocked,
            "replacing the trial clears all pressure and companion orders");
    }
}
