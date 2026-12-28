using Godot;
using Kuros.Companions;
using Kuros.Environments;
using Kuros.Items.World;
using System.Linq;
using System.Threading.Tasks;
using RoomKind = Kuros.Tests.ChallengeRoomPreview.Kind;
using Port = Kuros.Environments.TransBeltMachine.PortMode;

public partial class PitChallengeProbe
{
    // 快速换向和吞入中补灯需要短周期，单独在这些测试的试玩实例设置。避光用例读取关卡原值。
    private static void ConfigureFastOutlets(LuggageRoom room, int count)
    {
        room.Set(LuggageRoom.PropertyName.MaxLamps, count);
        room.LeftPort.IntervalSeconds = room.RightPort.IntervalSeconds = .22;
    }

    private async Task CheckLuggage()
    {
        var room = (LuggageRoom)Trial.Room;
        ConfigureFastOutlets(room, 1);
        var plate = room.Plates.Single();
        var belts = room.FindChildren("*", "", true, false).OfType<TransBelt>().ToArray();
        bool Moving(int direction) => belts.Length == 2 && belts.All(b => b.ControlSource == plate
            && b.Scale.IsEqualApprox(Vector2.One) && b.Motion.X * direction > 0);
        int Lights() => Trial.FindChildren("*", "", true, false).OfType<BeltSearchlight>().Count();
        RigidBodyWorldItemEntity? Lamp() => room.Lamps.SingleOrDefault().Item;
        bool Active() => Lamp() is { } lamp && IsInstanceValid(lamp) && lamp.CanRidePlatform;
        float X() => room.ToLocal(Lamp()!.GlobalPosition).X;
        Check(Trial.Companion.Tasks!.TryCommand(P2TaskKind.HoldPosition, Trial.Companion.GlobalPosition),
            "Yui stays away from the plate for the player and furniture tests");
        await Frames(25);
        Check(room.Footprint == Vector2I.One && room.Scope == Trial.Scope && !room.AllLit
            && !Trial.Chest.AllowCompanionOpen && !Trial.Chest.TryUnlockAndOpen(Player)
            && Trial.Chest.AccessPolicy is PressurePlateChestAccess && !room.OpenPit,
            "single lobby room starts locked, without an open pit");
        Check(Moving(-1) && room.LeftPort.RunningMode == Port.Intake && room.RightPort.RunningMode == Port.Dispense
            && Active() && X() > 0 && Lights() == 1, "released plate sends one lamp from the right outlet to the left");
        var first = Lamp()!;
        var before = X();
        await Views("luggage");
        Check(first == Lamp() && X() < before && !first.CanPickupByActor(Player), "security lamp rides the conveyor and cannot be picked up");
        var start = Player.GlobalPosition;
        Player.GlobalPosition = plate.GlobalPosition;
        await Frames(4);
        before = X();
        await Frames(12);
        Check(plate.Lit && room.AllLit && Moving(1) && room.LeftPort.RunningMode == Port.Dispense
            && room.RightPort.RunningMode == Port.Intake && first == Lamp() && X() > before
            && Lights() == 1 && !Trial.Chest.IsOpened, "player reverses the same lamp and both ports, with no extra spawn or payout");
        Player.GlobalPosition = start;
        await Frames(6);
        Check(!room.AllLit && Moving(-1) && !Trial.Chest.AccessPolicy!.CanUnlock(Player), "release restores both belts and revokes access");
        await Until(() => Active() && X() < -485, 360);
        int hp = Player.CurrentHealth;
        Player.GlobalPosition = room.ToGlobal(new Vector2(-575, 660));
        await Frames(3);
        Check(!Fall.IsFalling && !room.OpenPit, "the opening strokes precede the fall instead of an instant hole");
        var region = room.Passage;
        bool Hazard() => FallPhysics.Query(region.GetWorld2D(), region.GlobalPosition).Hazard == region;
        Check(region.IsOpening && !Hazard(), "the outlined floor remains solid");
        Save("trapdoor-1");
        await Until(() => region.Progress >= .32f, 20);
        Save("trapdoor-2");
        await Until(() => region.Progress >= .64f, 20);
        Check(!Hazard() && !Fall.IsFalling, "joined ink line is still safe");
        Save("trapdoor-3");
        await Until(() => region.Progress >= .78f, 20);
        Check(!Hazard() && !Fall.IsFalling, "the widening band is still safe");
        Save("trapdoor-4");
        await Until(() => Fall.IsFalling, 45);
        Check(room.OpenPit && region.Progress == 1 && Hazard(), "red cone opens the passage and causes a real fall");
        var fallStart = Engine.GetPhysicsFrames();
        var visual = GetTree().CurrentScene.GetChildren().OfType<Node2D>()
            .Single(node => node.SceneFilePath == Fall.FallEffectScene!.ResourcePath);
        var playback = visual.GetChildren().OfType<AnimationPlayer>()
            .Single(player => player.CurrentAnimation == Fall.FallAnimationName);
        double clipSeconds = playback.CurrentAnimationLength;
        Check(Mathf.IsEqualApprox(playback.GetPlayingSpeed(), 1f),
            $"fall plays at native speed (actual {playback.GetPlayingSpeed():0.###}x, clip {clipSeconds:0.##} s)");
        Save("trapdoor-5");
        await Frames(10);
        Save("luggage-fall");
        // 原速坠落期间传送带仍在运行，在新灯出货时检查方向。
        await Until(() => Active() && Lamp() != first);
        Check(!IsInstanceValid(first) && Lights() == 1 && X() > 0, "left machine finishes intake before right machine reissues");
        await Until(() => playback.CurrentAnimationPosition >= clipSeconds - .1, 200);
        Check(Fall.IsFalling && room.OpenPit && Player.CurrentHealth == hp,
            "the pit stays open and no damage is applied during the fall");
        var markers = region.FallbackMarkerPaths.Select(path => region.GetNode<Node2D>(path)).ToArray();
        await Until(() => !Fall.IsFalling && !Fall.Completing && !room.OpenPit);
        var elapsed = Engine.GetPhysicsFrames() - fallStart;
        Check(Mathf.Abs(elapsed - clipSeconds * Engine.PhysicsTicksPerSecond) <= 2,
            $"player returns and pit closes at the end of the clip ({elapsed} physics ticks)");
        int damage = Mathf.CeilToInt(Player.MaxHealth / 10f);
        Check(Player.CurrentHealth == hp - damage && markers.Any(m => m.GlobalPosition.DistanceTo(Player.GlobalPosition) < 15)
            && !Hazard() && !Trial.Chest.IsUnlocked, $"return to the left costs 10% of max HP ({hp} -> {Player.CurrentHealth})");
        Check(region.Progress > 0 && !region.IsOpening, "collision is disabled before retraction");
        await Until(() => region.IsClosed, 45);
        Check(!Hazard() && region.Progress == 0 && Player.CurrentHealth == hp - damage,
            "closed floor is clear after retraction without a second damage tick");
        var cart = room.GetChildren().OfType<RigidBodyWorldItemEntity>().Single();
        // 回岸时 Yui 可能正站在车前。用现有驻守指令让出搬车通道。
        var waitPoint = start + Vector2.Right * 300;
        Check(Trial.Companion.Tasks!.TryCommand(P2TaskKind.HoldPosition, waitPoint),
            "player can still issue a normal command after recovery");
        await Until(() => Trial.Companion.GlobalPosition.DistanceTo(waitPoint) < 160);
        var cartFoot = cart.PlatformGroundPosition;
        await MoveAcrossLobby(cartFoot.X);
        await Run("move_forward", () => Player.GlobalPosition.Y <= cartFoot.Y + 230);
        await Frames(6);
        await Tap("take_up");
        await Until(() => Player.InventoryComponent!.HasFurnitureItem, 90);
        await Frames(35);
        Check(!IsInstanceValid(cart) && !room.AllLit, "player picks up the luggage cart while plate is clear");
        // 车宽 500。站在踏板左侧朝右放下，给车身留出空间。
        await MoveAlongLobby(plate.GlobalPosition.Y + 40);
        await MoveAcrossLobby(plate.GlobalPosition.X - 310);
        Input.ActionPress("place");
        try { await Until(() => !Player.InventoryComponent!.HasFurnitureItem, 90); }
        finally { Input.ActionRelease("place"); }
        await Frames(40);
        await MoveAlongLobby(start.Y);
        var placed = GetChildren().OfType<RigidBodyWorldItemEntity>().Single(c => c.ItemDefinition!.IsFurniture);
        Check(plate.ContainsFoot(placed.PlatformGroundPosition) && !plate.ContainsFoot(Player.GlobalPosition)
            && !plate.ContainsFoot(Trial.Companion.GlobalPosition),
            $"only placed luggage is on plate (cart {placed.PlatformGroundPosition}, Yui {Trial.Companion.GlobalPosition})");
        Check(room.AllLit && Moving(1) && Trial.Chest.AccessPolicy!.CanUnlock(Player), "grounded luggage alone enables access");
        await CrossPassage(false);
        Check(Trial.Chest.CanInteract(Player), "player can open while luggage holds plate");
        await Open();
        await Frames(25);
        Check(!room.OpenPit && Lights() == 0 && !room.LeftPort.Running && !room.RightPort.Running, "payout retires the lamp and machines");
        Check(Trial.Companion.ActiveRoamExclusions.Count == 0 && Trial.Companion.TryPlanRoam(region.GlobalPosition, out _),
            "payout releases the passage for autonomous movement");
        placed.QueueFree();
        await Frames(3);
        Check(!room.AllLit && Moving(-1) && Trial.Chest.IsOpened, "plate still controls the belt after payout");

        await Reset();
        room = (LuggageRoom)Trial.Room;
        ConfigureFastOutlets(room, 1);
        plate = room.Plates.Single();
        Check(Trial.Companion.Tasks!.TryCommand(P2TaskKind.HoldPosition, plate.GlobalPosition), "Yui accepts ordinary hold-position command");
        await Until(() => room.AllLit);
        await Until(() => Active() && X() < -500, 360);
        Save("luggage-play");
        await CrossPassage(true);
        room.MaxLamps = 3;
        await Until(() => room.Lamps.Count == 3 && room.Lamps.All(lamp => IsInstanceValid(lamp.Item) && lamp.Item.CanRidePlatform));
        Check(Lights() == 3 && Trial.Chest.CanInteract(Player), "raising the shared cap fills three slots without affecting chest access");
        await Open();
        await Frames(25);
        Check(Lights() == 0 && room.Lamps.Count == 0 && !room.LeftPort.Running && !room.RightPort.Running,
            "payout retires every lamp and stops both outlets");
        await Reset();
        room = (LuggageRoom)Trial.Room;
        ConfigureFastOutlets(room, 1);
        room.HoldOpenSeconds = .6f;
        plate = room.Plates.Single();
        Check(Trial.Companion.Tasks!.TryCommand(P2TaskKind.HoldPosition, Trial.Companion.GlobalPosition),
            "keep the switch clear until intake starts");
        await Until(Active);
        var incoming = Lamp()!;
        await Until(() => !incoming.CanRidePlatform);
        Player.GlobalPosition = plate.GlobalPosition;
        await Frames(15);
        Check(room.AllLit && IsInstanceValid(incoming) && !room.Lamps.Single().Scanner!.Visible && Lights() == 1,
            "switch during intake keeps the scanner dark and does not duplicate it");
        await Until(Active);
        Check(!IsInstanceValid(incoming) && X() < 0 && Lights() == 1, "only the newly selected outlet reissues the lamp");
        var pit = room.Passage;
        int retreatHp = Player.CurrentHealth;
        float leftEdge = -pit.PitSize.X / 2;
        // 取左机刚出灯时光束内部的起跑点。贴住坑边的位置在光束之外。
        var beam = room.Lamps.Single().Scanner!;
        await Frames(1); // 出货后的首个物理帧才生成光束裁剪结果。
        var source = pit.ToLocal(beam.Beam.GlobalPosition);
        float reach = beam.HalfWidth * -source.Y / beam.Reach;
        Player.GlobalPosition = pit.ToGlobal(new(source.X - reach * .82f, 0));
        Check(beam.Illuminates(Player.GlobalPosition) && pit.ContainsPoint(Player.GlobalPosition),
            $"the retreat starts inside the moving beam and the pit (beam {source}, player {Player.GlobalPosition})");
        await Until(() => pit.IsOpening, 5);
        // 判定脚底越过坑沿和退至坑外 20 的时刻，两个时刻都必须在地板铺满前。
        bool clearOfEdge = false;
        var retreatStart = Engine.GetPhysicsFrames();
        await Run("move_left", () =>
        {
            float x = pit.ToLocal(PlatformCarryPhysics.CharacterGroundPosition(Player)).X;
            if (x < leftEdge && Engine.GetPhysicsFrames() - retreatStart <= 18) clearOfEdge = true;
            return !pit.IsOpening || x < leftEdge - 20;
        });
        Check(clearOfEdge && pit.IsOpening && !Fall.IsFalling, "player can retreat off the pit during the opening strokes");
        await Until(() => pit.IsOpen, 30);
        int holdTicks = Mathf.RoundToInt(room.HoldOpenSeconds * Engine.PhysicsTicksPerSecond);
        await Frames(holdTicks - 1);
        Check(pit.IsOpen && FallPhysics.Query(pit.GetWorld2D(), pit.GlobalPosition).Hazard == pit,
            "after a retreat the fully opened floor stays dangerous for the configured hold");
        Save("luggage-hold");
        await Frames();
        Check(!pit.IsOpen && FallPhysics.Query(pit.GetWorld2D(), pit.GlobalPosition).Hazard == null && !pit.IsOpening,
            "closing removes the hazard before the ink retracts");
        await Frames(4);
        Check(pit.Progress is > 0 and < 1, $"retraction is animated after retreat (progress {pit.Progress:0.00})");
        Save("luggage-closing");
        await Until(() => pit.IsClosed, 30);
        Check(!Fall.IsFalling && Player.CurrentHealth == retreatHp && pit.ToLocal(Player.GlobalPosition).X < leftEdge
            && pit.ToLocal(Player.GlobalPosition).X > leftEdge - 400, "leaving the pit avoids damage and forced recovery");
        await Until(Active);
        var last = Lamp()!;
        await SwitchTo(RoomKind.SingleLever);
        Check(!IsInstanceValid(room) && !IsInstanceValid(last) && Lights() == 0, "switching preview releases the in-flight lamp");
        await CheckLuggageCompanion();
        await CheckMultipleLamps();
        await CheckTrapdoorInstances();

        async Task CrossPassage(bool waitFullCycle)
        {
            await Run("move_forward", () => Player.GlobalPosition.Y < room.Passage.GlobalPosition.Y + 70);
            await Until(() => Active() && X() > -240 && X() < 0, 360);
            await Run("move_right", () => Player.GlobalPosition.X >= room.Shield.GlobalPosition.X - 25, 200);
            Check(!Fall.IsFalling && room.AllLit && !Trial.Chest.IsUnlocked, "run from entrance to the shaded middle");
            if (waitFullCycle)
            {
                var current = Lamp();
                await Until(() => Active() && Lamp() != current && X() > -100 && X() < 0, 360);
                Check(!room.OpenPit && !Fall.IsFalling && !room.Lamps.Single().Scanner!.Illuminates(Player.GlobalPosition)
                    && Lights() == 1 && !IsInstanceValid(current), "central partition protects player across a full cycle");
                Save("luggage-shield");
            }
            await Until(() => Active() && X() < -600, 360);
            await Run("move_right", () => Player.GlobalPosition.X >= Trial.Chest.GlobalPosition.X - 95, 180);
            await Frames(3);
            Check(!Fall.IsFalling && room.AllLit && Trial.Chest.CanInteract(Player), "walk through the exit gap and reach the chest");
        }
    }

