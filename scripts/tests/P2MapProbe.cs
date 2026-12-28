using System.Linq;
using System.Threading.Tasks;
using Godot;
using Kuros.Companions;
using Kuros.Controllers;
using Kuros.Environments;
using Kuros.Managers;
using Kuros.Scenes;
using Kuros.Systems.Cutscene;
using Kuros.Systems.Stage;
using Kuros.UI;

public partial class P2TaskProbe
{
    private async Task CheckMapConsole()
    {
        await CheckElevatorRoomIcons();

        // 只覆盖本次 Stage_test 的内容池和入口类型，保留正式目录、房间坐标和家具。
        var stage = GD.Load<PackedScene>("res://scenes/Stage_test.tscn").Instantiate<StageTest>();
        foreach (var definition in stage.RoomCatalog!.Rooms.Where(d =>
            d.LayoutKind == RoomLayoutKind.Grid && d.RoomType == RoomType.Healing))
        {
            var content = GD.Load<PackedScene>(definition.ScenePath).Instantiate<GridRoomContent>();
            content.PrepareForGrid();
            Check(content.MapConsole is { Mode: CompanionInteractable2D.InteractionMode.Hold,
                    ActionPoint: Marker2D, Outline: not null } console
                && content.IsAncestorOf(console) && console.HighlightReceiver == console
                && console.IsAncestorOf(console.ActionPoint) && !console.FindChildren("*", "", true, false).OfType<CanvasLayer>().Any(),
                $"healing room keeps its own console without a private HUD after grid assembly: {definition.ScenePath}");
            content.Free();
        }
        stage.RoomContentScenes = new() { GD.Load<PackedScene>("res://scenes/newlevels/C_healing_01.tscn") };
        stage.RoomTemplates = new() { GD.Load<PackedScene>("res://scenes/levels/roomA_sample.tscn") };
        var policy = (GridHiddenRoomSettings)stage.HiddenRooms!.Duplicate();
        policy.AccessProfiles = new() { GD.Load<GridHiddenAccessProfile>("res://resources/stages/hidden_access_destroyable_c.tres") };
        stage.HiddenRooms = policy;
        stage.HiddenRoomCount = 1;
        stage.LayoutSeed = 5808;
        stage.RandomBlockedMin = stage.RandomBlockedMax = 9;
        stage.EnableBattleHUD = false;
        var map = stage.GetNode<StageTestMinimap>("HUD/Minimap");
        var mapScene = map.SceneFilePath;
        var smallFloor = new GridFloorConfig { Columns = 3, Rows = 3, RoomTemplates = stage.RoomTemplates };
        map.DebugFullMap = false;
        var world = stage.GetNode<Node2D>("World");
        var player = world.GetNode<SamplePlayer>("MainCharacter");
        var partner = world.GetNode<P2CompanionController>("P2");
        var commands = partner.GetNode<P2CommandController>("Commands");
        partner.GetNode<P2DialogueController>("AI_Dialogue").EnableHints = false;
        AddChild(stage);
        try
        {
            var nodes = stage.FindChildren("*", "", true, false);
            foreach (var trigger in nodes.OfType<CutsceneTrigger>()) trigger.CollisionMask = 0;
            foreach (var wave in nodes.OfType<WaveSpawnManager>())
                if (wave.TriggerArea != null) wave.TriggerArea.CollisionMask = 0;
            var rooms = nodes.OfType<GridRoomContent>().ToArray();
            var consoles = rooms.Select(r => r.MapConsole).OfType<FloorMapConsole>().ToArray();
            Check(!nodes.OfType<ActionProgressHUD>().Any(), "map hacking needs no extra HUD");
            map.BeginHack(consoles[0]);
            map.ReportHack(consoles[0], .75f);
            map.CancelHack(consoles[0]);
            map.BeginHack(consoles[1]);
            map.ReportHack(consoles[1], .25f);
            map.CancelHack(consoles[0]);
            await Frames(15);
            Check(!map.ReportHack(consoles[0], 1) && !map.TryRevealFloor(consoles[0])
                && map.ShowingHack && map.HackProgress == .25f,
                "new progress survives stale updates, release and pending zoom-out");
            map.CancelHack(consoles[1]);
            await Until(() => !map.PresentingReveal);
            Check(!map.ShowingHack && map.HackProgress == 0, "cancel clears the LCD readout");
            var hidden = rooms.Single(r => stage.RoomCatalog!.Rooms.Any(d =>
                d.ScenePath == r.SceneFilePath && d.RoomType == RoomType.Hidden));
            var walls = nodes.OfType<DestructibleWall>().ToArray();
            Check(consoles.Length > 1 && walls.Length > 0 && walls.All(w => !w.IsOpen),
                "real floor mounts repeated healing consoles and a sealed hidden room");
            var panel = consoles[0];
            var other = consoles.MaxBy(c => c.GlobalPosition.DistanceSquaredTo(panel.GlobalPosition))!;
            panel.Name = "RenamedPanel";
            rooms.Single(r => r.MapConsole == panel).Scale *= .96f;
            Check(RoomScope2D.TryResolve(panel, out var scope) && scope != null, "console belongs to a generated room");
            // 本次仅使用单格样板，按装配后的实际房间范围读取网格坐标。
            var cellSize = scope!.Bounds.Size;
            Vector2I Cell(Node2D node) => (Vector2I)(world.ToLocal(node.GlobalPosition) / cellSize).Floor();
            var hiddenCell = Cell(hidden);
            bool HiddenCellPainted()
            {
                var pixelCenter = hiddenCell * map.GridPitch + Vector2I.One * (map.GridPitch / 2);
                return !map.GridImage!.GetPixelv(pixelCenter).IsEqualApprox(map.BackgroundColor);
            }
            var farCell = Cell(other);
            var approach = panel.Point.Lerp(scope.ToGlobal(scope.Bounds.GetCenter()), .65f);
            player.SetPhysicsProcess(false);
            player.GlobalPosition = approach;
            partner.SnapToPlayer();
            await Frames(5);
            var camera = world.GetNode<CameraFollow>("Camera2D");
            camera.SnapToTarget();
            camera.ForceUpdateScroll();
            var edge = new[] { Vector2I.Left, Vector2I.Right, Vector2I.Up, Vector2I.Down }
                .Select(offset => hiddenCell + offset).First(cell => cell != farCell && !map.HasVisited(cell));
            var tasks = partner.Tasks!;
            var skills = tasks.Skills!;
            var intrusion = skills.SupportSkills.Single(s => s.Handler is P2IntrusionSkillHandler);
            skills.AllowLoadoutChanges = true;
            void Equip(string branch)
            {
                skills.Progression = new() { Skills = new() { intrusion.CreateSkill(branch) } };
                Check(skills.EquipSlot(0, "") && skills.EquipSlot(0, intrusion.SkillId), "equip intrusion " + branch);
            }
            bool Order(FloorMapConsole target) => tasks.TryCommand(target.Kind, target: target);
            Check(tasks.CanCommand && map.HasVisited(Cell(panel)) && !map.ShowsRoomIcon(hiddenCell)
                && !map.ShowsRoomIcon(farCell) && !map.ShowsWallSegments(hiddenCell, edge),
                "entering a healing room keeps remote rooms and hidden entrances concealed");
            Check(!HiddenCellPainted(), "the undiscovered room is blank on the LCD");
            Check(!Order(panel), "no map orders without an equipped branch");
            Equip("");
            Check(!Order(panel), "base intrusion cannot reveal the map");
            Equip(intrusion.Branches.Single(b => b.OverrideHandler is P2IntrusionSkillHandler { AllowChallengeRefresh: true }).Id);
            Check(!Order(panel), "challenge refresh cannot reveal the map");
            Equip("map");
            Check(tasks.Cracking is { AllowMapReveal: true, AllowChallengeRefresh: false } && !Order(other),
                "map form is distinct from challenge refresh and rejects another room's console");
            Check(Mathf.IsEqualApprox(panel.HackSeconds, 3), "production map console has a three-second hack");
            var originalSeconds = panel.HackSeconds;
            panel.HackSeconds = .8f;
            bool Charging() => tasks.Stage == P2TaskStage.Holding && panel.Holder == partner;
            bool Interrupted() => !map.FloorRevealed && panel.Holder == null && !map.ShowingHack;
            async Task Start()
            {
                partner.GlobalPosition = approach;
                partner.ResetMovement();
                commands.VirtualCursor = panel.GetGlobalTransformWithCanvas().Origin;
                Input.ActionPress(commands.ActionName);
                await Frames(2);
                Input.ActionRelease(commands.ActionName);
                await Frames(2);
                Check(tasks.Active && tasks.Kind == panel.Kind && tasks.OrderPosition.IsEqualApprox(panel.GlobalPosition)
                    && !map.FloorRevealed && !Charging(),
                    $"short press selects the actual console before hacking ({tasks.Kind}, {tasks.Stage}, {tasks.OrderPosition}, expected {panel.GlobalPosition})");
                await Until(Charging);
                Check(map.ShowingHack && map.HackProgress < .15f && !map.FloorRevealed,
                    "arrival starts a fresh progress bar");
                await Until(() => map.HackProgress >= .25f);
            }
            await Start();
            Check(tasks.TryCommand(P2TaskKind.Recall), "recall interrupts the console");
            await Until(() => !tasks.Active);
            Check(Interrupted(), "recall discards unfinished progress");
            await Start();
            partner.TakeDamage(1);
            Check(partner.IsHit && !partner.IsStunned && !tasks.CanCommand, "console interruption uses the normal hit reaction");
            await Until(() => !partner.IsHit && !tasks.Active);
            Check(Interrupted(), "damage interrupts the hack without a reveal");
            await Start();
            Check(skills.EquipSlot(0, ""), "remove map branch during hacking");
            await Until(() => !tasks.Active);
            Check(Interrupted(), "unequipping releases the console");
            Equip("map");
            await Start();
            player.GlobalPosition = other.Point;
            await Until(() => !tasks.Active);
            Check(Interrupted(), "leaving the room resets the hack");
            var temporary = consoles.First(c => c != panel && c != other);
            player.GlobalPosition = temporary.Point;
            partner.SnapToPlayer();
            await Frames(3);
            Check(Order(temporary), "another room accepts a new order on its own console");
            await Until(() => temporary.Holder == partner);
            temporary.QueueFree();
            await Frames(3);
            Check(!tasks.Active && !map.FloorRevealed && !IsInstanceValid(temporary)
                && !map.ShowingHack && other.Holder == null && panel.Holder == null, "unloading a console drops the order without retargeting");
            panel.HackSeconds = originalSeconds;
            player.GlobalPosition = approach;
            partner.SnapToPlayer();
            await Frames(5);
            camera.SnapToTarget();
            camera.ForceUpdateScroll();
            await Until(() => !map.PresentingReveal);
            var original = map.GetGlobalTransformWithCanvas();
            var visited = rooms.Where(r => map.HasVisited(Cell(r))).ToHashSet();
            await Start();
            await Until(() => map.HackProgress >= .5f);
            var expanded = map.GetGlobalTransformWithCanvas();
            var progressCenter = expanded * (map.Size * .5f);
            Vector4 Focus() => ((ShaderMaterial)map.Material).GetShaderParameter("active_area").AsVector4();
            Check(map.ShowingHack && progressCenter.DistanceTo(map.GetViewportRect().GetCenter()) < 2
                && expanded.Scale.X > original.Scale.X && Focus() == Vector4.Zero,
                "the centered map LCD shows progress without room focus");
            if (DisplayServer.GetName() != "headless") SavePreview("map-hacking");
            var cells = rooms.Select(Cell).ToArray();
            var known = cells.Where(map.ShowsRoomIcon).ToArray();
            var unknown = cells.Except(known).OrderBy(c => c.Y).ToArray();
            Check(known.Length > 0 && unknown.Contains(hiddenCell) && unknown.First().Y < unknown.Last().Y,
                "fixture has known rooms and unrevealed rooms on different rows");
            await Until(() => map.FloorRevealed, 500);
            Check(map.ShowingHack && map.HackProgress == 1 && map.GetGlobalTransformWithCanvas().IsEqualApprox(expanded),
                "completion stays on the same expanded LCD");
            await Frames(2);
            if (DisplayServer.GetName() != "headless") SavePreview("map-complete");
            float ScanY() => ((ShaderMaterial)map.Material).GetShaderParameter("scan_y").AsSingle();
            Check(map.Scanning && ScanY() < 0 && known.All(c => map.RoomOpacity(c) == 1)
                && unknown.All(c => !map.ShowsRoomIcon(c)) && !map.ShowsWallSegments(hiddenCell, edge)
                && !tasks.Active && !Order(panel), "zoom retains the previous map while committing the hack once");
            await Until(() => ScanY() >= 0);
            Check(!map.ShowingHack && Focus() != Vector4.Zero && map.GetGlobalTransformWithCanvas().IsEqualApprox(expanded),
                "scan restores room focus without a second zoom");
            var center = map.GetGlobalTransformWithCanvas() * (map.Size * .5f);
            Check(map.PresentingReveal && center.DistanceTo(map.GetViewportRect().GetCenter()) < 2
                && map.Scale.X > original.Scale.X, "revealed map enlarges at the viewport center");
            if (DisplayServer.GetName() != "headless") SavePreview("map-scan-start");
            float startY = ScanY();
            await Until(() => map.RoomOpacity(unknown.First()) is > 0 and < 1);
            Check(ScanY() > startY && map.RoomOpacity(unknown.Last()) == 0 && known.All(c => map.RoomOpacity(c) == 1),
                "only swept rooms fade in and previously visible rooms stay solid");
            await Until(() => ScanY() > map.Size.Y * .55f);
            Check(map.RoomOpacity(unknown.First()) == 1 && map.RoomOpacity(unknown.Last()) == 0,
                "the upper rooms are visible before the lower rooms");
            if (DisplayServer.GetName() != "headless")
            {
                SavePreview("map-scan");
                CheckRenderedMapFrame(map);
            }
            await Until(() => !map.Scanning);
            Check(ScanY() < 0 && map.PresentingReveal && cells.All(c => map.RoomOpacity(c) == 1),
                "the complete map remains on screen after the scan and final fade");
            if (DisplayServer.GetName() != "headless") SavePreview("map-revealed");
            Check(!map.DebugFullMap && rooms.All(r => map.ShowsRoomIcon(Cell(r))) && map.ShowsWallSegments(hiddenCell, edge)
                && !map.HasVisited(hiddenCell) && rooms.All(r => map.HasVisited(Cell(r)) == visited.Contains(r))
                && walls.All(w => !w.IsOpen), "reveal shows every room and wall without exploring or unlocking them");
            Check(!tasks.Active && panel.Holder == null && !map.ShowingHack
                && !Order(panel) && !map.TryRevealFloor(), "successful hacking ends the task and cannot repeat");
            await Until(() => !map.PresentingReveal);
            Check(map.GetGlobalTransformWithCanvas().IsEqualApprox(original), "map returns to its original size and position");
            Check(HiddenCellPainted() && !map.HasVisited(hiddenCell), "the compact LCD retains the revealed unvisited room");
            player.GlobalPosition = other.Point;
            partner.SnapToPlayer();
            await Frames(3);
            Check(tasks.CanCommand && !Order(other), "a second console on the same floor is spent too");
        }
        finally
        {
            Input.ActionRelease(commands.ActionName);
            stage.QueueFree();
            await Frames(3);
        }

        await CheckGridMinimapInstances(mapScene, smallFloor);
    }

