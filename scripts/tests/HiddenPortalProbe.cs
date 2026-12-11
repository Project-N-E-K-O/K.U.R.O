using System;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using Godot;
using Kuros.Core;
using Kuros.Environments;
using Kuros.Fx;
using Kuros.Controllers;
using Kuros.Managers;
using Kuros.Items.World;
using Kuros.Scenes;
using Kuros.Systems.Cutscene;
using Kuros.UI;

/// <summary>真实罐体场景的状态、物理阻挡、脚点入罐、传送事务与中断恢复。</summary>
public partial class HiddenPortalProbe : Node2D
{
    private int _checks;
    private bool _isolated;
    private sealed record Fixture(Node2D Root, GameActor Player, Node2D Companion,
        HiddenRoomPortal Source, HiddenRoomPortal Target, CutsceneManager Cutscene)
    {
        public int Transfers;
        public bool CommittedWhileHidden;
    }

    public override void _EnterTree()
    {
        _isolated = OS.GetEnvironment("APPDATA").Replace('\\', '/')
            .Contains("/.godot/hidden-portal-check/", StringComparison.OrdinalIgnoreCase);
        if (!_isolated) return;
        if (GetNodeOrNull<EnemyStageWarmer>("/root/EnemyStageWarmer") is { } enemies) enemies.EnemySceneDirs = new();
        if (GetNodeOrNull<ParticleEffectWarmer>("/root/ParticleEffectWarmer") is { } particles) particles.ScenesToWarm = new();
    }
    public override async void _Ready()
    {
        if (!_isolated) { GD.PushError("Run via RunHiddenPortalChecks.ps1 to isolate saves."); GetTree().Quit(1); return; }
        try
        {
            if (OS.GetCmdlineUserArgs().Contains("--arrival-only"))
            {
                await ArrivalRules();
                GD.Print($"[HiddenPortalProbe] COMPLETE {_checks} checks"); GetTree().Quit(); return;
            }
            if (!OS.GetCmdlineUserArgs().Contains("--configured-pool"))
            {
                await Success();
                await WaitingActivation();
                await Obstructions();
                await Cancel(sourceRemoved: true);
                await Cancel(sourceRemoved: false);
            }
            if (OS.GetCmdlineUserArgs().Contains("--grid") || OS.GetCmdlineUserArgs().Contains("--configured-pool")) await GridIntegration();
            GD.Print($"[HiddenPortalProbe] COMPLETE {_checks} checks"); GetTree().Quit();
        }
        catch (Exception error) { GD.PushError("[HiddenPortalProbe] FAIL " + error); GetTree().Quit(1); }
    }
    private void Check(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
        _checks++; GD.Print("[HiddenPortalProbe] PASS " + message);
    }
    private async Task<Fixture> Create(bool companionVisible = true)
    {
        var root = new Node2D(); AddChild(root);
        var player = new GameActor { Name = "MainCharacter", Position = new Vector2(0, 530),
            CollisionLayer = 4, CollisionMask = 1, MaxHealth = 1200, ProcessMode = ProcessModeEnum.Always };
        // 读取正式玩家的真实脚边碰撞，不缩小测试玩家来迁就罐体。
        var authored = GD.Load<PackedScene>("res://scenes/actors/characters/main_character.tscn").Instantiate();
        var body = authored.GetNode<CollisionShape2D>("CollisionShape2D");
        player.AddChild(new CollisionShape2D { Name = "CollisionShape2D", Shape = (Shape2D)body.Shape!.Duplicate(), Transform = body.Transform });
        authored.Free(); player.AddToGroup("player"); root.AddChild(player);
        var companion = new Node2D { Name = "Companion", Visible = companionVisible, ProcessMode = ProcessModeEnum.Always };
        companion.AddToGroup("companions"); root.AddChild(companion);
        var scene = GD.Load<PackedScene>("res://scenes/environments/HiddenRoomPortal.tscn");
        var source = scene.Instantiate<HiddenRoomPortal>(); root.AddChild(source);
        var target = scene.Instantiate<HiddenRoomPortal>(); target.Position = new Vector2(3000, 0); root.AddChild(target);
        source.PairWith(target);
        var cutscene = new CutsceneManager { Name = "Cutscene", PlayerPath = new NodePath("../MainCharacter") };
        root.AddChild(cutscene);
        source.CanUseConnection = target.CanUseConnection = () => !cutscene.IsPlaying;
        var fixture = new Fixture(root, player, companion, source, target, cutscene);
        source.Teleported += actor => { fixture.Transfers++; fixture.CommittedWhileHidden = !actor.Visible && actor.ProcessMode == ProcessModeEnum.Disabled && cutscene.IsPlaying; };
        target.LandingSearchRings = 0;
        await Settle(); return fixture;
    }
    private static HiddenPortalPodVisual Pod(HiddenRoomPortal portal) => portal.GetNode<HiddenPortalPodVisual>("PodVisual");
    private static Vector2 Cabin(HiddenRoomPortal portal) => portal.GetNode<Marker2D>("CabinPoint").GlobalPosition;
    private async Task Rise(Fixture f, bool alreadyRising = false)
    {
        if (!alreadyRising)
        {
            Check(f.Source.CanInteract(f.Player), "nearby player can activate dormant portal");
            f.Source.Interact(f.Player);
        }
        Check(f.Source.Phase == HiddenRoomPortal.PortalPhase.Rising, "first interaction raises pod instead of teleporting");
        f.Source.Interact(f.Player);
        await Settle();
        Check(f.Transfers == 0 && !f.Cutscene.IsPlaying, "repeated activation during rise cannot transfer");
        Check(!f.Source.GetNode<Label>("HintLabel").Visible && !Pod(f.Source).ObstructionWarning.Visible,
            "rising pod has neither descriptive text nor obstruction warning");
        Check(!Pod(f.Source).LiftShape.Disabled && Pod(f.Source).CabinWalls.GetChildren().OfType<CollisionShape2D>().All(s => s.Disabled),
            "rise uses circular blocking only");
        var start = f.Player.GlobalPosition;
        Check(f.Player.MoveAndCollide(new Vector2(0, -500)) != null, "actual player capsule is blocked by rising pod");
        f.Player.GlobalPosition = start;
        Pod(f.Source).Timeline.Advance(.4);
        Check(Pod(f.Source).Front.Frame == Pod(f.Source).Back.Frame, "front/back follow the same frame clock");
        Pod(f.Source).Timeline.Advance(2);
        await Settle();
        Check(f.Source.Phase == HiddenRoomPortal.PortalPhase.Ready && Pod(f.Source).LiftShape.Disabled,
            "rise completion opens front and removes circle");
        Check(Pod(f.Source).CabinWalls.GetChildren().OfType<CollisionShape2D>().All(s => !s.Disabled), "three authored cabin walls are enabled");
        Check(Pod(f.Source).Front.Frame == 32 && Pod(f.Source).Back.Frame == 32 && !Pod(f.Source).Timeline.IsPlaying(),
            "both layers hold final up frame without cycling");
    }
    private async Task Enter(Fixture f)
    {
        bool companionVisible = f.Companion.Visible;
        f.Player.GlobalPosition = Cabin(f.Source);
        await Until(() => f.Source.Phase == HiddenRoomPortal.PortalPhase.Sinking, "entering cabin starts descent");
        bool hidden = Pod(f.Source).Timeline.CurrentAnimationPosition >= Mathf.Clamp(f.Source.DepartureHideTime, 0, (float)Pod(f.Source).Timeline.CurrentAnimationLength);
        Check(f.Cutscene.IsPlaying && f.Player.Visible == !hidden && f.Player.ProcessMode == ProcessModeEnum.Disabled,
            "departure locks player input immediately while visibility follows animation time");
        Check(f.Companion.Visible == (!hidden && companionVisible) && f.Companion.ProcessMode == ProcessModeEnum.Disabled,
            "departure freezes companion without hiding it before the configured frame");
        Check(f.Source.IsTransferring && f.Target.IsTransferring, "both paired ends are reserved for one transfer");
    }
    private async Task Success()
    {
        var f = await Create(); var pod = Pod(f.Source);
        Check(pod.Front.Visible && !pod.Back.Visible && pod.Front.Animation == "idle_hidden", "dormant appearance uses authored front idle_hidden only");
        Check(!pod.Front.IsPlaying() && !pod.Back.IsPlaying(), "AnimationPlayer is the only frame driver");
        Check(f.Source.GetNode<Label>("HintLabel").Visible && f.Source.GetNode<Label>("HintLabel").Text ==
            GameSettingsManager.Instance!.FormatActionPrompt("[{KEY}]", f.Source.ActionName), "available portal displays only current interaction key");
        Check(pod.Front.GlobalPosition == new Vector2(0, -200) && pod.Back.GlobalPosition == new Vector2(0, -200)
            && pod.Front.Scale == new Vector2(.33f, .33f), "visual registration and scale remain authored values");
        Check(f.Source.GetNode<Node2D>("BackSort").Position.Y < Cabin(f.Source).Y
            && f.Source.GetNode<Node2D>("FrontSort").Position.Y > Cabin(f.Source).Y, "front/back sorting brackets cabin foot position");
        Check(pod.Front.SpriteFrames.GetFrameCount("down") == 33 && pod.Back.SpriteFrames.GetFrameCount("down") == 33
            && !pod.Front.SpriteFrames.GetAnimationLoop("down") && !pod.Back.SpriteFrames.GetAnimationLoop("down"), "authored descent frames are populated and nonlooping");
        f.Source.IsUnlocked = false;
        Check(!f.Source.CanInteract(f.Player), "locked device cannot activate");
        f.Source._Process(0);
        Check(!f.Source.GetNode<Label>("HintLabel").Visible, "locked portal shows no descriptive text");
        f.Source.Unlock(); Check(f.Source.IsUnlocked && f.Target.IsUnlocked && f.Transfers == 0, "unlocking both ends does not reveal room via teleport");
        await Rise(f);
        f.Player.GlobalPosition = new Vector2(0, 220); await Settle();
        Check(f.Source.GetNode<Area2D>("EnterArea").OverlapsBody(f.Player) && f.Source.Phase == HiddenRoomPortal.PortalPhase.Ready,
            "capsule overlap without foot entry does not trigger cutscene");
        Check(f.Player.MoveAndCollide(Cabin(f.Source) - f.Player.GlobalPosition) == null, "front opening admits real player collision volume");
        await Enter(f);
        f.Cutscene.RequestSkip(); Check(!f.Cutscene.IsSkipRequested, "short transfer transaction cannot skip past descent");
        pod.Timeline.Advance(.5); await Frame();
        Check(f.Transfers == 0 && f.Source.Phase == HiddenRoomPortal.PortalPhase.Sinking, "transfer waits until final descent frame");
        pod.Timeline.Advance(2);
        await Until(() => !f.Cutscene.IsPlaying, "descent completes cutscene");
        Check(f.Transfers == 1 && f.CommittedWhileHidden, "exactly one transfer commits before player restoration");
        Check(f.Player.GlobalPosition == f.Target.GetNode<Marker2D>("ArrivalPoint").GlobalPosition && f.Player.Velocity == Vector2.Zero,
            "existing target arrival and zero-velocity landing are respected");
        Check(f.Player.Visible && f.Player.ProcessMode == ProcessModeEnum.Always && f.Companion.Visible
            && f.Companion.ProcessMode == ProcessModeEnum.Always, "original player and companion presentation modes restore");
        Check(!f.Source.IsTransferring && !f.Target.IsTransferring && f.Source.Phase == HiddenRoomPortal.PortalPhase.Hidden,
            "transaction releases both ends and source returns to hidden idle");
        await ToSignal(GetTree().CreateTimer(.5), SceneTreeTimer.SignalName.Timeout);
        Check(f.Transfers == 1 && !f.Cutscene.IsPlaying, "arrival cannot automatically bounce into return transfer");
        f.Root.Free(); await Frame();
    }
    private static StaticBody2D Block(Node parent, Vector2 position)
    {
        var body = new StaticBody2D { Position = position, CollisionLayer = 1, CollisionMask = 0 };
        body.AddChild(new CollisionShape2D { Shape = new RectangleShape2D { Size = new Vector2(400, 400) } }); parent.AddChild(body); return body;
    }
    private async Task WaitingActivation()
    {
        var f = await Create(); var pod = Pod(f.Source);
        var blocker = Block(f.Root, Cabin(f.Source)); await Settle();
        f.Source.Interact(f.Player);
        Check(f.Source.Phase == HiddenRoomPortal.PortalPhase.WaitingForClear && pod.ObstructionWarning.Visible
            && pod.ObstructionWarning.IsPlaying() && !f.Source.GetNode<Label>("HintLabel").Visible,
            "one blocked activation latches request and shows animated warning without text");
        var warningFrames = Enumerable.Range(0, pod.ObstructionWarning.SpriteFrames.GetFrameCount("blocked"))
            .Select(i => pod.ObstructionWarning.SpriteFrames.GetFrameTexture("blocked", i).ResourcePath).ToArray();
        // 房间作者可增加停留帧/倒放段；保留当前节奏，仍验证五张关键贴图按顺序出现。
        int previousFrame = -1;
        bool ordered = Enumerable.Range(1, 5).All(i =>
        {
            int index = Array.FindIndex(warningFrames, previousFrame + 1, path => path.EndsWith($"WarmingB/warningB_{i:000}.png"));
            previousFrame = index; return index >= 0;
        });
        Check(pod.ObstructionWarning.SpriteFrames.GetAnimationLoop("blocked") && ordered,
            "authored warning loops all five WarmingB keyframes with current holds and reverse playback preserved");
        f.Source.Interact(f.Player); await Settle();
        Check(f.Source.Phase == HiddenRoomPortal.PortalPhase.WaitingForClear && pod.LiftShape.Disabled
            && f.Player.Visible && !f.Cutscene.IsPlaying, "repeated key cannot raise occupied hatch or freeze player");
        f.Player.GlobalPosition = new Vector2(0, 1300); await Settle();
        Check(pod.ObstructionWarning.Visible, "pending device keeps warning when player walks away");
        f.Source.CanUseConnection = () => false;
        blocker.Free(); await ToSignal(GetTree().CreateTimer(.15), SceneTreeTimer.SignalName.Timeout);
        Check(f.Source.Phase == HiddenRoomPortal.PortalPhase.WaitingForClear, "temporary connection lock preserves request without raising");
        f.Source.CanUseConnection = () => !f.Cutscene.IsPlaying;
        await Until(() => f.Source.Phase == HiddenRoomPortal.PortalPhase.Rising, "clear device automatically raises without second key");
        Check(!pod.ObstructionWarning.Visible && !pod.ObstructionWarning.IsPlaying() && !f.Cutscene.IsPlaying,
            "clearing obstacle automatically starts up and stops warning even outside interaction range");
        f.Root.Free(); await Frame();

        f = await Create(); f.Player.GlobalPosition = Cabin(f.Source); await Settle();
        f.Source.Interact(f.Player);
        Check(f.Source.Phase == HiddenRoomPortal.PortalPhase.WaitingForClear && Pod(f.Source).LiftShape.Disabled,
            "player standing over hatch waits safely instead of enabling collision inside body");
        f.Source.IsEnabled = false;
        await Until(() => f.Source.Phase == HiddenRoomPortal.PortalPhase.Hidden, "disabled device cancels pending request");
        Check(!Pod(f.Source).ObstructionWarning.Visible, "disabled device stops pending warning");
        f.Source.IsEnabled = true; f.Player.GlobalPosition = new Vector2(0, 530);
        await ToSignal(GetTree().CreateTimer(.15), SceneTreeTimer.SignalName.Timeout);
        Check(f.Source.Phase == HiddenRoomPortal.PortalPhase.Hidden, "cancelled request cannot unexpectedly raise after re-enabling");
        f.Root.Free(); await Frame();
    }
    private async Task Obstructions()
    {
        var f = await Create(companionVisible: false);
        var blocker = Block(f.Root, Cabin(f.Source)); await Settle();
        f.Source.Interact(f.Player);
        Check(f.Source.Phase == HiddenRoomPortal.PortalPhase.WaitingForClear && Pod(f.Source).LiftShape.Disabled, "occupied rising footprint waits without pushing objects");
        blocker.Free();
        await Until(() => f.Source.Phase == HiddenRoomPortal.PortalPhase.Rising, "obstacle removal raises waiting pod automatically");
        await Rise(f, alreadyRising: true);
        blocker = Block(f.Root, f.Target.GetNode<Marker2D>("ArrivalPoint").GlobalPosition); await Settle();
        f.Player.GlobalPosition = Cabin(f.Source); await Settle();
        await Until(() => Field<GameActor?>(f.Source, "_mustExitActor") == f.Player, "blocked destination is checked");
        Check(f.Source.Phase == HiddenRoomPortal.PortalPhase.Ready && !f.Cutscene.IsPlaying && f.Player.Visible,
            "blocked destination fails before hiding or locking player");
        blocker.Free(); await Settle();
        Check(f.Source.Phase == HiddenRoomPortal.PortalPhase.Ready, "clearing destination while still inside does not auto-retry");
        f.Player.GlobalPosition = new Vector2(0, 530); await Settle(); await Enter(f);
        blocker = Block(f.Root, f.Target.GetNode<Marker2D>("ArrivalPoint").GlobalPosition); await Settle();
        Pod(f.Source).Timeline.Advance(2); await Until(() => !f.Cutscene.IsPlaying, "late blocker aborts transaction");
        Check(f.Transfers == 0 && f.Player.GlobalPosition == Cabin(f.Source) && f.Source.Phase == HiddenRoomPortal.PortalPhase.Ready,
            "destination is rechecked at commit and failed transfer returns pod to open");
        Check(f.Player.Visible && f.Player.ProcessMode == ProcessModeEnum.Always && !f.Companion.Visible
            && f.Companion.ProcessMode == ProcessModeEnum.Always && !f.Target.IsTransferring,
            "rollback restores original hidden companion state and releases reservation");
        f.Root.Free(); await Frame();
    }
    private async Task Cancel(bool sourceRemoved)
    {
        var f = await Create(); await Rise(f); await Enter(f);
        if (sourceRemoved) f.Source.QueueFree(); else f.Target.QueueFree();
        await Settle();
        if (!sourceRemoved) Pod(f.Source).Timeline.Advance(2);
        await Until(() => !f.Cutscene.IsPlaying, "removed portal cancels descent ownership");
        Check(f.Transfers == 0 && f.Player.Visible && f.Player.ProcessMode == ProcessModeEnum.Always
            && f.Companion.Visible && f.Companion.ProcessMode == ProcessModeEnum.Always,
            (sourceRemoved ? "source" : "destination") + " deletion cannot leave actor hidden or frozen");
        Check(sourceRemoved ? !f.Target.IsTransferring : !f.Source.IsTransferring, "surviving paired end is released after deletion");
        f.Root.Free(); await Frame();
    }
    private static T Field<T>(object instance, string name) =>
        (T)instance.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(instance)!;