    private async Task CheckLuggageCompanion()
    {
        await SwitchTo(RoomKind.Luggage);
        var room = (LuggageRoom)Trial.Room;
        var pit = room.Passage;
        var yui = Trial.Companion;
        var target = pit.ToGlobal(new Vector2(pit.ToLocal(room.RightPort.SpawnPoint!.GlobalPosition).X, 0));
        var sweep = yui.ActiveRoamExclusions.Single();
        Check(sweep.Scope == Trial.Scope && sweep.Contains(target) && !yui.TryPlanRoam(target, out _)
            && yui.TryPlanRoam(Trial.Chest.GlobalPosition, out var route) && route.Length > 1,
            "Yui rejects a patrol target in the passage and finds a detour to the far bank");
        var start = Player.GlobalPosition;
        Player.GlobalPosition = Trial.Chest.GlobalPosition;
        bool crossed = false;
        for (int i = 0; i < 300 && pit.ToLocal(yui.GlobalPosition).X < pit.PitSize.X / 2; i++)
        {
            await Frames();
            crossed |= pit.ContainsPoint(PlatformCarryPhysics.CharacterGroundPosition(yui));
        }
        Check(!crossed && pit.IsClosed && pit.ToLocal(yui.GlobalPosition).X >= pit.PitSize.X / 2,
            "automatic follow reaches the far bank without entering the lamp lane");

        Player.GlobalPosition = start;
        int hp = Player.CurrentHealth;
        var tasks = yui.Tasks!;
        Check(tasks.TryCommand(P2TaskKind.HoldPosition, target), "an explicit guard order can enter the lamp lane");
        long order = tasks.TaskId;
        await Until(() => pit.IsOpening, 480);
        Check(!pit.ContainsPoint(PlatformCarryPhysics.CharacterGroundPosition(Player))
            && room.Lamps.Any(l => l.Scanner?.Illuminates(PlatformCarryPhysics.CharacterGroundPosition(yui)) == true),
            "Yui alone triggers the floor using a real moving beam");
        await Until(() => pit.IsOpen, 40);
        await Frames();
        Save("luggage-yui");
        await Until(() => pit.IsClosed, 120);
        Check(tasks.Active && tasks.TaskId == order && tasks.Stage == P2TaskStage.Holding
            && !Fall.IsFalling && Player.CurrentHealth == hp, "Yui keeps her order and a player on shore takes no damage");
        tasks.Cancel();
        await Until(() => !sweep.Contains(yui.GlobalPosition), 120);
        Check(!tasks.Active, "Yui autonomously leaves the danger area after cancellation");
        await SwitchTo(RoomKind.SingleLever);
        Check(!IsInstanceValid(sweep) && Trial.Companion.ActiveRoamExclusions.Count == 0,
            "switching rooms removes the luggage sweep");
    }

