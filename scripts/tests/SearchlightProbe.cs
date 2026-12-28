using Godot;
using Kuros.Companions;
using Kuros.Environments;
using Kuros.Fx;
using Kuros.Scenes;
using Kuros.Tests;
using Kuros.Systems.Puzzles;
using Kuros.Systems.Stage;
using System;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;

public partial class SearchlightProbe : Node2D
{
    private ChallengeRoomPreview _preview = null!;
    private SearchlightAlarm Alarm => _preview.Alarm;
    private SamplePlayer Player => _preview.Player;
    private AlarmThrowAttack Throw => (AlarmThrowAttack)Alarm.Attack!;
    private P2CompanionController Companion => _preview.Companion;
    private RewardChest Chest => Alarm.Chest!;
    private SearchlightCover Cover => Room.GetChildren().OfType<SearchlightCover>().Single();
    private Node2D Room => Scope.GetParent<Node2D>();
    private RoomScope2D Scope => Alarm.Scope!;
    private int _checks;
    private void Check(bool ok, string message)
    {
        if (!ok) throw new InvalidOperationException(message);
        GD.Print("[Searchlight] PASS " + message);
        _checks++;
    }
    private async Task Frames(int count = 1)
    {
        for (int i = 0; i < count; i++)
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
    }
    private async Task Until(Func<bool> condition, int limit = 240)
    {
        for (int i = 0; i < limit && !condition(); ++i) await Frames();
        if (!condition()) throw new TimeoutException("Condition not met");
    }

    private async Task RunSample(Func<Task> test, PuzzleTier tier = PuzzleTier.Simple,
        bool hud = false, bool oppositeEntrance = false, ChallengeRoomPreview.Layout layout = ChallengeRoomPreview.Layout.ByTier)
    {
        _preview = ChallengeRoomPreview.Create(ChallengeRoomPreview.Kind.Searchlight);
        _preview.SearchlightTier = tier;
        _preview.SearchlightPreset = layout;
        _preview.ShowControls = hud;
        _preview.PrepareTrial();
        // 避免随机对白气泡挡住投掷物和像素检查，试玩入口仍保留对白。
        foreach (var dialogue in Companion.GetChildren().OfType<P2DialogueController>()) dialogue.EnableHints = false;
        if (oppositeEntrance)
            _preview.Entrance = Room.GetChildren().OfType<Marker2D>().Single(m => m != _preview.Entrance);
        AddChild(_preview);
        await Frames(10);
        Check(Alarm.Active && !Alarm.IsAlarming && Companion.Player == Player && Scope.Contains(Companion.GlobalPosition),
            "initialized safe entrance / " + test.Method.Name);
        await test();
        _preview.QueueFree();
        await Frames(5);
    }

    public override async void _Ready()
    {
        if (!ChallengeRoomPreview.Isolated("searchlight")) { GD.PushError("Use RunSearchlightChecks.ps1"); GetTree().Quit(1); return; }
        try
        {
            var args = OS.GetCmdlineUserArgs();
            if (args.Contains("--socket")) await RunSample(CheckSocket);
            else
            {
                await RunSample(CheckGridMount);
                await RunSample(CheckBridge, PuzzleTier.Hard, true);
                await RunSample(CheckCover);
                await RunSample(CheckInk);
                await RunSample(CheckDepth);
                await RunSample(CheckSoftShadows, layout: ChallengeRoomPreview.Layout.AC);
                await RunSample(CheckSweepGeometry);
                await RunSample(CheckDifficultyPreview, hud: true);
                await RunSample(CheckShelter, layout: ChallengeRoomPreview.Layout.AC);
                await RunSample(CheckShelter, oppositeEntrance: true, layout: ChallengeRoomPreview.Layout.AC);
                await RunSample(CheckRoam);
                await RunSample(CheckRestaurantThrow);
                await RunSample(CheckVolleys);
                await RunSample(CheckBombSettings);
                await RunSample(CheckIndependentLights);
                await RunSample(CheckConcurrentFlashes, layout: ChallengeRoomPreview.Layout.AC);
                await RunSample(CheckAlarm);
                await RunSample(CheckTeapot);
                await RunSample(CheckAttackBinding);
                await CheckMotionPreview();
                if (DisplayServer.GetName() == "headless") await CheckCatalogGrid();
            }
            GC.Collect();
            GC.WaitForPendingFinalizers();
            await Frames(5);
            GD.Print($"[Searchlight] COMPLETE {_checks} checks");
            GetTree().Quit();
        }
        catch (Exception e) { GD.PushError("[Searchlight] FAIL " + e); GetTree().Quit(1); }
    }

    private async Task CheckCatalogGrid()
    {
        var catalog = GD.Load<RoomCatalog>("res://resources/stages/hotel_room_catalog.tres");
        var entry = catalog.Rooms.Single(d => d.ScenePath == "res://scenes/newlevels/C_challenge_03.tscn");
        Check(entry.FloorTheme == "C" && entry.LayoutKind == RoomLayoutKind.Grid
            && entry.RoomType == RoomType.Challenge && entry.ChallengeKind == ChallengeKind.Puzzle,
            "C03 catalog entry is a restaurant grid puzzle");
        var stage = GD.Load<PackedScene>("res://scenes/Stage_test.tscn").Instantiate<StageTest>();
        stage.RoomContentScenes = new() { GD.Load<PackedScene>(entry.ScenePath) };
        stage.HiddenRoomCount = 0;
        stage.LayoutSeed = 4959;
        stage.EnableBattleHUD = false;
        var world = stage.GetNode<Node2D>("World");
        var player = world.GetNode<SamplePlayer>("MainCharacter");
        AddChild(stage);
        await Frames(430);
        var room = world.FindChildren("*", "", true, false).OfType<SearchlightRoom>().Single();
        var alarm = room.Alarm;
        Check(room.Footprint == new Vector2I(2, 1) && alarm.Scope?.GetParent() is GridRoomTemplate
            && RoomScope2D.TryResolveMember(alarm.Chest!, out var owner) && owner == alarm.Scope,
            "Stage_test mounts the C03 chest inside the two-cell template");
        player.GlobalPosition = alarm.Chest!.GlobalPosition;
        await Frames(8);
        Check(alarm.Active && alarm.Player == player && alarm.Chest.TryUnlockAndOpen(player),
            "Stage_test activates C03 and allows opening its chest");
        await Until(() => alarm.Completed && alarm.Chest.IsOpened);
        stage.QueueFree();
        await Frames(6);
        Check(!IsInstanceValid(room) && !IsInstanceValid(alarm), "Stage_test unloads C03 and its alarm");
    }