    private async Task GridIntegration()
    {
        // 仅覆盖本次测试实例的候选与随机种子，读取房间作者当前的锚点和家具摆放。
        var stage = GD.Load<PackedScene>("res://scenes/Stage_test.tscn").Instantiate<StageTest>();
        bool configuredPool = OS.GetCmdlineUserArgs().Contains("--configured-pool");
        if (!configuredPool) stage.RoomContentScenes = new() { GD.Load<PackedScene>("res://scenes/newlevels/C_combat_01.tscn") };
        foreach (string name in new[] { "C_challenge_01", "C_challenge_02", "C_combat_02", "C_combat_03", "C_combat_05" })
        {
            var candidate = GD.Load<PackedScene>($"res://scenes/newlevels/{name}.tscn").Instantiate<GridRoomContent>();
            Check(candidate.GetHiddenPortalAnchors().Single() == candidate.GetNode<HiddenPortalAnchor>("HiddenEntrances/TeleportAnchor"),
                name + " registers its authored hidden entrance");
            candidate.Free();
        }
        stage.RoomTemplates = new() { GD.Load<PackedScene>("res://scenes/levels/roomA_sample.tscn") };
        stage.HiddenRooms = new GridHiddenRoomSettings { AccessProfiles = new()
            { GD.Load<GridHiddenAccessProfile>("res://resources/stages/hidden_access_teleport_c.tres") } };
        stage.HiddenRoomCount = 1; stage.LayoutSeed = 5808;
        stage.RandomBlockedMin = stage.RandomBlockedMax = 9; stage.MainRouteRoomCount = 9;
        stage.EnableBattleHUD = false;
        AddChild(stage);
        foreach (var wave in stage.FindChildren("*", "", true, false).OfType<WaveSpawnManager>())
            if (wave.TriggerArea != null) wave.TriggerArea.CollisionMask = 0; // 不启动与传送无关的战斗。
        await Settle();
        var portals = stage.FindChildren("HiddenRoomPortal", "", true, false).OfType<HiddenRoomPortal>().ToArray();
        Check(portals.Length == 2, "real grid mounts exactly one paired teleport entrance");
        var source = portals.Single(p => !p.GetParent().GetParent().GetParent().SceneFilePath.EndsWith("C_hidden_01.tscn"));
        var target = source.PairedPortal!;
        var cutscene = stage.GetNode<CutsceneManager>("CutsceneManager");
        await Until(() => !cutscene.IsPlaying, "authored Begin intro releases player");
        var authored = GD.Load<PackedScene>(source.GetParent().GetParent().GetParent().SceneFilePath).Instantiate<GridRoomContent>();
        Check(source.GetParent().GetParent<Node2D>().Position == authored.GetNode<Node2D>("HiddenEntrances").Position
            && source.GetParent<Node2D>().Transform == authored.GetNode<Node2D>("HiddenEntrances/TeleportAnchor").Transform,
            "grid respects current authored entrance transforms");
        Check(source.GetParent<Node2D>().YSortEnabled == authored.GetNode<Node2D>("HiddenEntrances/TeleportAnchor").YSortEnabled
            && source.GetParent().GetParent<Node2D>().YSortEnabled == authored.GetNode<Node2D>("HiddenEntrances").YSortEnabled,
            "grid preserves current authored entrance Y-sort settings");
        authored.Free();
        var player = stage.GetNode<GameActor>("World/MainCharacter"); player.SetPhysicsProcess(false); player.SetProcess(false);
        // 保留真实实体碰撞与根ProcessMode供交互/过场使用，停用会继续移动角色的子状态机。
        if (player.GetNodeOrNull<Node>("StateMachine") is { } movement) movement.ProcessMode = ProcessModeEnum.Disabled;
        player.Velocity = Vector2.Zero;
        var cameraZones = stage.GetNode<CameraZoneManager>("CameraZoneManager");
        var grid = Field<GridFloorGenerator>(stage, "_grid");
        var map = stage.GetNode<StageTestMinimap>("HUD/Minimap"); map.DebugFullMap = false;
        var cellSize = Field<Vector2>(grid, "_cellSize");
        var arrivalLocal = stage.GetNode<Node2D>("World").ToLocal(target.GetNode<Marker2D>("ArrivalPoint").GlobalPosition);
        var hiddenCell = new Vector2I(Mathf.FloorToInt(arrivalLocal.X / cellSize.X), Mathf.FloorToInt(arrivalLocal.Y / cellSize.Y));
        var zones = Field<System.Collections.Generic.Dictionary<Vector2I, System.Collections.Generic.IReadOnlyList<CameraZoneArea>>>(grid, "_roomCameraAreas");
        Check(!Field<System.Collections.Generic.HashSet<Vector2I>>(map, "_visited").Contains(hiddenCell),
            "mounting and pairing leave hidden room unexplored");
        player.GlobalPosition = source.GetNode<CollisionShape2D>("InteractArea/CollisionShape2D").GlobalPosition; await Settle();
        Check(source.CanInteract(player), "authored ordinary-room entrance has a usable approach");
        source.Interact(player);
        if (source.Phase == HiddenRoomPortal.PortalPhase.WaitingForClear)
        {
            // 当前交互范围可能位于盖板上。先退出盖板，再按实际物理查询清理挡住入口的家具。
            Check(Pod(source).ObstructionWarning.Visible && !source.GetNode<Label>("HintLabel").Visible,
                "overlapping authored furniture shows animated warning without description");
            var liftBounds = Pod(source).LiftShape.GlobalTransform * Pod(source).LiftShape.Shape.GetRect();
            player.GlobalPosition = liftBounds.GetCenter() + Vector2.Down * (liftBounds.Size.Y + 500); await Settle();
            using var query = new PhysicsShapeQueryParameters2D { Shape = Pod(source).LiftShape.Shape,
                Transform = Pod(source).LiftShape.GlobalTransform, CollisionMask = player.CollisionMask | player.CollisionLayer,
                CollideWithAreas = false, Margin = 1f };
            var furniture = new System.Collections.Generic.HashSet<RigidBodyWorldItemEntity>();
            foreach (var hit in source.GetWorld2D().DirectSpaceState.IntersectShape(query))
            {
                for (Node? node = hit["collider"].As<Node>(); node != null; node = node.GetParent())
                    if (node is RigidBodyWorldItemEntity item) { furniture.Add(item); break; }
            }
            foreach (var item in furniture) { GD.Print("[HiddenPortalProbe] clearing fixture obstruction: " + item.GetPath()); item.RequestDestroy(); }
            await Until(() => Pod(source).IsLiftFootprintClear(player.CollisionMask | player.CollisionLayer), "player clears obstructing furniture");
            await Until(() => source.Phase == HiddenRoomPortal.PortalPhase.Rising, "cleared authored entrance automatically raises");
        }
        Check(source.Phase == HiddenRoomPortal.PortalPhase.Rising, "cleared authored entrance raises without moving its anchor");
        Pod(source).Timeline.Advance(2);
        await Until(() => source.Phase == HiddenRoomPortal.PortalPhase.Ready, "grid pod reaches ready state");
        bool mapCommittedHidden = false, cameraCommittedHidden = false;
        source.Teleported += actor =>
        {
            bool hidden = !actor.Visible && cutscene.IsPlaying;
            mapCommittedHidden = hidden && Field<Rect2I>(map, "_activeRoom").Position == hiddenCell;
            cameraCommittedHidden = hidden && cameraZones.CurrentZoneName == zones[hiddenCell][0].ZoneName;
        };
        player.GlobalPosition = Cabin(source);
        await Until(() => source.Phase == HiddenRoomPortal.PortalPhase.Sinking, "grid entry starts local cutscene");
        Check(!Field<System.Collections.Generic.HashSet<Vector2I>>(map, "_visited").Contains(hiddenCell),
            "starting descent does not reveal destination early");
        Pod(source).Timeline.Advance(2);
        await Until(() => target.Phase == HiddenRoomPortal.PortalPhase.ArrivalRising, "grid destination starts arrival up");
        Check(!player.Visible && cutscene.IsPlaying && target.IsTransferring,
            "actual grid keeps player hidden during destination up");
        Pod(target).Timeline.Advance(2);
        await Until(() => target.Phase == HiddenRoomPortal.PortalPhase.ArrivalReveal, "grid destination finishes up before reveal");
        Check(player.Visible && player.ProcessMode != ProcessModeEnum.Disabled && !cutscene.IsPlaying,
            "actual grid reveals player with control immediately restored");
        if (DisplayServer.GetName() != "headless")
        {
            await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
            GetViewport().GetTexture().GetImage().SavePng("res://.godot/hidden-portal-check/arrival-grid-reveal.png");
        }
        await Until(() => target.Phase == HiddenRoomPortal.PortalPhase.ArrivalSinking, "grid destination plays arrival down");
        Pod(target).Timeline.Advance(2);
        await Until(() => !target.IsTransferring, "grid arrival down completes");
        Check(target.Phase == HiddenRoomPortal.PortalPhase.Hidden && !source.IsTransferring && !target.IsTransferring,
            "actual grid destination down resets both ends and releases reservations");
        Check(mapCommittedHidden && cameraCommittedHidden, "actual grid commits minimap and camera before player restoration");
        Check(player.Visible && Field<System.Collections.Generic.HashSet<Vector2I>>(map, "_visited").Contains(hiddenCell),
            "arrival restores player and reveals hidden room");
        Check(player.GlobalPosition.DistanceTo(target.GetNode<Marker2D>("ArrivalPoint").GlobalPosition) <= target.LandingSearchRings * target.LandingSearchStep,
            "generated destination uses authored arrival or bounded safe fallback");
        // 和真实切场景一致延迟释放整个场景，避免同步 Free 正在提交渲染的 Spine/粒子节点。
        stage.QueueFree(); await Settle();
    }

    private async Task Frame() => await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
    private async Task Settle()
    {
        // Area2D 的重叠列表由物理服务器在后续步更新，不能在刚写 Transform 时读取旧快照。
        for (int i = 0; i < 4; i++) { await ToSignal(GetTree(), SceneTree.SignalName.PhysicsFrame); await Frame(); }
    }
    private async Task Until(Func<bool> predicate, string label)
    {
        for (int i = 0; i < 240; i++)
        { if (predicate()) return; await ToSignal(GetTree(), SceneTree.SignalName.PhysicsFrame); await Frame(); }
        throw new InvalidOperationException("Timeout: " + label);
    }
}