    private async Task CheckMultipleLamps()
    {
        await SwitchTo(RoomKind.Luggage);
        var room = (LuggageRoom)Trial.Room;
        ConfigureFastOutlets(room, 2);
        var plate = room.Plates.Single();
        var pit = room.Passage;
        BeltSearchlight[] Lights() => Trial.FindChildren("*", "", true, false).OfType<BeltSearchlight>().ToArray();
        float X(Node2D node) => room.ToLocal(node.GlobalPosition).X;
        Vector2 Foot(BeltSearchlight light) => pit.ToGlobal(new(pit.ToLocal(light.Beam.GlobalPosition).X, 0));
        Check(Trial.Companion.Tasks!.TryCommand(P2TaskKind.HoldPosition, Trial.Companion.GlobalPosition),
            "keep the plate free for the two-lamp run");
        // 等出口清空多次，既要能出第二盏，也不能越过上限。
        await Frames(115);
        var pair = Lights().OrderBy(light => X(light)).ToArray();
        Check(pair.Length == 2 && pair.All(light => light.Visible && light.Shield == room.Shield)
            && room.LeftPort.DispenseBlocked && room.RightPort.DispenseBlocked,
            $"both outlets share the exported two-lamp limit (actual {pair.Length})");
        var first = pair[0];
        var second = pair[1];
        var left = room.LeftPort.SpawnPoint!;
        await Until(() => X(first) < X(left) * .8f);
        var foot = Foot(first);
        Check(pit.ContainsPoint(foot) && first.Illuminates(foot) && !second.Illuminates(foot),
            "the first lamp reaches the passage while the second is behind the divider");
        Player.GlobalPosition = foot;
        await Frames(3);
        Check(pit.IsOpening, "an earlier lamp can open the pit after another was dispensed");

        Player.GlobalPosition = plate.GlobalPosition;
        await Frames(4);
        var a = X(first);
        var b = X(second);
        await Frames(12);
        Check(plate.Lit && X(first) > a && X(second) > b && Lights().Length == 2,
            "both original lamps reverse without another spawn");
        await Until(() => !second.Visible);
        await Frames(15);
        Check(IsInstanceValid(second) && !second.Visible && first.Visible && Lights().Length == 2,
            "only the incoming scanner goes dark and its slot stays occupied during intake");
        await Until(() => !IsInstanceValid(second) && Lights().Length == 2);
        var replacement = Lights().Single(light => light != first);
        // 新灯在出货后的首帧完成裁剪，此时原灯尚未进入对侧回收口。
        await Frames(1);
        Check(first.Visible && X(first) > 0 && X(replacement) < 0 && replacement.Shield == room.Shield
            && first.Illuminates(Foot(first)) && replacement.Illuminates(Foot(replacement))
            && !first.Illuminates(Foot(replacement)) && !replacement.Illuminates(Foot(first)),
            "the opposite outlet replaces only the retired lamp with an independent beam");
        Save("luggage-pair");
        if (Rendered) CheckBeltLightMotion(first, replacement, Foot(first));
        await SwitchTo(RoomKind.SingleLever);
        Check(!IsInstanceValid(first) && !IsInstanceValid(replacement) && Lights().Length == 0,
            "unloading the room releases all remaining lamps");
    }