    private async Task CheckGridMount()
    {
        const string path = "res://scenes/newlevels/C_challenge_03.tscn";
        Check(Room.SceneFilePath == path, "preview selects the catalog C03 scene");
        var host = new Node2D { Position = new Vector2(31500, 8000) };
        AddChild(host);
        RoomScope2D.Attach(host, host.Transform * Scope.Bounds);
        var content = GD.Load<PackedScene>(path).Instantiate<SearchlightRoom>();
        content.PrepareForGrid();
        host.AddChild(content);
        var alarm = content.Alarm;
        Check(RoomScope2D.TryResolveMember(content, out var owner) && owner?.GetParent() == host
            && alarm.Scope == owner && !content.GetChildren().OfType<RoomScope2D>().Any(),
            "grid-mounted C03 reuses its template scope");
        Player.GlobalPosition = host.ToGlobal(_preview.Entrance!.Position);
        Companion.SnapToPlayer();
        await Frames(6);
        Check(alarm.Active && alarm.Player == Player && alarm.Companion == Companion && !Alarm.Active,
            "grid room binds the visiting player and Yui without preview wiring");
        Check(Companion.ActiveRoamExclusions.OfType<SearchlightSweep>().Any(s => s.Alarm == alarm && s.Scope == owner),
            "grid room exposes its patrols to Yui");
        Player.GlobalPosition = alarm.Beams.First(b => b.Enabled).SpotGlobalPosition;
        await Until(() => alarm.IsAlarming);
        Check(alarm.Attack is AlarmThrowAttack { ShotsFired: > 0 }, "grid room fires on contact");
        host.QueueFree();
        await Frames(4);
    }

    private async Task CheckCover()
    {
        var layer = Cover;
        var anchor = layer.ChestAnchor!;
        var mat = (ShaderMaterial)layer.Material;
        var active = Alarm.Beams.Where(b => b.Enabled).ToArray();
        Check(layer.Visible && mat.GetShaderParameter("light_count").AsInt32() == 1 + active.Length
            && Mathf.IsEqualApprox(mat.GetShaderParameter("dark_color").AsColor().A, .73f)
            && layer.ZIndex > Player.ZIndex && layer.ZIndex > Companion.ZIndex,
            "73% cover shades both actors with one chest window and only the enabled lamps");
        var positions = mat.GetShaderParameter("light_positions").AsVector2Array();
        var basis = mat.GetShaderParameter("light_bases").AsVector4Array();
        Check(positions[0].IsEqualApprox(layer.ToLocal(anchor.GlobalPosition))
            && Mathf.IsEqualApprox(basis[0].W * layer.ChestDepthRatio, 1),
            "warm light uses the chest's actual anchor and projected depth");
        var lamp = active[0];
        var original = positions[1];
        await Frames(5);
        // ProcessFrame 在暗幕 _Process 之前发出。等到本帧提交完成、下轮物理位移开始前再比较。
        await ToSignal(GetTree(), SceneTree.SignalName.PhysicsFrame);
        positions = mat.GetShaderParameter("light_positions").AsVector2Array();
        var expected = layer.ToLocal(lamp.SpotGlobalPosition);
        Check(positions[1].DistanceTo(original) > 0 && positions[1].DistanceTo(expected) < .1f
            && Mathf.IsEqualApprox(basis[1].W * lamp.DepthRatio, 1),
            $"moving light and cover coincide at {expected}, mask {positions[1]}, starting at {original}, inverse basis {basis[1]}");
        var test = new Node2D { Rotation = -.17f, Scale = new Vector2(-.92f, 1.35f) };
        Room.AddChild(test);
        var copy = new SearchlightCover { Name = "AnotherMask", Alarm = Alarm, ChestAnchor = anchor, Rotation = .31f };
        test.AddChild(copy);
        await Frames(3);
        var second = (ShaderMaterial)copy.Material;
        var other = second.GetShaderParameter("light_bases").AsVector4Array()[1];
        var step = copy.ToLocal(lamp.SpotGlobalPosition + lamp.GlobalTransform.Y * lamp.SpotRadii.Y)
            - copy.ToLocal(lamp.SpotGlobalPosition);
        var unit = new Vector2(other.X * step.X + other.Y * step.Y, other.Z * step.X + other.W * step.Y) / lamp.Radius;
        Check(mat != second && mat.Shader == second.Shader && unit.DistanceTo(Vector2.Down) < .001f
            && copy.ToGlobal(copy.Polygon[0]).DistanceTo(Scope.ToGlobal(Scope.Bounds.Position)) < .01f,
            "independent materials keep projected axes and room bounds under a mirrored, scaled, rotated parent");
        test.QueueFree();
        lamp.Enabled = false;
        await Frames(3);
        Check(mat.GetShaderParameter("light_count").AsInt32() == active.Length, "disabled light leaves no stale window");
        lamp.Enabled = true;
        _preview.Camera.GlobalPosition = anchor.GlobalPosition;
        _preview.SetProcess(false);
        _preview.Camera.ResetSmoothing();
        await Frames(3);
        Capture("cover");
    }

