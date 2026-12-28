using Godot;
using Kuros.Actors.Heroes;
using Kuros.Companions;
using Kuros.Environments;
using Kuros.Scenes;
using Kuros.Systems.Puzzles;
using Kuros.Tests;
using System;
using System.Linq;
using System.Threading.Tasks;
using RoomKind = Kuros.Tests.ChallengeRoomPreview.Kind;

public partial class PitChallengeProbe : Node2D
{
    private const string CrossingPath = "res://scenes/newlevels/C_challenge_04.tscn";
    private int _checks;
    private ChallengeRoomPreview _preview = null!;
    private ChallengeTrial Trial => _preview.Trial;
    private SamplePlayer Player => Trial.Player;
    private PlayerFallController Fall => Player.GetChildren().OfType<PlayerFallController>().Single();
    private bool Rendered => DisplayServer.GetName() != "headless";
    private void Check(bool ok, string message)
    {
        if (!ok) throw new InvalidOperationException(message);
        GD.Print("[PitChallenge] PASS " + message);
        _checks++;
    }

    private async Task Frames(int count = 1)
    {
        for (int i = 0; i < count; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
    }

    private async Task Until(Func<bool> condition, int limit = 300)
    {
        for (int i = 0; i < limit && !condition(); i++) await Frames();
        if (!condition()) throw new TimeoutException(!IsInstanceValid(_preview) ? "Grid timeout" :
            $"pos={Player.Position}, falling={Fall.IsFalling}, state={_preview.Status.Text}, " +
            string.Join(", ", Trial.Room.FindChildren("*", "", true, false).OfType<FallMovingPlatform>().Select(p => p.Position)));
    }

    public override async void _Ready()
    {
        if (!ChallengeRoomPreview.Isolated("pit-challenge")) { GD.PushError("Use RunPitChallengeChecks.ps1 to isolate test saves."); GetTree().Quit(1); return; }
        try
        {
            _preview = ChallengeRoomPreview.Create(RoomKind.Crossing);
            AddChild(_preview);
            await Frames(12);
            var selector = _preview.RoomSelector;
            var kinds = Enum.GetValues<RoomKind>();
            Check(selector.ItemCount == kinds.Length && kinds.All(k => selector.GetItemIndex((int)k) >= 0),
                "all room types are selectable from one preview");
            Check(selector.GetSelectedId() == (int)RoomKind.Crossing && Trial.Room.Footprint == new Vector2I(1, 2)
                && Trial.Room is PitCrossingRoom && Trial.Room.SceneFilePath == CrossingPath
                && Trial.Companion.Player == Player && Trial.Chest.AccessPolicy is TimedChestAccess,
                "preview starts in the vertical crossing with player and companion");
            if (OS.GetCmdlineUserArgs().Contains("--crossing-grid-only"))
            {
                _preview.QueueFree();
                await Frames(6);
                await Grid();
                GD.Print($"[PitChallenge] COMPLETE {_checks} crossing grid checks");
                GetTree().Quit();
                return;
            }
            bool codeLockOnly = OS.GetCmdlineUserArgs().Contains("--code-lock-only");
            if (codeLockOnly || OS.GetCmdlineUserArgs().Contains("--music-only"))
            {
                _preview.MusicSeed = 18778;
                await SwitchTo(RoomKind.MusicCode);
                await CheckMusicCode(codeLockOnly);
                _preview.QueueFree();
                await Frames(6);
                GD.Print($"[PitChallenge] COMPLETE {_checks} music checks");
                GetTree().Quit();
                return;
            }
            if (OS.GetCmdlineUserArgs().Contains("--zoom-only"))
            {
                await CheckPreviewZoom();
                _preview.QueueFree();
                await Frames(6);
                GD.Print($"[PitChallenge] COMPLETE {_checks} zoom checks");
                GetTree().Quit();
                return;
            }
            if (OS.GetCmdlineUserArgs().Contains("--rotor-only"))
            {
                await SwitchTo(RoomKind.Rotor);
                await CheckRotor();
                _preview.QueueFree();
                await Frames(6);
                GD.Print($"[PitChallenge] COMPLETE {_checks} rotor checks");
                GetTree().Quit();
                return;
            }
            if (OS.GetCmdlineUserArgs().Contains("--luggage-only"))
            {
                await SwitchTo(RoomKind.Luggage);
                await CheckLuggage();
                _preview.QueueFree();
                await Frames(6);
                GD.Print($"[PitChallenge] COMPLETE {_checks} luggage checks");
                GetTree().Quit();
                return;
            }
            if (OS.GetCmdlineUserArgs().Contains("--lobby-levers-only"))
            {
                await SwitchTo(RoomKind.LobbyLevers);
                await CheckLobbyLevers();
                _preview.QueueFree();
                await Frames(6);
                if (!Rendered) await CheckLobbyLeversGrid();
                GD.Print($"[PitChallenge] COMPLETE {_checks} lobby lever checks");
                GetTree().Quit();
                return;
            }
            if (OS.GetCmdlineUserArgs().Contains("--rail-only"))
            {
                await SwitchTo(RoomKind.Rail);
                await CheckRail();
                _preview.QueueFree();
                await Frames(6);
                GD.Print($"[PitChallenge] COMPLETE {_checks} rail checks");
                GetTree().Quit();
                return;
            }
            if (OS.GetCmdlineUserArgs().Contains("--plate-grid-only"))
            {
                await SwitchTo(RoomKind.Plates);
                Check(Trial.Room is PressurePlateRoom { PlateCount: 2 } lobby
                    && lobby.SceneFilePath == "res://scenes/newlevels/B_challenge_03.tscn"
                    && ChestGauge.Access == Trial.Chest.AccessPolicy, "preview loads official B03 and its gauge");
                _preview.QueueFree();
                await Frames(6);
                await CheckPlateGrid();
                GD.Print($"[PitChallenge] COMPLETE {_checks} plate grid checks");
                GetTree().Quit();
                return;
            }
            if (OS.GetCmdlineUserArgs().Contains("--plates-only"))
            {
                await SwitchTo(RoomKind.Plates);
                await CheckPlates();
                _preview.QueueFree();
                await Frames(6);
                if (!Rendered) await CheckPlateGrid();
                GD.Print($"[PitChallenge] COMPLETE {_checks} plate checks");
                GetTree().Quit();
                return;
            }
            bool gaugeOnly = OS.GetCmdlineUserArgs().Contains("--gauge-only");
            if (gaugeOnly || OS.GetCmdlineUserArgs().Contains("--crossing-only"))
            {
                if (gaugeOnly)
                {
                    var access = (TimedChestAccess)Trial.Chest.AccessPolicy!;
                    var lever = access.Lever!;
                    Check(!ChestGauge.Visible, "idle gauge is hidden");
                    await Run("move_back", () => lever.CanInteract(Player));
                    await Tap(lever.ActionName);
                    await Frames(6);
                    Check(ChestGauge.Visible && ChestGauge.ShowsOpenLock && ChestGauge.Accent == new Color("57baff"),
                        "active gauge shows a blue open lock");
                    Save("crossing-active");
                    await CheckGaugeExpiry(access, lever);
                }
                else await CheckCrossing();
                _preview.QueueFree();
                await Frames(6);
                GD.Print($"[PitChallenge] COMPLETE {_checks} crossing checks");
                GetTree().Quit();
                return;
            }
            await SwitchTo(RoomKind.Relay);
            if (OS.GetCmdlineUserArgs().Contains("--moving-hold-only"))
            {
                await CheckMovingHold(Trial.Room, Player, Trial.Companion);
                _preview.QueueFree();
                await Frames(6);
                GD.Print($"[PitChallenge] COMPLETE {_checks} moving hold checks");
                GetTree().Quit();
                return;
            }
            Check(Trial.Room.Footprint == new Vector2I(2, 1) && Trial.Chest.AccessPolicy is MultiLeverChestAccess policy
                && policy.Scope == Trial.Scope && policy.CompanionWindow != null, "relay uses the single host scope");
            await Views("relay");
            if (!Rendered)
            {
                await Reset();
                await Relay();
                await Reset();
                await Relay(cooperate: true);
                await Reset();
                await CheckSecondRoom();
                await CheckMovingHold(Trial.Room, Player, Trial.Companion);
                _preview.Cracking.ButtonPressed = true;
                await Frames(10);
                await CheckAdvanceOrder();
                _preview.Cracking.ButtonPressed = false;
                await Frames(10);
            }
            await CheckRelayLayouts();
            await SwitchTo(RoomKind.Rotor);
            await CheckRotor();
            await SwitchTo(RoomKind.Plates);
            await CheckPlates();
            await SwitchTo(RoomKind.LobbyLevers);
            await CheckLobbyLevers();
            await SwitchTo(RoomKind.Luggage);
            await CheckLuggage();
            await SwitchTo(RoomKind.Rail);
            await CheckRail();
            _preview.MusicSeed = 18778;
            await SwitchTo(RoomKind.MusicCode);
            await CheckMusicCode();
            await SwitchTo(RoomKind.Relay);
            Check(_preview.RelayPreset == ChallengeRoomPreview.Layout.BC
                && Trial.Room is PlatformRelayRoom { Selection.Ids: ["B", "C"], Access.OpenCount: 0 }
                && !GetTree().Paused, "returning to relay restores its preset without stale timers or a pause");
            await SwitchTo(RoomKind.Crossing);
            await CheckCrossing();
            await CheckRoomSwitches();
            _preview.QueueFree();
            await Frames(6);
            if (!Rendered)
            {
                await CheckLobbyLeversGrid();
                await Grid();
            }
            GD.Print($"[PitChallenge] COMPLETE {_checks} checks");
            GetTree().Quit();
        }
        catch (Exception error)
        {
            GD.PushError($"[PitChallenge] {error}");
            GetTree().Quit(1);
        }
        finally
        {
            foreach (string action in new[] { "run", "dash", "move_right", "move_left", "move_back", "move_forward" }) Input.ActionRelease(action);
        }
    }

    private async Task CheckCrossing()
    {
        await Views("crossing");
        await Reset();
        await Crossing();
        await Reset();
        if (!Rendered)
        {
            await FallAndRetry();
            _preview.Cracking.ButtonPressed = true;
            await Frames(10);
            await CheckAdvanceOrder();
            _preview.Cracking.ButtonPressed = false;
            await Frames(10);
        }
        await CheckCrossingLayouts();
    }

    private void Save(string file)
    {
        if (!Rendered) return;
        RenderingServer.ForceDraw(false);
        using var frame = GetViewport().GetTexture().GetImage();
        var folder = System.Environment.GetEnvironmentVariable("KURO_PIT_PREVIEW_DIR")
            ?? System.IO.Path.Combine(System.IO.Path.GetTempPath(), "pit-challenge-check");
        System.IO.Directory.CreateDirectory(folder);
        Check(frame.SavePng(System.IO.Path.Combine(folder, file + ".png")) == Error.Ok, file + " screenshot");
    }

    private async Task SwitchTo(RoomKind kind)
    {
        var old = Trial;
        var selector = _preview.RoomSelector;
        selector.Select(selector.GetItemIndex((int)kind));
        selector.EmitSignal(OptionButton.SignalName.ItemSelected, selector.Selected);
        await Frames(10);
        Check(selector.GetSelectedId() == (int)kind && !IsInstanceValid(old)
            && !IsInstanceValid(old.Room) && !IsInstanceValid(old.Player) && !IsInstanceValid(old.Companion)
            && !IsInstanceValid(old.Scope) && !IsInstanceValid(old.Camera),
            kind + " releases the previous room, actors, scope and camera");
        var nodes = _preview.FindChildren("*", "", true, false);
        Check(nodes.OfType<ChallengeTrial>().Single() == Trial && nodes.OfType<RoomScope2D>().Single() == Trial.Scope
            && GetViewport().GetCamera2D() == Trial.Camera && Trial.Companion.Player == Player
            && Trial.Scope.Contains(Player.GlobalPosition) && !Trial.Chest.IsOpened,
            kind + " has one active trial and correctly bound actors");
    }

    private async Task CheckRoomSwitches()
    {
        await SwitchTo(RoomKind.MultiLever);
        var multi = (MultiLeverRoom)Trial.Room;
        Check(_preview.Selector.ItemCount == 8 && multi.Access.Levers.Count == 2 && multi.Access.OpenCount == 0
            && !multi.ExtraLever.IsEnabled && !multi.ExtraLever2.IsEnabled,
            "multi-lever opens with the base pair, its own layout controls and no relay progress");
        Save("multi-lever");
        var handle = multi.LeftLever.CompanionHandle!;
        Check(Trial.Companion.Tasks!.TryCommand(handle.Kind, target: handle), "start a real hold before switching rooms");
        await Until(() => handle.Holder == Trial.Companion);
        await SwitchTo(RoomKind.SingleLever);
        Check(!IsInstanceValid(handle) && !Trial.Companion.Tasks!.IsHoldingMechanism
            && Trial.Chest.AccessPolicy is TimedChestAccess { Lever.WindowOpen: false },
            "switching during a hold leaves the single lever idle");
        Save("single-lever");

        await SwitchTo(RoomKind.Searchlight);
        var presets = _preview.Selector;
        presets.Select((int)ChallengeRoomPreview.Layout.AB);
        presets.EmitSignal(OptionButton.SignalName.ItemSelected, presets.Selected);
        await Frames(10);
        var alarm = _preview.Alarm;
        var lamp = alarm.Beams.First(b => b.Enabled);
        Check(alarm.Active && _preview.Bridge.SimulateMove(lamp.SpotGlobalPosition, true),
            "searchlight room accepts a pending proposal");
        string request = _preview.Bridge.PendingId;
        Player.TestInvincible = true;
        Player.GlobalPosition = lamp.SpotGlobalPosition;
        await Until(() => alarm.Attack is AlarmThrowAttack { ShotsFired: > 0 });
        await SwitchTo(RoomKind.Crossing);
        Check(!IsInstanceValid(alarm) && Trial.Chest.AccessPolicy is TimedChestAccess { Lever.WindowOpen: false }
            && Trial.Companion.ActiveRoamExclusions.Count == 0, "switching during an alarm clears searchlight hazards");
        Check(_preview.Selector.Selected == (int)ChallengeRoomPreview.Layout.BC
            && Trial.Room is PitCrossingRoom { ActivePlatformCount: 2, Selection.Ids: ["B", "C"] },
            "returning to crossing restores its own preset without a running timer");
        await SwitchTo(RoomKind.Searchlight);
        Check(_preview.Selector.Selected == (int)ChallengeRoomPreview.Layout.AB
            && Trial.Room is SearchlightRoom { Selection: { } selected } && string.Concat(selected.Ids) == "AB"
            && _preview.Alarm.Active && _preview.Alarm.AlarmCount == 0 && _preview.Alarm.Attack is AlarmThrowAttack { PendingShots: 0 },
            "returning restores the chosen preset without restoring the alarm");
        Check(request.Length > 0 && !_preview.Bridge.ApprovePending(request) && _preview.Bridge.PendingId == ""
            && _preview.Bridge.Companion == Trial.Companion && _preview.Bridge.Scope == Trial.Scope,
            "NEKO is bound only to the new instance and cannot accept a stale order");
        Save("searchlight");
    }

    private async Task CheckPreviewZoom()
    {
        var slider = _preview.ZoomSlider;
        var crossing = Trial.Camera.Zoom;
        await SwitchTo(RoomKind.Plates);
        var before = Trial;
        var initial = Trial.Camera.Zoom;
        Check(slider.IsVisibleInTree() && Mathf.IsEqualApprox((float)slider.Value, initial.X), "HUD starts at room zoom");
        Save("zoom-default");
        slider.Value = .55;
        await Frames(10);
        Check(Trial == before && Trial.Camera.Zoom.IsEqualApprox(Vector2.One * .55f)
            && _preview.ZoomValue.Text == $"{.55f:0.000}", "manual zoom persists without rebuilding");
        Save("zoom-manual");
        _preview.Overview.ButtonPressed = true;
        await Frames(5);
        Check(Trial.Camera.Zoom.X < initial.X, "overview fits the whole room");
        Save("zoom-overview");
        _preview.Overview.ButtonPressed = false;
        await Frames(5);
        Check(Trial.Camera.Zoom.IsEqualApprox(Vector2.One * .55f), "leaving overview restores manual zoom");
        await Reset();
        Check(Trial.Camera.Zoom.IsEqualApprox(Vector2.One * .55f), "restart preserves zoom");
        await SwitchTo(RoomKind.Crossing);
        Check(Trial.Camera.Zoom.IsEqualApprox(crossing), "switching rooms uses its own zoom");
        await SwitchTo(RoomKind.Plates);
        Check(Trial.Camera.Zoom.IsEqualApprox(Vector2.One * .55f), "returning restores zoom");
        _preview.Overview.ButtonPressed = true;
        await Frames(3);
        slider.Value = .4;
        await Frames(3);
        Check(!_preview.Overview.ButtonPressed && Mathf.IsEqualApprox(Trial.Camera.Zoom.X, .4f), "adjusting zoom exits overview");
        _preview.ZoomReset.EmitSignal(BaseButton.SignalName.Pressed);
        await Frames(3);
        Check(Trial.Camera.Zoom.IsEqualApprox(initial), "reset restores original room zoom");
    }

    private async Task Views(string name)
    {
        var before = Trial;
        var zoom = Trial.Camera.Zoom;
        Save(name);
        _preview.Overview.ButtonPressed = true;
        await Frames(35);
        Check(Trial == before && Trial.Camera.Zoom.X < zoom.X && !Trial.Chest.TryUnlockAndOpen(Player), name + " overview preserves locked room");
        Save(name + "-map");
        _preview.Overview.ButtonPressed = false;
        await Frames(3);
    }

    private async Task Reset()
    {
        var old = Trial;
        _preview.Restart.EmitSignal(BaseButton.SignalName.Pressed);
        await Frames(10);
        Trial.Chest.RandomSeed = 123;
        Check(!IsInstanceValid(old) && !Trial.Chest.IsUnlocked && !Fall.IsFalling, "restart removes previous trial");
    }

    private async Task Tap(string action)
    {
        Input.ActionPress(action);
        try { await Frames(2); }
        finally { Input.ActionRelease(action); }
        await Frames(2);
    }

    private async Task Run(string action, Func<bool> stop, int limit = 120)
    {
        Input.ActionPress("run");
        Input.ActionPress(action);
        try { await Until(stop, limit); }
        finally { Input.ActionRelease(action); Input.ActionRelease("run"); }
    }

    private async Task Open(params ReboundLever[] levers)
    {
        var chest = Trial.Chest;
        int started = 0, opened = 0, drops = 0;
        chest.OpeningStarted += _ => started++;
        chest.Opened += () => opened++;
        chest.DropSpawned += _ => drops++;
        await Tap(chest.ActionName);
        await Until(() => chest.IsOpened);
        Check(started == 1 && opened == 1 && drops > 0 && levers.All(l => !l.IsEnabled)
            && !chest.TryUnlockAndOpen(Player), levers.Length == 0 ? "single chest payout" : "single payout retires the linked levers");
    }

    private async Task Crossing()
    {
        var platforms = Trial.Room.FindChildren("*", "", true, false).OfType<FallMovingPlatform>().OrderBy(p => p.Position.Y).ToArray();
        Check(platforms.Length == 5 && platforms.Zip(platforms.Skip(1)).All(p => p.First.TravelOffset.Dot(p.Second.TravelOffset) < 0),
            "five rows alternate directions");
        await RunCrossingLayout((PitCrossingRoom)Trial.Room, platforms, false, "Base");
    }

    private async Task CheckGaugeExpiry(TimedChestAccess access, ReboundLever lever)
    {
        int limit = Mathf.CeilToInt(lever.ReturnSeconds * Engine.PhysicsTicksPerSecond) + 10;
        if (lever.WarnAtSeconds > 0)
        {
            await Until(() => lever.IsWarning, limit);
            await Frames(1);
            Save("crossing-warning");
            Check(ChestGauge.Visible && ChestGauge.ShowsOpenLock && ChestGauge.Accent == new Color("ffdb83"),
                "low time shows a yellow open lock");
        }
        await Until(() => !lever.WindowOpen, limit);
        Check(!access.CanUnlock(Player) && !Trial.Chest.TryUnlockAndOpen(Player), "timeout keeps the chest locked");
        await Frames(2);
        Check(ChestGauge.Visible && !ChestGauge.ShowsOpenLock && ChestGauge.Progress == 0
            && ChestGauge.Accent == new Color("ff7362"), "timeout shows a red closed lock");
        Save("crossing-expired");
        await Frames(50);
        Check(ChestGauge.Visible && !ChestGauge.ShowsOpenLock && ChestGauge.Progress == 0, "expiry lock persists through the first 0.85 seconds");
        await Frames(12);
        Check(!ChestGauge.Visible, "expiry lock clears after one second");
    }

    private async Task FallAndRetry()
    {
        var access = (TimedChestAccess)Trial.Chest.AccessPolicy!;
        var lever = access.Lever!;
        await Run("move_back", () => lever.CanInteract(Player));
        await Tap(lever.ActionName);
        var hazard = Trial.Room.FindChildren("*", "", true, false).OfType<FallHazardArea>().Single()
            .GetChildren().OfType<CollisionShape2D>().Single();
        var pit = hazard.GlobalTransform * hazard.Shape.GetRect();
        await Run("move_back", () => Player.GlobalPosition.Y >= pit.Position.Y - 100);
        // 从入口右侧踏空，基础房首台还在左端，撤台组合的首行没有承托。
        await Run("move_right", () => Player.Position.X >= lever.Position.X + 370);
        var bank = Player.GlobalPosition;
        await Run("move_back", () => Fall.IsFalling);
        await Until(() => !Fall.IsFalling && !Fall.Completing);
        Check(Player.GlobalPosition.DistanceTo(bank) < 380 && !Trial.Chest.IsUnlocked, "missed platform returns to the north bank");
        await CheckGaugeExpiry(access, lever);
        if (Player.Position.X > lever.Position.X + 80)
            await Run("move_left", () => Player.Position.X <= lever.Position.X + 80);
        await Run("move_forward", () => lever.CanInteract(Player));
        await Tap(lever.ActionName);
        Check(lever.Cycle == 2 && access.CanUnlock(Player), "the same lever can be retried after a fall and timeout");
    }

    private async Task CheckAdvanceOrder()
    {
        var chest = Trial.Chest;
        var target = chest.GetChildren().OfType<CompanionChestTarget>().Single();
        var tasks = Trial.Companion.Tasks!;
        Check(!chest.IsUnlocked && tasks.TryCommand(target.Kind, target: target), "cracking accepts an advance order");
        await Until(() => tasks.Stage == P2TaskStage.Waiting, 450);
        var levers = Trial.Room.FindChildren("*", "", true, false).OfType<ReboundLever>().ToArray();
        foreach (var lever in levers)
        {
            Player.GlobalPosition = lever.GlobalPosition;
            await Frames(5);
            Check(tasks.Active && !chest.IsUnlocked && lever.CanInteract(Player), "advance order waits for every required lever");
            lever.Interact(Player);
        }
        await Until(() => chest.IsOpened);
        Check(!chest.IsInteractionAvailable(Player) && levers.All(l => !l.IsEnabled), "Yui opens the chest remotely only during the window");
    }

    private async Task Relay(bool cooperate = false)
    {
        bool OnBoard(ReboundLever lever) => GroundContactSensor.For(Player)?.SampleNow()
            is { Hazard: not null, Supported: true, Platform: { } platform } && platform.IsAncestorOf(lever);
        var access = (MultiLeverChestAccess)Trial.Chest.AccessPolicy!;
        var north = access.Levers.OrderBy(l => l.GlobalPosition.Y).First();
        var south = access.Levers.Single(l => l != north);
        var chest = Trial.Chest;
        if (cooperate)
        {
            var handle = north.CompanionHandle!;
            Check(Trial.Companion.Tasks!.TryCommand(handle.Kind, target: handle), "Yui takes the north lever without cracking");
        }
        await Run("move_back", () => Player.Position.Y >= chest.Position.Y + 130);
        if (Trial.Room is PlatformRelayRoom { Selection: { } selected }
            && selected.Has(PuzzleVariable.PlatformSpeedScale))
        {
            // 提速时先沿南侧护栏冲刺一段，赶上首趟南台。
            Input.ActionPress("move_right");
            try { await Tap("dash"); }
            finally { Input.ActionRelease("move_right"); }
        }
        await Run("move_right", () => Player.Position.X >= chest.Position.X - 500, 320);
        await Until(() => south.GlobalPosition.X > Player.GlobalPosition.X - 180);
        await Run("move_back", () => south.CanInteract(Player), 36);
        Check(OnBoard(south), "player boards the south platform before pressing");
        await Tap(south.ActionName);
        if (cooperate)
        {
            await Run("move_forward", () => Player.Position.Y <= chest.Position.Y + 135);
            await Until(() => north.Held && access.WindowOpen);
            if (!chest.CanInteract(Player)) await Run("move_right", () => chest.CanInteract(Player), 36);
            await Open(north, south);
            Check(north.CompanionHandle!.Holder == null && !Trial.Companion.Tasks!.IsHoldingMechanism,
                "cooperative payout releases Yui from the moving handle");
            return;
        }
        Check(access.OpenCount == 1 && !access.CanUnlock(Player), "south platform alone does not unlock the relay");
        await Run("move_forward", () => Player.Position.Y <= chest.Position.Y - 310);
        await Until(() => north.GlobalPosition.X < Player.GlobalPosition.X + 185);
        await Run("move_forward", () => north.CanInteract(Player), 36);
        Check(OnBoard(north), "player boards the north platform before pressing");
        await Tap(north.ActionName);
        Check(access.WindowOpen && access.Cycle == 1 && !Fall.IsFalling && !Trial.Companion.Tasks!.Active,
            "solo runner reaches both moving levers within the overlap");
        await Run("move_back", () => Player.Position.Y >= chest.Position.Y + 80);
        if (!chest.CanInteract(Player)) await Run("move_right", () => chest.CanInteract(Player), 36);
        await Open(north, south);
    }

    private async Task CheckSecondRoom()
    {
        var host = new Node2D { Name = "Annex", Position = new(16800, -3400), Rotation = .24f };
        var scope = new RoomScope2D { Bounds = Trial.Scope.Bounds };
        var copy = GD.Load<PackedScene>(Trial.Room.SceneFilePath).Instantiate<PlatformRelayRoom>();
        copy.Name = "OtherHall";
        copy.ReplayIds = ["A", "C"];
        var initialSpeed = copy.DelayedPlatform.Speed;
        float delay = copy.Profile.Modifiers.Single(m => m.Variable == PuzzleVariable.PlatformPhaseDelay).Value;
        float scale = copy.Profile.Modifiers.Single(m => m.Variable == PuzzleVariable.PlatformSpeedScale).Value;
        copy.DelayedPlatform.Phase = .35f;
        host.AddChild(scope);
        host.AddChild(copy);
        AddChild(host);
        var other = copy.Access;
        var original = (MultiLeverChestAccess)Trial.Chest.AccessPolicy!;
        other.Levers[0].Name = "RotatedSwitch";
        Vector2 start = other.Levers[0].GlobalPosition;
        await Frames(8);
        Check(other.Scope == scope && other.CompanionWindow != null && original.Scope == Trial.Scope
            && !Mathf.IsEqualApprox(other.Levers[0].GlobalPosition.Y, start.Y),
            "rotated second room owns its moving targets independently");
        var position = copy.DelayedPlatform.GlobalPosition;
        var selection = copy.Selection;
        host.RemoveChild(copy);
        host.AddChild(copy);
        Check(selection != null && copy.Selection == selection && other.Scope == scope
            && Mathf.IsEqualApprox(copy.DelayedPlatform.Phase, Mathf.PosMod(.35f - delay, 1))
            && Mathf.IsEqualApprox(copy.DelayedPlatform.Speed, initialSpeed * scale)
            && copy.DelayedPlatform.GlobalPosition.IsEqualApprox(position),
            "relay re-entry preserves travel and applies the phase offset and speed multiplier just once");
        var local = original.Levers[0];
        original.Levers[0] = other.Levers[0];
        Check(original.CompanionWindow == null && other.CompanionWindow != null, "a borrowed lever invalidates only its recipient");
        original.Levers[0] = local;
        host.QueueFree();
        await Frames(3);
        Check(!IsInstanceValid(copy) && original.CompanionWindow != null, "unloading a neighbour preserves this room");
    }

    private async Task Grid()
    {
        const string crossing = CrossingPath;
        const string relay = "res://scenes/newlevels/C_challenge_06.tscn";
        var stage = GD.Load<PackedScene>("res://scenes/Stage_test.tscn").Instantiate<StageTest>();
        stage.HiddenRoomCount = 0;
        stage.LayoutSeed = 4959;
        stage.RoomContentScenes = new() { GD.Load<PackedScene>(crossing), GD.Load<PackedScene>(relay) };
        AddChild(stage);
        await Frames(430);
        var player = stage.GetNode<SamplePlayer>("World/MainCharacter");
        var rooms = stage.FindChildren("*", "", true, false).OfType<GridRoomContent>().ToArray();
        var vertical = rooms.FirstOrDefault(r => r.SceneFilePath == crossing);
        var horizontal = rooms.FirstOrDefault(r => r.SceneFilePath == relay);
        Check(vertical is PitCrossingRoom && horizontal != null, "Stage_test places both footprints without catalog changes");
        var one = vertical!.GetNode<RewardChest>("RewardChest");
        var two = horizontal!.GetNode<RewardChest>("RewardChest");
        var timed = (TimedChestAccess)one.AccessPolicy!;
        var multi = (MultiLeverChestAccess)two.AccessPolicy!;
        Check(RoomScope2D.TryResolveMember(one, out var owner) && owner != null && owner.GetParent() is GridRoomTemplate
            && multi.Scope?.GetParent() is GridRoomTemplate && multi.Scope != owner
            && multi.CompanionWindow != null && timed.CompanionWindow != null, "grid rooms resolve distinct template scopes");
        foreach (var lever in multi.Levers.Append(timed.Lever!))
        {
            player.GlobalPosition = lever.GlobalPosition;
            await Frames(5);
            Check(lever.CanInteract(player), "grid player reaches " + lever.GetPath());
            lever.Interact(player);
        }
        Check(timed.CanUnlock(player) && multi.WindowOpen && !multi.CanUnlock(player), "cross-room unlock denied for relay");
        player.GlobalPosition = two.GlobalPosition + Vector2.Down * 125;
        await Frames(5);
        Check(!timed.CanUnlock(player) && multi.CanUnlock(player) && two.TryUnlockAndOpen(player), "relay opens in its own grid room only");
        await Until(() => two.IsOpened);
        player.GlobalPosition = one.GlobalPosition + Vector2.Down * 125;
        await Frames(5);
        Check(one.TryUnlockAndOpen(player), "timed chest opens on the grid");
        await Until(() => one.IsOpened);
        stage.QueueFree();
        await Frames(6);
    }
}