    private async Task CheckElevatorRoomIcons()
    {
        // 使用酒店的正式目录和规划器，离树预览，不触发出击或楼层装配。
        var hotel = GD.Load<PackedScene>("res://scenes/Stage_hotel.tscn").Instantiate();
        var panel = GD.Load<PackedScene>("res://scenes/ui/ElevatorSelectionPanel.tscn").Instantiate<ElevatorSelectionPanel>();
        var map = GD.Load<PackedScene>("res://scenes/ui/hud/GridMinimap.tscn").Instantiate<StageTestMinimap>();
        AddChild(panel);
        try
        {
            var generator = hotel.GetNode<StageGeneratorManager>("StageGeneratorManager");
            generator.RandomSeed = 42;
            var plans = hotel.GetNode<StageSession>("StageSession").AllConfigs
                .Where(config => config.Floor == 2).Select(config => generator.CreatePlan(config)!).ToArray();
            var grid = plans.First(plan => plan.GridLayout != null);
            var rooms = grid.GetElevatorPreview().ToArray();
            Check(rooms.Select(r => r.Type!.Value).SequenceEqual(grid.GridLayout!.MainRouteDefinitions.Select(r => r.RoomType))
                && grid.GridLayout.MainRouteCellCounts.Sum() > rooms.Length,
                "the elevator lists each main-route room once even when it occupies multiple cells");
            var icons = map.IconSet!;
            Check(icons != null && panel.IconSet == icons && icons.Textures.Distinct().Count() == 7,
                "the elevator and minimap load the same seven room icons");
            // 专属图标为可选配置，测试只替换预览副本，正式目录可全部使用共享图标。
            var regular = plans.First(p => p.GridLayout == null).GetElevatorPreview().Last() with { Icon = null };
            var special = regular with { Icon = icons!.ChallengeIcon };
            Check(panel.ResolveIcon(special) == (special.Icon, Colors.White),
                "a catalog override retains its original texture and color");
            Check(panel.ResolveIcon(regular) == (icons.BossIcon, panel.RouteInk),
                "a linear exit without an override uses the tinted shared boss icon");
            panel.Open(plans);
            await Frames(4);
            RichTextLabel[] Routes() => panel.FindChildren("*", "RichTextLabel", true, false).Cast<RichTextLabel>().ToArray();
            var routes = Routes();
            Check(!routes[System.Array.IndexOf(plans, grid)].GetParsedText().Contains('×')
                && !grid.DescribeRoute().Contains("格）"),
                "grid icons and route descriptions omit cell counts");
            Check(routes.Length == plans.Length && routes.Zip(plans).All(pair =>
                pair.First.GetParent<Button>().TooltipText == pair.Second.DescribeRoute()
                && pair.First.GetContentHeight() + pair.First.Position.Y <= pair.First.GetParent<Button>().Size.Y),
                "route cards contain the complete preview and keep their readable tooltips");
            if (DisplayServer.GetName() != "headless") SavePreview("elevator-icons");

            var boss = generator.CreatePlan(GD.Load<StageConfig>("res://resources/stages/stage_5.tres"))!;
            var hidden = grid with { Config = new StageConfig { IsHiddenFloor = true } };
            var challenges = grid with { RoomTypes = new[] { RoomType.Challenge, RoomType.Challenge },
                RoomNames = new[] { "", "" }, RoomIcons = new Texture2D?[] { null, null } };
            panel.Open(new[] { challenges, hidden, boss });
            await Frames(3);
            routes = Routes();
            Check(routes[0].GetParsedText().Contains('→') && challenges.DescribeRoute() == "挑战 → 挑战",
                "two distinct challenge rooms remain separate in the preview");
            Check(routes[1].GetParsedText() == "？？？" && panel.ResolveIcon(hidden.GetElevatorPreview().Single()).Icon == null
                && boss.GetElevatorPreview().Single().Type == RoomType.BossCore,
                "hidden floors never expose shared icons and the boss route still collapses to its core");
            panel.IconSet = null;
            panel.Open(new[] { challenges });
            await Frames(2);
            Check(string.Concat(Routes().Single().GetParsedText().Where(c => !char.IsWhiteSpace(c))) == "挑战→挑战"
                && panel.ResolveIcon(special).Icon == special.Icon,
                "missing shared icons retain text and do not disable room-specific artwork");
        }
        finally
        {
            panel.Close();
            panel.Free();
            map.Free();
            hotel.Free();
        }
    }