    private async Task CheckInk()
    {
        _preview.SetProcess(false);
        Companion.SetPhysicsProcess(false);
        foreach (var beam in Alarm.Beams) beam.Speed = 0;
        var lights = Alarm.Beams.Where(b => b.Enabled).Take(2).ToArray();
        var lamp = lights[0];
        var ink = lights.Select(b => b.GetChildren(true).OfType<SearchlightProjection>().Single()).ToArray();
        // 把待比较的灯移到入口空地。只对投影自身的覆盖范围采样，排除两侧角色的待机动画。
        lamp.GlobalPosition += Player.GlobalPosition + lamp.GlobalTransform.X * (lamp.Radius * 2) - lamp.SpotGlobalPosition;
        var center = lamp.SpotGlobalPosition;
        var radii = lamp.SpotRadii;
        float amount = ink[0].FrameIrregularity;
        Check(amount > 0 && ink.All(p => p.RandomizeStrokeSeed && p.EffectiveStrokeSeed != p.StrokeSeed)
            && ink[0].EffectiveStrokeSeed != ink[1].EffectiveStrokeSeed,
            "each lamp has its own runtime stroke seed");
        long previousSeed = ink[0].EffectiveStrokeSeed;
        ink[0].RandomizeStrokeSeed = false;
        Check(ink[0].EffectiveStrokeSeed == ink[0].StrokeSeed, "disabling randomization uses the authored seed");
        ink[0].RandomizeStrokeSeed = true;
        lamp.StrokeSeed++;
        Check(ink[0].EffectiveStrokeSeed == previousSeed + 1 && lamp.SpotGlobalPosition == center
            && lamp.ContainsSpot(center + lamp.GlobalTransform.X * (radii.X - 1))
            && !lamp.ContainsSpot(center + lamp.GlobalTransform.X * (radii.X + 1)),
            "changing the stroke seed keeps the same alarm boundary");
        lamp.StrokeSeed--;
        var healing = GD.Load<PackedScene>("res://resources/effects/HealingArea.tscn").Instantiate<HealingParticles>();
        healing.Name = "OtherProjection";
        healing.Position = Scope.Bounds.End;
        healing.ProjectionHeight = healing.Radius * 3;
        Scope.AddChild(healing);
        await Frames(2);
        Check(healing is InkProjection { FrameIrregularity: > 0 } and not SearchlightProjection
            && healing.IsProcessing() && healing.CrossCount > 0 && healing.ParticleLayer != null
            && healing.GroundRing != null && healing.TryGetTangentAngle(out _),
            "healing shares the ink while retaining independent particle and ground layers");
        healing.QueueFree();
        if (DisplayServer.GetName() == "headless") return;
        var camera = _preview.Camera;
        camera.Zoom = Vector2.One * 1.13f;
        camera.GlobalPosition = center - lamp.GlobalTransform.Y * radii.Y;
        camera.ForceUpdateScroll();
        await Frames(4);
        await CheckProjectionMotion(ink[0], radii);
        Capture("ink");
        using var drawn = GetViewport().GetTexture().GetImage();
        ink[0].FrameIrregularity = 0;
        await Frames(3);
        Capture("ink-plain");
        using var plain = GetViewport().GetTexture().GetImage();
        ink[0].FrameIrregularity = amount;
        await Frames(3);
        RenderingServer.ForceDraw(false);
        using var repeat = GetViewport().GetTexture().GetImage();
        var local = (GetViewport().GetFinalTransform() * ink[0].GetGlobalTransformWithCanvas()).AffineInverse();
        int ring = 0, cone = 0, changed = 0;
        for (int y = 0; y < drawn.GetHeight(); y += 2)
        for (int x = 0; x < drawn.GetWidth(); x += 2)
        {
            var p = local * new Vector2(x + .5f, y + .5f);
            if (Mathf.Abs(p.X) > radii.X + ink[0].OutlinePadding || p.Y > radii.Y + ink[0].OutlinePadding) continue;
            if (Mathf.Abs(drawn.GetPixel(x, y).G - plain.GetPixel(x, y).G)
                + Mathf.Abs(drawn.GetPixel(x, y).R - plain.GetPixel(x, y).R) < .12f) continue;
            if (Mathf.Abs((p / radii).Length() - 1) < .12f) ring++;
            if (p.Y < -radii.Y * 1.2f) cone++;
            if (Mathf.Abs(drawn.GetPixel(x, y).R - repeat.GetPixel(x, y).R) > .07f) changed++;
        }
        Check(ring > 100 && cone > 100 && changed == 0 && ink[1].FrameIrregularity == amount
            && lamp.SpotGlobalPosition == center && lamp.SpotRadii == radii,
            $"repeatable local ink changes the ring ({ring}) and sides ({cone}) without jitter ({changed}) or resizing");

        // 最低非零起伏下，分别对比连续线、仅断笔、断笔加回描。
        var target = ink[0];
        target.FrameIrregularity = .001f;
        target.CornerBreak = 0;
        target.Retrace = 0;
        await Frames(2);
        RenderingServer.ForceDraw(false);
        using var continuous = GetViewport().GetTexture().GetImage();
        target.CornerBreak = .5f;
        await Frames(2);
        RenderingServer.ForceDraw(false);
        using var gaps = GetViewport().GetTexture().GetImage();
        target.Retrace = .6f;
        await Frames(2);
        Capture("ink-low");
        using var retraced = GetViewport().GetTexture().GetImage();
        int lifted = 0, returned = 0;
        for (int y = 0; y < gaps.GetHeight(); y++)
        for (int x = 0; x < gaps.GetWidth(); x++)
        {
            var p = local * new Vector2(x + .5f, y + .5f);
            if (Mathf.Abs(p.X) < radii.X * .65f || Mathf.Abs(p.X) > radii.X + target.OutlinePadding
                || Mathf.Abs(p.Y) > radii.Y) continue;
            float red = gaps.GetPixel(x, y).R;
            if (continuous.GetPixel(x, y).R - red > .08f) lifted++;
            if (retraced.GetPixel(x, y).R - red > .08f) returned++;
        }
        Check(lifted > 15 && returned > 15, $"independent gaps ({lifted}) and retracing ({returned}) at minimum nonzero irregularity");
    }

    private async Task CheckMotionPreview()
    {
        var preview = GD.Load<PackedScene>("res://scenes/tests/ProjectionMotionPreview.tscn")
            .Instantiate<ProjectionMotionPreview>();
        AddChild(preview);
        await Frames(3);
        var samples = new[] { preview.Lamp, preview.Field };
        static Vector4 Motion(InkProjection area) => ((ShaderMaterial)area.Material)
            .GetShaderParameter("projection_motion").AsVector4();
        var original = samples.Select(p => (p.EffectiveStrokeSeed, p.StrokeMotionPixels, p.FlickerStrength)).ToArray();
        var paused = samples.Select(Motion).ToArray();
        GetTree().Paused = true;
        try
        {
            await Frames(4);
            Check(paused.SequenceEqual(samples.Select(Motion)), "pausing freezes both projections");
        }
        finally { GetTree().Paused = false; }
        preview.FlickerToggle.ButtonPressed = false;
        await Frames(2);
        Check(samples.Select(Motion).All(m => m != Vector4.Zero && m.Z == 0 && m.W == 0),
            "preview can keep animated lines without flicker");
        preview.StrokeToggle.ButtonPressed = false;
        await Frames(2);
        Check(samples.All(p => Motion(p) == Vector4.Zero) && preview.Field.IsProcessing(),
            "static preview leaves healing particles running");
        preview.FlickerToggle.ButtonPressed = true;
        await Frames(2);
        Check(samples.Select(Motion).All(m => m != Vector4.Zero && m.X == 0 && m.Y == 0),
            "preview can keep projector motion without moving ink");
        preview.StrokeToggle.ButtonPressed = true;
        Check(original.SequenceEqual(samples.Select(p => (p.EffectiveStrokeSeed, p.StrokeMotionPixels, p.FlickerStrength))),
            "preview restores both scene settings and keeps the seeds");
        preview.QueueFree();
        await Frames(2);
    }

