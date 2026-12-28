using System;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using Kuros.Audio;
using Kuros.Companions;
using Kuros.Environments;
using Kuros.Scenes;

namespace Kuros.Tests;

public partial class AudioProbe : Node
{
    private int _checks;
    private AudioManager _audio = null!;
    private AudioCue _warning = null!;

    private void Check(bool ok, string label)
    {
        if (!ok) throw new InvalidOperationException(label);
        _checks++;
        GD.Print("[AudioProbe] PASS " + label);
    }

    private async Task Frames(int n = 2)
    {
        for (int i = 0; i < n; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
    }

    // 固定帧率的画面时间与音频驱动时间可能不同。
    private async Task WaitForAudio(Func<bool> ready, ulong timeoutMs)
    {
        ulong deadline = Time.GetTicksMsec() + timeoutMs;
        while (!ready() && Time.GetTicksMsec() < deadline) await Frames(1);
    }

    public override async void _Ready()
    {
        try
        {
            Check(ChallengeRoomPreview.Isolated("audio"), "isolated test settings");
            await Frames();
            _audio = AudioManager.Instance!;
            _warning = _audio.CueLibrary!.GetCue("LEVER.WARNING")!;
            Check(_warning?.Stream != null && _audio.CueLibrary.Rebuild().Length == 0, "autoload and cue library");
            if (!OS.GetCmdlineUserArgs().Contains("--audio-reload"))
            {
                await CheckSounds();
                await CheckCooperationSounds();
                await CheckRewardSounds();
                // 旧关卡可以只配置预警。移除可选协作配置后，仍要验证预警、重按和本地兜底。
                var profile = _audio.Cooperation;
                _audio.Cooperation = null;
                try { await CheckLever(); }
                finally { _audio.Cooperation = profile; }
                await CheckCombatSounds();
                await CheckBattleSounds();
                await CheckWeaponSounds();
                await CheckFurnitureSounds();
                await CheckCombatMix();
            }
            await CheckSettings();
            GD.Print($"[AudioProbe] COMPLETE {_checks} checks");
            GetTree().Quit();
        }
        catch (Exception error)
        {
            GD.PrintErr("[AudioProbe] FAIL " + error);
            GetTree().Quit(1);
        }
    }

    private AudioCue Sample(string id) => new() { CueId = id, Stream = _warning.Stream };

    private async Task CheckCombatMix()
    {
        await WaitForAudio(() => _audio.ActiveCount == 0, 3000);
        var library = _audio.CueLibrary!;
        Check(library.Cues.All(c => c.Stream!.GetLength() > 0 &&
            c.Variants.All(v => v != null && v.GetLength() > 0)), "all primary and alternative clips load");
        var parent = new Node2D { Position = new(-370, 64), Scale = new(1.1f, .85f) };
        AddChild(parent);
        var player = new Node2D();
        parent.AddChild(player);
        player.AddToGroup("player");
        var emitter = new Node2D { Position = new(23, 61) };
        parent.AddChild(emitter);
        var cue = (AudioCue)library.GetCue("combat.hit")!.Duplicate();
        cue.MinIntervalSeconds = 0;
        var a = cue.SampleStream();
        Check(cue.SampleStream() != a, "repeated impact switches sample");
        var world = emitter.GetWorld2D();
        var point = emitter.GlobalPosition;
        Check(_audio.PlayOneShotAt(cue, new World2D(), point) == null, "position snapshot rejects a different world");
        await Frames(6);
        int cap = _audio.MaxPlayersPerPool;
        _audio.MaxPlayersPerPool = 3;
        var broken = _audio.PlayAt(library.GetCue("furniture.wood.break")!, emitter);
        var other = library.GetCue("furniture.metal.break")!;
        int merged = 0;
        for (int i = 0; i < 24; ++i)
            if (_audio.PlayOneShotAt(other, world, point) == null) merged++;
        Check(broken?.IsPlaying == true && merged == 24, "simultaneous mixed materials merge into one break");
        var hit = _audio.PlayAt(cue, emitter);
        var warning = _audio.PlayAt(library.GetCue("combat.warning")!, emitter);
        var counter = _audio.PlayAt(library.GetCue("combat.counter")!, emitter);
        Check(!broken!.IsPlaying && hit?.IsPlaying == true && warning?.IsPlaying == true &&
            counter?.IsPlaying == true && _audio.ActiveCount == 3, "danger and counter stay audible under furniture pressure");
        _audio.MaxPlayersPerPool = cap;
        parent.QueueFree();
        await Frames(3);
        Check(_audio.ActiveCount == 0, "combat mix releases its channels after unload");
    }

    private async Task CheckSounds()
    {
        var bad = new AudioCueLibrary { Cues = new() { _warning, Sample(" LEVER.warning "), new AudioCue(),
            new AudioCue { CueId = "missing", Bus = "invalid-test-bus" } } };
        Check(bad.Rebuild().Length == 4 && bad.GetCue("lever.warning") == null, "reject duplicate, empty, silent and invalid bus entries");
        var parent = new Node2D { Position = new(100, 140), Scale = new(2, 2) };
        AddChild(parent);
        var listener = new Node2D { Position = new(10, 20) };
        parent.AddChild(listener);
        listener.AddToGroup("player");
        var source = new Node2D { Name = "Drawer", Position = new(12, 22) };
        parent.AddChild(source);
        var library = _audio.CueLibrary;
        _audio.CueLibrary = null;
        _audio.PlaySfx("lever.warning", source.GlobalPosition);
        Check(_audio.ActiveCount == 0, "no library does not start a mismatched cue");
        var first = _audio.PlayAt(_warning, source);
        _audio.CueLibrary = library;
        Check(first?.IsPlaying == true, "standalone, unscoped room");
        var speaker = _audio.GetChildren().OfType<AudioStreamPlayer2D>().Single(n => n.Stream != null);
        Check(speaker.Bus == "Combat" && speaker.GlobalPosition.IsEqualApprox(source.GlobalPosition)
            && speaker.MaxDistance == _warning.MaxDistance && speaker.VolumeDb == _warning.VolumeDb,
            "spatial player uses transformed position, distance, gain and bus");
        var scope = new RoomScope2D { Bounds = new(0, 0, 80, 80) };
        var other = new RoomScope2D { Position = new(100, 0), Bounds = scope.Bounds };
        parent.AddChild(scope);
        parent.AddChild(other);
        await Frames();
        Check(!first!.IsPlaying, "entering a scoped world discards unscoped voices");
        source.Position += other.Position;
        Check(_audio.PlayAt(_warning, source) == null && _audio.ActiveCount == 0,
            "same template in another room does not reserve a channel");
        var test = Sample("position");
        test.Spatial = false;
        Check(_audio.PlayAt(test, source) == null, "centering does not bypass room filtering");
        _audio.PlaySfx("lever.warning", source.GlobalPosition);
        Check(_audio.ActiveCount == 0, "legacy positional calls obey room filtering");
        test.AllowCrossRoom = true;
        Check(_audio.PlayAt(test, source) == null && _audio.PlayAt(test, source, source) == null, "requires explicit audience");
        var allowed = _audio.PlayAt(test, source, listener);
        Check(allowed?.IsPlaying == true, "authorized cross-room cue");
        allowed!.Stop();
        source.Position = new(90, 20);
        Check(_audio.PlayAt(test, source, listener) == null, "unassigned position during floor switch");
        source.Position = new(12, 22);
        var second = new Node2D();
        parent.AddChild(second);
        second.AddToGroup("player");
        Check(_audio.PlayAt(_warning, source) == null, "ambiguous audience stays silent");
        _audio.Listener = listener;
        var chosen = _audio.PlayAt(_warning, source);
        Check(chosen?.IsPlaying == true, "explicit listener resolves ambiguity");
        second.Position = listener.Position + other.Position;
        _audio.Listener = second;
        await Frames();
        Check(!chosen!.IsPlaying, "replacing a live listener invalidates the old audience");
        var oldCap = _audio.MaxPlayersPerPool;
        _audio.MaxPlayersPerPool = 1;
        var oldRoom = _audio.PlayAt(_warning, second);
        _audio.Listener = listener;
        var newRoom = _audio.PlayAt(_warning, source);
        Check(oldRoom is { IsPlaying:false } && newRoom is { IsPlaying:true },
            "same-frame room change frees the old channel before admission");
        _audio.MaxPlayersPerPool = oldCap;
        _audio.Listener = null;
        await Frames();
        Check(!newRoom!.IsPlaying, "ambiguous listener interrupts ongoing world sounds");
        second.RemoveFromGroup("player");
        var local = _audio.PlayAt(_warning, source);
        listener.Position += other.Position;
        await Frames();
        Check(local is { IsPlaying:false }, "leaving the room stops the old signal");
        listener.Position -= other.Position;
        var loop = Sample("loop");
        loop.Loop = loop.FollowSource = true;
        var playing = _audio.PlayAt(loop, source);
        source.Position = new(22, 23);
        await Frames();
        Check(playing?.IsPlaying == true && speaker.GlobalPosition.IsEqualApprox(source.GlobalPosition)
            && speaker.Stream is AudioStreamWav { LoopMode: AudioStreamWav.LoopModeEnum.Forward }
            && _warning.Stream is AudioStreamWav { LoopMode: AudioStreamWav.LoopModeEnum.Disabled }, "follow and isolate loop settings");
        source.QueueFree();
        await Frames(3);
        Check(!playing!.IsPlaying, "unload releases loop");
        var unload = _audio.PlayAt(_warning, listener);
        parent.QueueFree();
        await Frames(3);
        Check(unload is { IsPlaying:false }, "room and listener unload");

        int cap = _audio.MaxPlayersPerPool;
        int children = _audio.GetChildCount();
        _audio.MaxPlayersPerPool = 2;
        var low = Sample("low");
        low.Priority = 1;
        var one = _audio.PlayGlobal(low);
        var two = _audio.PlayGlobal(low);
        Check(one != null && two != null && _audio.PlayGlobal(low) == null && _audio.ActiveCount == 2, "pool limit");
        var key = _audio.PlayGlobal(_warning);
        one!.Stop();
        Check(!one.IsPlaying && two!.IsPlaying && key!.IsPlaying && _audio.ActiveCount == 2 &&
            _audio.GetChildCount() == children, "higher priority wins, stale stop does not cut replacement");
        two!.Stop();
        key!.Stop();
        _audio.MaxPlayersPerPool = cap;
        low.MaxSimultaneous = 1;
        low.ConcurrencyGroup = "impact";
        var variant = (AudioCue)low.Duplicate();
        variant.CueId = "variant";
        var start = _audio.PlayGlobal(low);
        Check(start != null && _audio.PlayGlobal(variant) == null, "shared limit for variants");
        start!.Stop();
        low.MinIntervalSeconds = 0.1f;
        _audio.PlayGlobal(low)!.Stop();
        Check(_audio.PlayGlobal(variant) == null, "merge window survives early stop");
        ulong before = Time.GetTicksMsec();
        await WaitForAudio(() => Time.GetTicksMsec() - before > 110, 1000);
        var once = _audio.PlayGlobal(variant);
        Check(once != null, "merge window expires");
        await WaitForAudio(() => !once!.IsPlaying, 3000);
        Check(once is { IsPlaying:false } && _audio.ActiveCount == 0, "natural completion recycles player");
        _audio.PlayBgm(loop);
        _audio.StopBgm(0.05f);
        _audio.PlayBgm(loop);
        var music = _audio.GetChildren().OfType<AudioStreamPlayer>().Single(p => p.Stream != null);
        Check(music.Playing && music.Bus == "Music", "music defaults to its own bus");
        await Frames(15);
        Check(music.Playing && music.Stream != null, "old fade cannot stop new track");
        ulong cycle = Time.GetTicksMsec() + (ulong)(_warning.Stream!.GetLength() * 1000) + 100;
        await WaitForAudio(() => Time.GetTicksMsec() >= cycle, 3000);
        Check(music.Playing && music.Stream is AudioStreamWav wav && wav.LoopEnd > wav.LoopBegin,
            "looped WAV survives the end of the original one-shot");
        _audio.StopBgm();
    }

    private async Task CheckLever()
    {
        var scene = ChallengeRoomPreview.Create(ChallengeRoomPreview.Kind.SingleLever);
        scene.PrepareTrial();
        var partner = scene.Trial.Companion;
        partner.GetNode<P2DialogueController>(partner.DialogueControllerPath).EnableHints = false;
        AddChild(scene);
        var chest = scene.Trial.Chest;
        var lever = ((TimedChestAccess)chest.AccessPolicy!).Lever!;
        var player = scene.Trial.Player;
        await Frames(25);
        Check(lever.CanInteract(player) && lever.WarningCue == _warning, "production lever shares catalog entry");
        lever.ReturnSeconds = 1.1f;
        lever.WarnAtSeconds = 1;
        var handle = lever.CompanionHandle!;
        Check(partner.Tasks!.TryCommand(handle.Kind, target: handle), "Yui accepts the lever task");
        for (int i = 0; i < 180 && !lever.Held; i++) await Frames(1);
        await Frames(15);
        Check(handle.Holder == partner && lever.Fraction == 1 && _audio.ActiveCount == 0,
            "Yui holding the same lever keeps the alert silent");
        partner.Tasks.TryCommand(P2TaskKind.Recall);
        await Frames(10);
        Check(lever.IsWarning && _audio.ActiveCount == 1, "recalling Yui starts the return warning");
        Input.ActionPress(lever.ActionName);
        await Frames(15);
        Check(lever.Held && _audio.ActiveCount == 0, "held lever stays quiet");
        Input.ActionRelease(lever.ActionName);
        await Frames(10);
        Check(lever.IsWarning && _audio.ActiveCount == 1 && !lever.WarningSound!.Playing, "one alert without local double play");
        var remaining = lever.Remaining;
        GetTree().Paused = true;
        await Frames(3);
        Check(lever.Remaining == remaining && _audio.ActiveCount == 1, "pause preserves the countdown and its voice");
        Check(_audio.PlayAt(_warning, lever) == null && _audio.PlayGlobal(_warning) is { IsPlaying:true }, "only global UI can start during pause");
        GetTree().Paused = false;
        lever.Interact(player);
        Check(_audio.ActiveCount == 1 && !lever.IsWarning, "press cancels only the old alert");
        var cap = _audio.MaxPlayersPerPool;
        _audio.MaxPlayersPerPool = 1;
        var reserved = _audio.PlayAt(_warning, player);
        await Frames(10);
        Check(lever.IsWarning && reserved is { IsPlaying:true } && !lever.WarningSound!.Playing,
            "saturated pool does not leak to the local fallback");
        reserved!.Stop();
        _audio.MaxPlayersPerPool = cap;
        lever.WarningCue = null;
        lever.Interact(player);
        await Frames(10);
        Check(lever.IsWarning && lever.WarningSound!.Playing &&
            !_audio.GetChildren().OfType<AudioStreamPlayer2D>().Any(p => p.Stream != null),
            "missing cue uses only local warning");
        lever.WarningCue = _warning;
        lever.Interact(player);
        Check(!lever.WarningSound!.Playing, "repress stops the local fallback");
        await Frames(10);
        Check(lever.IsWarning && _audio.GetChildren().OfType<AudioStreamPlayer2D>().Count(p=>p.Stream != null) == 1,
            "refill and recross triggers one new alert");
        Check(chest.TryUnlockAndOpen(player) && !lever.IsEnabled &&
            !_audio.GetChildren().OfType<AudioStreamPlayer2D>().Any(p=>p.Stream != null), "opening cancels warning immediately");
        scene.QueueFree();
        await Frames(4);
    }
}