    private void CheckRenderedMapFrame(StageTestMinimap map)
    {
        // 复用同一放大位置的两张截图，沿两侧外壳采样。避开透明圆角，覆盖扫描线所在高度。
        using var progress = Image.LoadFromFile("res://.godot/p2-check/map-hacking.png");
        using var scan = Image.LoadFromFile("res://.godot/p2-check/map-scan.png");
        var viewport = map.GetViewportRect();
        var scale = (Vector2)scan.GetSize() / viewport.Size;
        var transform = map.GetGlobalTransformWithCanvas();
        var width = ((ShaderMaterial)map.Material).GetShaderParameter("frame_width").AsSingle();
        Vector2I Pixel(Vector2 local) => (Vector2I)((transform * local - viewport.Position) * scale).Floor();
        int rows = Mathf.CeilToInt((transform.Y * scale).Length() * map.Size.Y * .5f);
        var samples = (from inset in new[] { width * .25f, width * .75f }
                       from x in new[] { inset, map.Size.X - inset }
                       from row in Enumerable.Range(0, rows)
                       let y = map.Size.Y * (.25f + .5f * row / rows)
                       select Pixel(new Vector2(x, y))).ToArray();
        Check(samples.Select(scan.GetPixelv).Distinct().Skip(1).Any() &&
            samples.All(p => progress.GetPixelv(p).IsEqualApprox(scan.GetPixelv(p))),
            "the shaded frame stays visible and unchanged between hacking and the reveal scan");
    }