    private async Task CheckProjectionMotion(InkProjection target, Vector2 radii)
    {
        var material = (ShaderMaterial)target.Material;
        Vector4 Current() => material.GetShaderParameter("projection_motion").AsVector4();
        Image Shot()
        {
            RenderingServer.ForceDraw(false);
            return GetViewport().GetTexture().GetImage();
        }
        var local = (GetViewport().GetFinalTransform() * target.GetGlobalTransformWithCanvas()).AffineInverse();
        long seed = target.EffectiveStrokeSeed;
        int draws = 0;
        target.Draw += () => draws++;
        target.SetProcess(false);
        float pixels = target.StrokeMotionPixels;
        target.StrokeMotionPixels = 0;
        target._Process(0);
        var before = Current();
        using var beamA = Shot();
        for (int i = 0; i < 3; i++) target._Process(1d / (6 * target.FlickerHz));
        using var beamB = Shot();
        var after = Current();
        Check(before != after && after.X == 0 && after.Y == 0 && new Vector2(after.Z, after.W).Length()
            <= target.FlickerStrength + .0001f, "projector pulse has bounded gain with the ink stopped");
        target._Process(.3);
        Check(Current() == Vector4.Zero, "low frame rates suppress flicker");
        target.FlickerStrength = 0;
        target.StrokeMotionPixels = pixels;
        target._Process(0);
        var pose = Current();
        using var inkA = Shot();
        target._Process(target.StrokeFrameSeconds);
        using var inkB = Shot();
        Check(pose != Current() && Current().Z == 0 && Current().W == 0, "stroke steps independently of the projector");
        int lit = 0, ground = 0, ring = 0;
        for (int y = 0; y < inkA.GetHeight(); y += 2)
        for (int x = 0; x < inkA.GetWidth(); x += 2)
        {
            var p = local * new Vector2(x + .5f, y + .5f);
            if (Mathf.Abs(p.X) > radii.X * 1.1f || p.Y > radii.Y * 1.1f) continue;
            float diff = Mathf.Abs(beamA.GetPixel(x, y).R - beamB.GetPixel(x, y).R);
            if (p.Y < -radii.Y * 1.1f && diff > .005f) lit++;
            if ((p / radii).Length() < .97f && diff > .005f) ground++;
            if (Mathf.Abs((p / radii).Length() - 1) < .1f &&
                Mathf.Abs(inkA.GetPixel(x, y).R - inkB.GetPixel(x, y).R) > .04f) ring++;
        }
        Check(lit > 100 && ground == 0 && ring > 50,
            $"animated beam ({lit}) and ink ({ring}) leave ground brightness untouched ({ground})");
        target._Process(2 * target.StrokeFrameSeconds);
        await Frames(2);
        Check(Current() == pose && target.EffectiveStrokeSeed == seed && draws == 0,
            "three ink poses loop and pause without reseeding or rebuilding geometry");
        // 后续静态对照要求逐像素可复现。
        target.StrokeMotionPixels = 0;
        target._Process(0);
        Check(Current() == Vector4.Zero, "disabling both effects restores the original material");
    }

    private async Task CheckDepth()
    {
        // 保留真实骨骼、家具和站位，让两盏灯分别从角色背后穿过。
        _preview.SetProcess(false);
        Companion.SetPhysicsProcess(false);
        var lights = Alarm.Beams.Take(2).ToArray();
        foreach (var beam in Alarm.Beams) beam.Enabled = false;
        float spacing = lights[0].Radius * 3;
        Companion.GlobalPosition = Player.GlobalPosition + Vector2.Right * spacing;
        _preview.Camera.Zoom = Vector2.One * 1.1f;
        _preview.Camera.GlobalPosition = Player.GlobalPosition + new Vector2(spacing * .5f, -190);
        _preview.Camera.ForceUpdateScroll();
        await Frames(3);
        Node2D[] actors = [Player, Companion];
        for (int i = 0; i < actors.Length; i++)
        {
            var light = lights[i];
            light.Speed = 0;
            light.GlobalPosition += actors[i].GlobalPosition - light.SpotGlobalPosition
                + new Vector2(-light.Radius * .56f, -light.SpotRadii.Y * 2.1f);
            light.Enabled = true;
        }
        await Frames(5);
        var mat = (ShaderMaterial)Cover.Material;
        var blockers = mat.GetShaderParameter("light_blockers").AsVector2Array();
        Check(blockers[0] == Vector2.Zero && blockers[1].X == 1 && blockers[2].Y == 1
            && !Alarm.IsAlarming && lights[0].ProjectionMaterial != lights[1].ProjectionMaterial,
            "foreground feet outside the ellipse block the light independently without triggering or hiding the chest glow");
        if (DisplayServer.GetName() != "headless")
        {
            Capture("foreground");
            CheckFurniturePixels(lights[1], true);
            // 同一帧关闭两盏灯作为基准。轮廓内应维持环境阴影，轮廓外仍能看到地面亮区。
            using var lit = GetViewport().GetTexture().GetImage();
            foreach (var lamp in lights) lamp.GetChildren(true).OfType<HealingParticles>().Single().Hide();
            mat.SetShaderParameter("light_count", 1);
            RenderingServer.ForceDraw(false);
            using var dark = GetViewport().GetTexture().GetImage();
            CheckPixels(lights[0], "foreground_a", lit, dark);
            CheckPixels(lights[1], "foreground_b", lit, dark);
            foreach (var lamp in lights) lamp.GetChildren(true).OfType<HealingParticles>().Single().Show();
        }
        Player.TestInvincible = true;
        lights[0].GlobalPosition += Player.GlobalPosition - lights[0].SpotGlobalPosition;
        await Frames(4);
        blockers = mat.GetShaderParameter("light_blockers").AsVector2Array();
        Check(Alarm.IsAlarming && Alarm.LastTrigger == Player && blockers[1].X == 0 && blockers[2].Y == 1,
            "real foot contact restores illumination and triggers while the other actor still occludes its lamp");
        var cones = mat.GetShaderParameter("light_cones").AsVector4Array();
        Check(cones[0] == Vector4.Zero && cones[1].Z == 1 && cones[1].W == 0 && cones[2].Z == 0 && cones[2].W == 0,
            "only the occupied lamp lights the player, leaving the chest and second lamp independent");
        if (DisplayServer.GetName() != "headless")
        {
            Capture("cone-center");
            CheckConePixels(lights[0], "foreground_a", false);
        }
        lights[0].GlobalPosition -= lights[0].GlobalTransform.X * (lights[0].Radius * .78f);
        lights[1].GlobalPosition += Companion.GlobalPosition - lights[1].SpotGlobalPosition;
        await Frames(4);
        cones = mat.GetShaderParameter("light_cones").AsVector4Array();
        Check(cones[1].Z == 1 && cones[1].W == 0 && cones[2].Z == 0 && cones[2].W == 1
            && Cover.GetChildren(true).OfType<SubViewport>().Count(v => v.World2D == Cover.GetWorld2D()) == 2
            && Cover.GetChildren(true).OfType<SubViewport>().Count(v => v.World2D != Cover.GetWorld2D()) == 1,
            "both actors reuse their own masks and all furniture shares a single receiver map");
        if (DisplayServer.GetName() != "headless")
        {
            Capture("cone-edge");
            CheckFurniturePixels(lights[1], false);
            CheckConePixels(lights[0], "foreground_a", true);
            CheckConePixels(lights[1], "foreground_b", false);
        }
        await CheckReceiverBinding();
        Cover.ActorLightStrength = 0;
        await Frames(2);
        cones = mat.GetShaderParameter("light_cones").AsVector4Array();
        Check(cones[1].Z == 0 && cones[2].W == 0 && Alarm.IsAlarming,
            "disabling actor light restores the ground-only mask without disabling the alarm");
        Player.GlobalPosition = Scope.ToGlobal(Scope.Bounds.End + Scope.Bounds.Size);
        await Frames(3);
        Check(!Cover.Visible && !Cover.GetChildren(true).OfType<SubViewport>().Any()
            && ((Player.VisibilityLayer | Companion.VisibilityLayer) & Cover.SilhouetteLayers) == 0,
            "leaving the room frees both masks and restores actor visibility layers");
    }