    // 在同一物理帧内只推进一盏灯的表现，排除传送带移动和遮挡变化。
    private void CheckBeltLightMotion(BeltSearchlight light, BeltSearchlight other, Vector2 foot)
    {
        static Vector4 Motion(BeltSearchlight lamp) => lamp.Beam.GetInstanceShaderParameter("beam_motion").AsVector4();
        Image Shot()
        {
            RenderingServer.ForceDraw(false);
            return GetViewport().GetTexture().GetImage();
        }

        var polygon = light.Beam.Polygon;
        var otherMotion = Motion(other);
        float frequency = light.FlickerHz;
        light.FlickerHz = 0;
        light._Process(0);
        var a = Motion(light);
        using var before = Shot();
        light._Process(light.StrokeFrameSeconds);
        var b = Motion(light);
        using var after = Shot();
        light._Process(light.StrokeFrameSeconds);
        var c = Motion(light);
        light._Process(light.StrokeFrameSeconds);
        Check(a.Z == 0 && a.W == 0 && a != b && b != c && c != a && Motion(light) == a,
            "with flicker off the belt light cycles through three ink poses");

        var screen = GetViewport().GetFinalTransform() * light.Beam.GetGlobalTransformWithCanvas();
        int changing = 0;
        for (int i = 30; i < 70; i++)
        {
            var edge = screen * (new Vector2(light.HalfWidth, light.Reach) * (i / 100f));
            for (int x = (int)edge.X - 4; x <= (int)edge.X + 1; x++)
                if (Mathf.Abs(before.GetPixel(x, (int)edge.Y).R - after.GetPixel(x, (int)edge.Y).R) > .02f)
                    changing++;
        }
        Check(changing > 10, $"the projected side stroke visibly changes ({changing} samples)");
        light.StrokeMotionPixels = 0;
        light.FlickerHz = frequency;
        light._Process(1d / 60);
        var pulse = Motion(light);
        Check(pulse.X == 0 && pulse.Y == 0 && new Vector2(pulse.Z, pulse.W).Length() > 0,
            "the belt light can flicker independently of its ink");
        light._Process(.1);
        Check(Motion(light) == Vector4.Zero && Motion(other) == otherMotion
            && polygon.SequenceEqual(light.Beam.Polygon) && light.Illuminates(foot),
            "slow frames suppress flicker without changing the other lamp, clipping or detection");
    }