    private async Task CheckGridMinimapInstances(string mapScene, GridFloorConfig smallFloor)
    {
        // 走正式 Mount 的自建 HUD 路径，仅使用已加载的几何样板，避免再启动一次房间玩法。
        var world = new Node2D();
        AddChild(world);
        var player = new CharacterBody2D();
        player.AddChild(new CollisionShape2D { Name = "CollisionShape2D", Shape = new CircleShape2D() });
        world.AddChild(player);
        var zones = new CameraZoneManager { Player = player, TargetCamera = new Camera2D() };
        world.AddChild(zones.TargetCamera);
        world.AddChild(zones);
        var grid = new GridFloorGenerator(smallFloor, 1,
            new GridFloorGenerator.RoomSources(System.Array.Empty<GridFloorGenerator.RoomSource>(), RequireEndpoints: false));
        Check(grid.TryPlan(player, out var error), $"plan isolated minimap floor {error}");
        grid.Mount(world, player, zones);
        var mounted = FindChildren("*", "", true, false).OfType<StageTestMinimap>().Single();
        Check(mapScene == "res://scenes/ui/hud/GridMinimap.tscn" && mounted.SceneFilePath == mapScene && !mounted.DebugFullMap,
            "hotel and Stage_test use the same minimap scene without sharing the debug override");

        var host = new CanvasLayer { Scale = new Vector2(.8f, .95f), Rotation = .12f };
        AddChild(host);
        var reusable = GD.Load<PackedScene>(mapScene).Instantiate<StageTestMinimap>();
        reusable.Name = "AlternateDisplay";
        host.AddChild(reusable);
        await CheckMinimapPixels(reusable, mounted);
        var begin = Vector2I.Zero;
        var end = Vector2I.Right;
        void Configure() => reusable.Configure(new Vector2I(2, 1), begin, end, new[] { begin, end },
            System.Array.Empty<(Vector2, Vector2, Vector2I, Vector2I)>(),
            new System.Collections.Generic.Dictionary<Vector2I, (Rect2I, RoomDefinition?)>
            {
                [begin] = (new Rect2I(begin, Vector2I.One), null),
                [end] = (new Rect2I(end, Vector2I.One), null)
            }, System.Array.Empty<(Vector2I, Vector2I)>());
        Configure();
        var before = reusable.GetGlobalTransformWithCanvas();
        Check(mounted.Size != reusable.Size && mounted.Material is ShaderMaterial && reusable.Material is ShaderMaterial
            && mounted.Material != reusable.Material, "differently sized LCD maps have independent shader parameters");
        reusable.DebugFullMap = true;
        Check(!reusable.FloorRevealed && !reusable.HasVisited(end), "debug visibility does not grant map progress");
        reusable.DebugFullMap = false;
        Check(reusable.TryRevealFloor(), "initial reveal succeeds");
        await Until(() => (reusable.GetGlobalTransformWithCanvas() * (reusable.Size * .5f))
            .DistanceTo(reusable.GetViewportRect().GetCenter()) < 2);
        Check(!mounted.FloorRevealed && !mounted.PresentingReveal, "a transformed map centers independently of the hotel map");
        Configure();
        Check(!reusable.FloorRevealed && !reusable.PresentingReveal && reusable.GetGlobalTransformWithCanvas().IsEqualApprox(before)
            && !reusable.HasVisited(end), "reconfiguration resets only this floor and cancels map presentation");
        Check(mounted.TryRevealFloor() && reusable.TryRevealFloor(), "both maps can reveal independently");
        await Until(() => ((ShaderMaterial)reusable.Material).GetShaderParameter("scan_y").AsSingle() > 0);
        reusable.Hide();
        Check(!reusable.PresentingReveal && !reusable.Scanning && reusable.FloorRevealed && mounted.Scanning
            && ((ShaderMaterial)reusable.Material).GetShaderParameter("scan_y").AsSingle() < 0
            && reusable.GetGlobalTransformWithCanvas().IsEqualApprox(before), "hiding one map restores only its layout");
        grid.Clear();
        Check(!IsInstanceValid(mounted) && IsInstanceValid(reusable) && reusable.FloorRevealed,
            "clearing a floor mid-reveal frees only its own map");
        host.Free();
        world.Free();
    }