    private async Task CheckSoftShadows()
    {
        _preview.SetProcess(false);
        Companion.SetPhysicsProcess(false);
        Player.TestInvincible = true;
        var entrance = Player.GlobalPosition;
        var lights = Alarm.Beams.Where(b => b.Enabled).Take(2).ToArray();
        foreach (var beam in Alarm.Beams) beam.Enabled = false;
        // 读取房间的实际双支点和间距，保持家具原来的摆放、镜像与排序。
        var strips = GetTree().GetNodesInGroup("world_items").OfType<Kuros.Items.World.RigidBodyWorldItemEntity>()
            .Where(item => Scope.Contains(item.GlobalPosition))
            .Select(item => item.FindChildren("*", "", true, false).OfType<GroundContactSensor>()
                .Where(s => s.GetParent() is Kuros.Controllers.ShadowGroundController)
                .Select(s => s.GroundPosition).OrderBy(p => p.Y).ToArray())
            .Where(p => p.Length == 2 && p[1].Y - p[0].Y > Mathf.Abs(p[1].X - p[0].X))
            .OrderBy(p => p[0].DistanceTo(entrance)).ToArray();
        var first = strips.First(p => Mathf.Abs(p[0].X - entrance.X) > lights[0].Radius * 2);
        var other = strips.Where(p => Mathf.Abs(p[0].X - first[0].X) > lights[1].Radius * 2)
            .MinBy(p => p[0].DistanceTo(first[0]))!;
        for (int i = 0; i < lights.Length; i++)
        {
            var light = lights[i];
            var feet = i == 0 ? first : other;
            light.Speed = 0;
            light.GlobalPosition += feet[0].Lerp(feet[1], .24f) - light.SpotGlobalPosition;
            light.Enabled = true;
        }
        _preview.Camera.Zoom = Vector2.One;
        _preview.Camera.GlobalPosition = first[0].Lerp(other[0], .5f);
        _preview.Camera.ForceUpdateScroll();
        float softness = Cover.ReceiverSoftness;
        Cover.ReceiverSoftness = 0;
        await Frames(4);
        Capture("receiver-before");
        var mat = (ShaderMaterial)Cover.Material;
        var original = mat.GetShaderParameter("receiver_params").AsVector2Array().Max(p => p.X);
        Cover.ReceiverSoftness = softness;
        await Frames(3);
        Capture("receiver-soft");
        var adjusted = mat.GetShaderParameter("receiver_params").AsVector2Array();
        Check(original == 1 && adjusted.Count(p => p.X > 1) >= 2 && adjusted.Any(p => p.X == 1)
            && lights.All(light => light.ProjectionMaterial!.GetShaderParameter("receiver_params")
                .AsVector2Array().SequenceEqual(adjusted)),
            $"compressed connectors widen only their own penumbra ({original:F2} to {adjusted.Max(p => p.X):F2}, {adjusted.Count(p => p.X > 1)} connectors)");

        var hedge = Cover.ExtraReceivers.OfType<Kuros.Effects.AreaSpriteFadeTrigger>()
            .Where(t => t.GetParent<Node2D>().GlobalPosition.Y > entrance.Y)
            .MinBy(t => t.GetParent<Node2D>().GlobalPosition.DistanceTo(entrance))!;
        var area = hedge.GetNode<Area2D>(hedge.TriggerAreaPath);
        var target = area.GetChildren().OfType<CollisionShape2D>().First().GlobalPosition;
        lights[1].Enabled = false;
        var lamp = lights[0];
        float towardEntrance = Mathf.Sign(entrance.X - target.X);
        lamp.GlobalPosition += target - lamp.SpotGlobalPosition - lamp.SpotRadii * new Vector2(.72f * towardEntrance, .84f);
        _preview.Camera.GlobalPosition = target - lamp.SpotRadii * new Vector2(.38f * towardEntrance, .52f);
        _preview.Camera.ForceUpdateScroll();
        await Frames(4);
        Capture("hedge-opaque");
        Player.GlobalPosition = target;
        await Until(() => area.OverlapsBody(Player), 30);
        await Frames(Mathf.CeilToInt(hedge.FadeDuration * 60) + 4);
        Capture("hedge-faded");
        Check(mat.GetShaderParameter("has_fading_receivers").AsBool()
            && lamp.ProjectionMaterial!.GetShaderParameter("has_fading_receivers").AsBool(),
            "both the cover and projection see the fading layer");
        if (DisplayServer.GetName() != "headless")
        {
            using var map = mat.GetShaderParameter("fade_map").As<Texture2D>().GetImage();
            using var solids = mat.GetShaderParameter("receiver_map").As<Texture2D>().GetImage();
            var parameters = mat.GetShaderParameter("receiver_params").AsVector2Array();
            using var lit = GetViewport().GetTexture().GetImage();
            var projection = lamp.GetChildren(true).OfType<HealingParticles>().Single();
            projection.Hide();
            RenderingServer.ForceDraw(false);
            using var noRing = GetViewport().GetTexture().GetImage();
            var count = mat.GetShaderParameter("light_count");
            mat.SetShaderParameter("light_count", 1);
            RenderingServer.ForceDraw(false);
            using var dark = GetViewport().GetTexture().GetImage();
            mat.SetShaderParameter("light_count", count);
            projection.Show();
            var screen = GetViewport().GetFinalTransform() * lamp.GetGlobalTransformWithCanvas();
            var inverse = screen.AffineInverse();
            var center = lamp.ToLocal(lamp.SpotGlobalPosition);
            var rect = mat.GetShaderParameter("foreground_a_rect").AsVector4();
            using var alpha = mat.GetShaderParameter("foreground_a").As<Texture2D>().GetImage();
            int exposed = 0, behind = 0, leaks = 0, post = 0, ringLeaks = 0;
            for (int y = 0; y < map.GetHeight(); y += 4)
            for (int x = 0; x < map.GetWidth(); x += 4)
            {
                var sample = map.GetPixel(x, y);
                if (sample.A < .5f || Mathf.Abs(parameters[sample.R8].Y - hedge.FadedAlpha) > .01f) continue;
                var pixel = new Vector2(x + .5f, y + .5f);
                var point = (inverse * pixel - center) / lamp.SpotRadii;
                if (point.Y > .75f && Mathf.Abs(point.Length() - 1) < .025f && solids.GetPixel(x, y).A > .5f)
                {
                    post++;
                    if (lit.GetPixel(x, y).R - noRing.GetPixel(x, y).R > .04f) ringLeaks++;
                }
                if (point.LengthSquared() >= 1) continue;
                var uv = (pixel - new Vector2(rect.X, rect.Y)) / new Vector2(rect.Z, rect.W);
                float coverage = new Rect2(Vector2.Zero, Vector2.One).HasPoint(uv)
                    ? alpha.GetPixelv((Vector2I)(uv * alpha.GetSize())).A : 0;
                float change = lit.GetPixel(x, y).R - dark.GetPixel(x, y).R;
                if (coverage > .99f) { behind++; if (change > .04f) leaks++; }
                else if (coverage < .01f && change > .10f) exposed++;
            }
            Check(exposed > 100 && behind > 100 && leaks == 0,
                $"Area2D fade reveals {exposed} bright samples while protecting the player ({leaks}/{behind} leaks)");
            Check(post > 10 && ringLeaks == 0,
                $"the post behind the fading hedge still blocks the ring ({ringLeaks}/{post} leaks)");
        }
        Player.GlobalPosition = entrance;
        await Until(() => !area.OverlapsBody(Player), 30);
        await Frames(Mathf.CeilToInt(hedge.FadeDuration * 60) + 4);
        Check(Mathf.IsEqualApprox(hedge.GetParent<Node2D>().Modulate.A, 1) && !Alarm.IsAlarming
            && !mat.GetShaderParameter("has_fading_receivers").AsBool()
            && !lamp.ProjectionMaterial!.GetShaderParameter("has_fading_receivers").AsBool(),
            "leaving the area restores opaque cover and moving lamps over furniture does not trigger an alarm");
    }