    private async Task CheckTrapdoorInstances()
    {
        var scene = GD.Load<PackedScene>("res://scenes/environments/InkTrapdoor.tscn");
        var host = new Node2D { Rotation = .26f };
        AddChild(host);
        host.GlobalPosition = Trial.Scope.ToGlobal(Trial.Scope.Bounds.End + Vector2.One * 5000);
        var first = scene.Instantiate<InkTrapdoor>();
        first.Name = "Short";
        first.PitSize = new(920, 360);
        first.PreviewProgress = 1;
        host.AddChild(first);
        var other = scene.Instantiate<InkTrapdoor>();
        other.Name = "Tall";
        other.Position = Vector2.Right * 5000;
        other.PitSize = new(440, 760);
        other.OpenOnReady = true;
        host.AddChild(other);
        var world = host.GetWorld2D();
        FallPhysics.GroundResult At(InkTrapdoor pit, float x, float y) =>
            FallPhysics.Query(world, pit.ToGlobal(new(x, y)), true);

        await Until(() => other.IsOpen, 45);
        Check(first.IsClosed && At(first, 0, 0).Hazard == null && At(other, 0, 370).Hazard == other
            && At(other, 230, 0).Hazard == null, "editor preview does not open the floor while a second instance opens on entry");
        first.Open();
        await Frames(6);
        float partial = first.Progress;
        first.Open();
        first.Close();
        await Frames(2);
        Check(first.Progress > 0 && first.Progress < partial && At(first, 0, 0).Hazard == null,
            "repeated opening and interrupted retraction preserve progress without arming the floor");
        first.Open();
        await Until(() => first.IsOpen, 45);
        Check(At(first, 450, -170).Hazard == first && At(first, 470, 0).Hazard == null
            && At(first, 0, 190).Hazard == null && At(first, 470, 0).Activation == first,
            "pit and wake bounds follow the rotated parent and independent dimensions");
        first.PitSize = new(600, 920);
        first.ActivationPadding = new(400, 300, 200, 100);
        await Frames(3);
        var marker = first.GetNode<Node2D>(first.FallbackMarkerPaths.Single());
        Check(At(first, 450, 0).Hazard == null && At(first, 0, 450).Hazard == first
            && At(first, 0, 550).Activation == first && At(first, 0, 570).Activation == null
            && marker.Position.IsEqualApprox(new(-600, 0)) && At(other, 0, 410).Hazard == null
            && At(other, 0, 370).Hazard == other, "resizing changes only this pit, wake area and return anchor");
        var point = first.GlobalPosition;
        other.Close();
        host.QueueFree();
        await Frames(3);
        var result = FallPhysics.Query(world, point, true);
        Check(result.Hazard == null && result.Activation == null && !IsInstanceValid(other),
            "unloading open and retracting pits removes the collision areas");
    }
}