    private async Task CheckMinimapPixels(StageTestMinimap map, StageTestMinimap peer)
    {
        // 上排为横跨两格的入口，左下房间有两个偏心门。其中一个门洞比一个点距还窄。
        var dimensions = new Vector2I(2, 2);
        var entry = Vector2I.Zero;
        var left = Vector2I.Down;
        var right = Vector2I.One;
        map.Configure(dimensions, entry, right, new[] { entry, Vector2I.Right, left, right },
            new (Vector2, Vector2, Vector2I, Vector2I)[]
            {
                (new(0, 1), new(.20f, 1), entry, left),
                (new(.21f, 1), new(1, 1), entry, left),
                (new(1, 1), new(2, 1), Vector2I.Right, right),
                (new(1, 1), new(1, 1.66f), left, right),
                (new(1, 1.84f), new(1, 2), left, right)
            },
            new System.Collections.Generic.Dictionary<Vector2I, (Rect2I, RoomDefinition?)>
            {
                [entry] = (new Rect2I(entry, new Vector2I(2, 1)), null),
                [left] = (new Rect2I(left, Vector2I.One), null),
                [right] = (new Rect2I(right, Vector2I.One), null)
            }, new[] { (entry, left), (left, right) });
        map.DebugFullMap = true;
        await Frames(2);
        var icons = map.IconSet;
        Check(icons != null && icons == peer.IconSet && icons.Textures.All(icon => icon != null),
            "both minimaps reference one complete room icon set");
        int side = icons!.Textures.OfType<Texture2D>().Max(t => Mathf.Max(t.GetWidth(), t.GetHeight()));
        int pitch = map.GridPitch;
        Check(map.AutoGrid && pitch == side + map.IconPadding * 2 + map.WallPixels &&
            map.GridSize == dimensions * pitch + Vector2I.One * map.WallPixels,
            "auto pitch uses the icon regions and counts shared walls once");
        var image = map.GridImage;
        Check(image != null && image.GetSize() == map.GridSize && image != peer.GridImage,
            "logical pixel buffers are sized per minimap instance");
        bool IsWall(int x, int y) => image!.GetPixel(x, y).IsEqualApprox(map.BorderColor);
        var interior = Enumerable.Range(1, pitch - 1);
        var topGap = interior.Where(i => !IsWall(i, pitch)).ToArray();
        var sideGap = interior.Where(i => !IsWall(pitch, pitch + i)).ToArray();
        Check(topGap.Length > 0 && topGap.All(i => i < pitch / 2) &&
            sideGap.Length > 0 && sideGap.All(i => i > pitch / 2),
            "both off-center passages remain open, including a subpixel opening");
        Check(interior.All(i => IsWall(pitch + i, pitch) && !IsWall(pitch, i)),
            "a sealed edge stays continuous and a two-cell room has no interior partition");

        var size = map.Size;
        var otherSize = peer.GridSize;
        map.PixelsPerCell = pitch + 4;
        map.AutoGrid = false;
        map.WallPixels = 2;
        map.PixelGap = .19f;
        map.PixelIrregularity = .32f;
        await Frames(2);
        var manual = map.PixelsPerCell;
        Check(map.GridPitch == manual && map.GridImage!.GetSize() == dimensions * manual + Vector2I.One * 2 &&
            map.Size.IsEqualApprox(size) && peer.GridSize == otherSize && peer.AutoGrid,
            "manual pixel density updates this display without resizing the panel or another map");
        var lcd = (ShaderMaterial)map.Material;
        Check(Mathf.IsEqualApprox(lcd.GetShaderParameter("pixel_gap").AsSingle(), map.PixelGap) &&
            Mathf.IsEqualApprox(lcd.GetShaderParameter("pixel_irregularity").AsSingle(), map.PixelIrregularity),
            "the LCD material picks up live changes to gap and irregularity");
        var shared = map.GridImage!;
        int sampleX = manual + manual / 2;
        Check(Enumerable.Range(manual - 1, 4).Select(y => shared.GetPixel(sampleX, y).IsEqualApprox(map.BorderColor))
                .SequenceEqual(new[] { false, true, true, false }),
            "a shared two-pixel wall occupies exactly two rows");
        map.PixelsPerCell = pitch - 2;
        await Frames(2);
        Check(map._GetConfigurationWarnings().Length > 0 && map.GridPitch == map.PixelsPerCell,
            "undersized manual grid reports an Inspector warning and keeps its selected density");
        map.AutoGrid = true;
        map.WallPixels = 1;
        map.DebugFullMap = false;
        map.IconPadding++;
        await Frames(2);
        Check(map.GridPitch == pitch + 2 && map._GetConfigurationWarnings().Length == 0,
            "automatic density accounts for both icon margins and clears the manual warning");
        map.IconPadding--;
        await Frames(2);
        Check(map.GridPitch == pitch && !map.FloorRevealed && !map.HasVisited(left) && map.HasVisited(Vector2I.Right),
            "auto mode restores the grid without changing real exploration");

        if (DisplayServer.GetName() == "headless") return;
        // 非对称遮罩验证图标保持一像素对一颗粒，并在整间跨格房间中居中。
        using var mask = Image.CreateEmpty(9, 9, false, Image.Format.Rgba8);
        mask.Fill(Colors.Transparent);
        mask.SetPixel(0, 1, Colors.White);
        mask.SetPixel(8, 7, Colors.White);
        using var texture = ImageTexture.CreateFromImage(mask);
        using var localIcons = new RoomIconSet { EntranceIcon = texture };
        map.IconSet = localIcons;
        await Frames(2);
        int small = map.GridPitch;
        Check(small == mask.GetWidth() + 2 * map.IconPadding + map.WallPixels && map.Size.IsEqualApprox(size)
            && peer.IconSet == icons && peer.GridSize == otherSize,
            "replacing one map's icon set with a 9x9 mask leaves the other map unchanged");
        var center = new Vector2I(small, small / 2);
        bool Ink(int dx, int dy)
        {
            var pixel = map.GridImage!.GetPixelv(center + new Vector2I(dx, dy));
            // CPU 图像是 RGBA8，允许混色后一个色阶的舍入误差。
            return Mathf.Abs(pixel.R - map.ActiveInk.R) < .005f && Mathf.Abs(pixel.G - map.ActiveInk.G) < .005f &&
                Mathf.Abs(pixel.B - map.ActiveInk.B) < .005f;
        }
        Check(Ink(-4, -3) && Ink(4, 3) && !Ink(-3, -3) && !Ink(0, 0),
            "the icon is drawn once across a wide room at its exact unscaled pixel offsets");
        using var crop = new AtlasTexture { Atlas = texture, Region = new Rect2(0, 0, 7, 7) };
        localIcons.EntranceIcon = crop;
        await Frames(2);
        Check(map.GridPitch == small - 2, "editing a slot refreshes the automatic pitch");
        crop.Region = new Rect2(0, 0, 5, 5);
        await Frames(2);
        Check(map.GridPitch == small - 4, "editing a shared atlas region refreshes the automatic pitch");
        map.IconSet = icons;
        await Frames(2);
        Check(map.GridPitch == pitch && map.GridImage!.GetSize() == map.GridSize,
            "returning to the shared icon set restores the original pixel buffer");
    }
}