    private async Task CheckReceiverBinding()
    {
        // 只保留显式绑定的受光物。任意名称、镜像缩放父级、两个落点和中途卸载。
        Cover.LightFurniture = false;
        Cover.ExtraReceivers.Clear();
        var parent = new Node2D { Rotation = .13f, Scale = new Vector2(-.8f, 1.25f) };
        Room.AddChild(parent);
        parent.GlobalPosition = Player.GlobalPosition;
        var sprite = new Sprite2D { Texture = new GradientTexture2D() };
        var second = new Marker2D { Position = new Vector2(64, 12) };
        var receiver = new ProjectedLightReceiver { Sprite = sprite, SecondFoot = second };
        parent.AddChild(sprite);
        parent.AddChild(second);
        parent.AddChild(receiver);
        Cover.ExtraReceivers.Add(receiver);
        await Frames(3);
        var mat = (ShaderMaterial)Cover.Material;
        var pair = mat.GetShaderParameter("receiver_feet").AsVector4Array()[0];
        Check(mat.GetShaderParameter("has_receivers").AsBool()
            && Cover.ToGlobal(new Vector2(pair.X, pair.Y)).DistanceTo(receiver.GlobalPosition) < .01f
            && Cover.ToGlobal(new Vector2(pair.Z, pair.W)).DistanceTo(second.GlobalPosition) < .01f,
            "explicit sprite receiver keeps both contacts under an independent mirrored parent");
        parent.Modulate = new Color(Colors.White, .8f);
        parent.SelfModulate = new Color(Colors.White, .1f);
        sprite.SelfModulate = new Color(Colors.White, .5f);
        await Frames(3);
        Check(mat.GetShaderParameter("has_fading_receivers").AsBool()
            && Mathf.IsEqualApprox(mat.GetShaderParameter("receiver_params").AsVector2Array()[0].Y, .4f),
            "receiver inherits parent modulation but only its own self modulation");
        parent.QueueFree();
        await Frames(3);
        Check(!mat.GetShaderParameter("has_receivers").AsBool()
            && !mat.GetShaderParameter("has_fading_receivers").AsBool()
            && !Cover.GetChildren(true).OfType<SubViewport>().Any(v => v.World2D != Cover.GetWorld2D())
            && Alarm.Beams.Where(b => b.Enabled).All(b => !b.ProjectionMaterial!.GetShaderParameter("has_receivers").AsBool()
                && !b.ProjectionMaterial.GetShaderParameter("has_fading_receivers").AsBool()),
            "removing a fading receiver releases both maps and clears every active lamp");
    }

    private void CheckFurniturePixels(SearchlightBeam light, bool expectPlant)
    {
        var mat = (ShaderMaterial)Cover.Material;
        var feet = mat.GetShaderParameter("receiver_feet").AsVector4Array();
        using var map = mat.GetShaderParameter("receiver_map").As<Texture2D>().GetImage();
        using var lit = GetViewport().GetTexture().GetImage();
        // 同帧只关闭物件受光，角色、地面和锥面保持不变。
        mat.SetShaderParameter("has_receivers", false);
        RenderingServer.ForceDraw(false);
        using var floor = GetViewport().GetTexture().GetImage();
        mat.SetShaderParameter("has_receivers", true);
        RenderingServer.ForceDraw(false);
        var screen = GetViewport().GetFinalTransform() * light.GetGlobalTransformWithCanvas();
        var toLamp = screen.AffineInverse();
        var center = light.ToLocal(light.SpotGlobalPosition);
        int plants = 0, posts = 0, blocked = 0, gaps = 0;
        for (int y = 0; y < lit.GetHeight(); y += 3)
        for (int x = 0; x < lit.GetWidth(); x += 3)
        {
            var p = toLamp * new Vector2(x + .5f, y + .5f) - center;
            if (Mathf.Abs(p.X) >= light.Radius) continue;
            float gain = lit.GetPixel(x, y).R - floor.GetPixel(x, y).R;
            var sample = map.GetPixel(x, y);
            if (sample.A < .5f) { if (Mathf.Abs(gain) > .04f) gaps++; continue; }
            if (gain < -.06f && (p / light.SpotRadii).LengthSquared() < 1) blocked++;
            if (p.Y >= -light.SpotRadii.Y || gain <= .07f) continue;
            var pair = feet[sample.R8];
            if (new Vector2(pair.X, pair.Y).IsEqualApprox(new Vector2(pair.Z, pair.W))) plants++;
            else posts++;
        }
        Check(posts > 30 && (!expectPlant || plants > 100) && blocked > 20 && gaps == 0,
            $"furniture samples above ellipse: {plants} single, {posts} split, {blocked} foreground blocked, {gaps} gap leaks");
    }

    private void CheckConePixels(SearchlightBeam light, string slot, bool straddlesEdge)
    {
        // 同一动画帧只关闭暗幕的角色提亮，检查椭圆上方、锥内外和透明背景。
        var mat = (ShaderMaterial)Cover.Material;
        var cones = mat.GetShaderParameter("light_cones");
        var rect = mat.GetShaderParameter(slot + "_rect").AsVector4();
        using var alpha = mat.GetShaderParameter(slot).As<Texture2D>().GetImage();
        using var lit = GetViewport().GetTexture().GetImage();
        var floorOnly = cones.AsVector4Array();
        int index = 1 + Alarm.Beams.Where(b => b.Enabled).ToList().IndexOf(light);
        floorOnly[index].Z = floorOnly[index].W = 0;
        mat.SetShaderParameter("light_cones", floorOnly);
        RenderingServer.ForceDraw(false);
        using var floor = GetViewport().GetTexture().GetImage();
        mat.SetShaderParameter("light_cones", cones);
        RenderingServer.ForceDraw(false);

        var toLamp = (GetViewport().GetFinalTransform() * light.GetGlobalTransformWithCanvas()).AffineInverse();
        var center = light.ToLocal(light.SpotGlobalPosition);
        float height = light.GetChildren(true).OfType<HealingParticles>().Single().ProjectionHeight;
        float depth = light.SpotRadii.Y;
        float slope = light.Radius / Mathf.Sqrt(height * height - depth * depth);
        int brighter = 0, outside = 0, leaks = 0;
        for (int y = Math.Max(0, (int)rect.Y); y < Math.Min(lit.GetHeight(), rect.Y + rect.W); y += 2)
        for (int x = Math.Max(0, (int)rect.X); x < Math.Min(lit.GetWidth(), rect.X + rect.Z); x += 2)
        {
            var pixel = new Vector2(x + .5f, y + .5f);
            var p = toLamp * pixel - center;
            if (p.Y >= -depth) continue;
            var uv = (pixel - new Vector2(rect.X, rect.Y)) / new Vector2(rect.Z, rect.W);
            float coverage = alpha.GetPixelv((Vector2I)(uv * alpha.GetSize())).A;
            float gain = lit.GetPixel(x, y).R - floor.GetPixel(x, y).R;
            bool beyond = Mathf.Abs(p.X) > (height + p.Y) * slope + 1;
            if (coverage > .99f && beyond) outside++;
            if ((coverage < .01f || beyond) && gain > .04f) leaks++;
            if (coverage > .99f && !beyond && gain > .08f) brighter++;
        }
        Check(brighter > 100 && leaks == 0 && (!straddlesEdge || outside > 100),
            $"{slot} above ellipse: {brighter} lit samples, {outside} beyond cone, {leaks} leaks");
    }

    private void CheckPixels(SearchlightBeam light, string slot, Image lit, Image dark)
    {
        var mat = (ShaderMaterial)Cover.Material;
        var rect = mat.GetShaderParameter(slot + "_rect").AsVector4();
        using var alpha = mat.GetShaderParameter(slot).As<Texture2D>().GetImage();
        var canvas = GetViewport().GetFinalTransform() * light.GetCanvasTransform();
        var center = canvas * light.SpotGlobalPosition;
        var radius = canvas.BasisXform(light.SpotRadii).Abs();
        int behind = 0, leaks = 0, exposed = 0;
        for (int y = (int)(center.Y - radius.Y); y <= center.Y + radius.Y; y += 2)
        for (int x = (int)(center.X - radius.X); x <= center.X + radius.X; x += 2)
        {
            var uv = (new Vector2(x + .5f, y + .5f) - new Vector2(rect.X, rect.Y)) / new Vector2(rect.Z, rect.W);
            if (!new Rect2(Vector2.Zero, Vector2.One).HasPoint(uv)) continue;
            float coverage = alpha.GetPixelv((Vector2I)(uv * alpha.GetSize())).A;
            float change = Mathf.Abs(lit.GetPixel(x, y).R - dark.GetPixel(x, y).R);
            if (coverage > .99f) { behind++; if (change > .04f) leaks++; }
            else if (coverage < .01f && change > .18f) exposed++;
        }
        Check(behind > 100 && leaks == 0 && exposed > 100,
            $"{slot} keeps the silhouette dark ({leaks}/{behind} leaks) with {exposed} exposed bright floor samples");
    }

    private async Task CheckShelter()
    {
        var point = _preview.Entrance!.GlobalPosition;
        Check(Alarm.Beams.All(lamp => lamp.Enabled) && Companion.TryPlanRoam(point, out _)
            && Companion.Tasks!.TryCommand(P2TaskKind.HoldPosition, point),
            $"entrance {point} accepts a guard with extra and enlarged lights");
        await Until(() => Companion.Tasks!.Stage == P2TaskStage.Holding);
        await Frames(45);
        Check(Alarm.AlarmCount == 0 && Companion.ActiveRoamExclusions.All(z => !z.Contains(Companion.GlobalPosition)),
            "actual standby position stays outside all patrols");
    }

    private async Task CheckSocket()
    {
        var link = _preview.Socket;
        var b = _preview.Bridge;
        var lamp = Alarm.Beams.First(x => x.Enabled);
        lamp.Speed = 0;
        Player.TestInvincible = true;
        Check(link.StartListening() == Error.Ok, "local socket ready");
        var file = System.IO.Path.Combine(OS.GetEnvironment("APPDATA"), "pair.txt");
        System.IO.File.WriteAllText(file, link.PairCode);
        await Until(() => link.Paired, 1800);
        await Until(() => !link.Paired, 1800);
        await Until(() => link.Paired, 1800);
        // 仅隔离探针模拟一次本地点击。试玩入口从不自动同意。
        await Until(() => b.PendingId.Length > 0, 900);
        Check(b.ApprovePending(b.PendingId), "game-side approval after reconnect");
        await Until(() => Alarm.LastTrigger == Companion, 240);
        Check(Throw.LastTarget.DistanceTo(Player.GlobalPosition) <= Throw.ScatterRadius + .01f,
            "socket dispatch triggers a real light at Yui and warns the player");
        await Until(() => !link.Paired, 900);
        link.StopListening();
        System.IO.File.WriteAllText(file, "");
        Check(b.PendingId.Length == 0 && !link.Listening, "socket cleanup");
    }

    private void Capture(string name)
    {
        if (DisplayServer.GetName() == "headless") return;
        RenderingServer.ForceDraw(false);
        using var image = GetViewport().GetTexture().GetImage();
        Check(image != null && image.SavePng("res://.godot/searchlight-check/" + name + ".png") == Error.Ok, "capture " + name);
    }

    private async Task CheckBridge()
    {
        var b = _preview.Bridge;
        var tasks = Companion.Tasks!;
        JsonElement Send(string request) => JsonSerializer.Deserialize<JsonElement>(b.HandleJson(request));
        JsonElement State() => Send("{\"op\":\"kuro_observe\"}");
        var state = State();
        var hazards = state.GetProperty("hazards");
        var n = Alarm.Beams.Count(l => l.Enabled);
        Check(hazards.GetProperty("avoid").GetArrayLength() == n && hazards.GetProperty("spots").GetArrayLength() == n,
            "selected lights supply matching live spots and exclusion zones");
        Check(!state.GetProperty("targets").EnumerateArray().Any(t => t.GetProperty("action").GetString() == "open_chest"),
            "unequipped companion cannot request a chest");
        Check(!Send("[").GetProperty("ok").GetBoolean(), "invalid JSON rejected");
        string Request(string id, string target) => JsonSerializer.Serialize(new {
            op = "kuro_task", session = b.SessionId, room = b.RoomId, version = b.ContextVersion, id,
            action = "open_chest", intent = "dispatch", target, confirmed = true
        });
        Capture("entrance");
        var light = Alarm.Beams.First(x => x.Enabled);
        var inside = light.SpotGlobalPosition;
        Check(!b.SimulateMove(inside, false), "NEKO autonomous destination in patrol rejected");
        Check(b.SimulateMove(inside, true) && b.PendingId != "" && !tasks.Active, "same point needs in-game dispatch approval");
        Check(!b.ApprovePending("not-this-request") && b.ApprovePending(b.PendingId), "only matching request can be approved");
        var order = b.ActiveId;
        b.Disconnected();
        Check(tasks.Active && tasks.Intent == P2MovementIntent.Dispatch && b.ActiveId == order, "accepted order survives disconnect");
        Check(tasks.TryCommand(P2TaskKind.Recall) && b.ActiveId == "", "local recall ends remote command");
        await Until(() => !tasks.Active);
        Check(b.SimulateMove(Companion.GlobalPosition, false), "safe autonomous request accepted");
        await Until(() => b.ActiveId == "");
        Check(b.SimulateMove(inside, true), "dispatch proposal waiting");
        string pending = b.PendingId;
        b.Disconnected();
        Check(!b.ApprovePending(pending), "unapproved proposal discarded on disconnect");
        var skills = tasks.Skills!;
        skills.AllowLoadoutChanges = true;
        Check(skills.EquipSlot(0,skills.SupportSkills.Single(s=>s.Handler is P2IntrusionSkillHandler).SkillId), "equip cracking in isolated sample");
        var target = State().GetProperty("targets").EnumerateArray().Single(t => t.GetProperty("action").GetString() == "open_chest");
        string request = Request("box", target.GetProperty("id").GetString()!);
        Check(Send(request).GetProperty("status").GetString() == "pending" && !tasks.Active, "model cannot grant its own permission");
        Chest.AllowCompanionOpen = false;
        Check(!b.ApprovePending("box") && !tasks.Active, "authorization checked again on original chest");
        Chest.AllowCompanionOpen = true;
        Check(Send(request).GetProperty("status").GetString() == "failed", "same id never resubmits");
        b.InvalidateContext();
        Check(Send(request).GetProperty("reason").GetString() == "stale_context", "expired room version rejected");
        _preview.ShowSweeps = false;
        Player.TestInvincible = true;
        Player.GlobalPosition = light.SpotGlobalPosition;
        await Frames(6);
        Capture("alarm");
        Check(Alarm.AlarmCount == 1, "real light triggers alarm");

        // 使用新房间版本重新观察。玩家留在入口侧，屏外代开须绑定实际宝箱和本次许可。
        var offscreen = State().GetProperty("targets").EnumerateArray().Single(t => t.GetProperty("action").GetString() == "open_chest");
        var open = Request("offscreen", offscreen.GetProperty("id").GetString()!);
        int opens = 0, drops = 0;
        Chest.Opened += () => opens++;
        Chest.DropSpawned += _ => drops++;
        Check(!GetViewportRect().HasPoint(Chest.GetGlobalTransformWithCanvas().Origin)
            && Send(open).GetProperty("status").GetString() == "pending" && b.ApprovePending("offscreen"),
            "confirmed external dispatch can reach the equipped off-screen chest in this room");
        var taskId = tasks.TaskId;
        Check(Send(open).GetProperty("status").GetString() == "accepted" && tasks.TaskId == taskId && !Chest.IsOpened,
            "accepted order is idempotent before arrival and does not grant the reward");
        await Until(() => !tasks.Active || Chest.IsOpened, 1100);
        Check(Chest.IsOpened && opens == 1 && drops > 0 && Alarm.Completed && Throw.PendingShots == 0
            && State().GetProperty("hazards").GetProperty("avoid").GetArrayLength() == 0,
            "actual remote open pays once and retires the alarm and all patrol routes");
        await Until(() => !tasks.Active, 2400);
        await Until(() => !Cover.Visible);
        Check(Alarm.Completed && !Cover.Visible, "room returns to normal lighting after successful payout");
        Check(Send(open).GetProperty("status").GetString() == "completed" && !tasks.Active && opens == 1,
            "remote task reports completion after collection and a replay never opens twice");
    }
}
