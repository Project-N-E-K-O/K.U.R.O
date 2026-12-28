using System;
using System.Collections.Generic;
using Godot;
using Kuros.Scenes;

namespace Kuros.Audio;

/// <summary>一次播放的所有权，停止过期的句柄不会影响复用该通道的新声音。</summary>
public sealed class AudioPlayback
{
    internal Action? Release;
    public bool IsPlaying => Release != null;
    public void Stop()
    {
        var release = Release;
        Release = null;
        release?.Invoke();
    }
}

/// <summary>短音和世界音共用资源库，音乐独立播放。无位置的旧接口用于全局提示。</summary>
public partial class AudioManager : Node
{
    public static AudioManager? Instance { get; private set; }
    [Export] public AudioCueLibrary? CueLibrary { get; set; }
    [Export] public WeaponAudioProfile? Weapons { get; set; }
    [Export] public CooperationAudioProfile? Cooperation { get; set; }
    [Export(PropertyHint.Range, "0,64,1")] public int OneShotPlayerCount { get; set; } = 4;
    [Export(PropertyHint.Range, "1,64,1")] public int MaxPlayersPerPool { get; set; } = 16;
    [Export] public Node2D? Listener { get; set; }
    [Export] public StringName ListenerGroup { get; set; } = "player";

    private readonly record struct Audience(Node2D? Listener, RoomScope2D? Room);
    private readonly record struct Group(bool WorldSound, ulong? Scope, string Name);
    private sealed record Voice(Node Player, AudioPlayback Handle, Group Group, int Priority,
        Audience? Audience, Node2D? Source, RoomScope2D? SourceRoom, bool Follow);

    private readonly List<Voice> _active = new();
    private readonly Stack<Node> _global = new(), _spatial = new();
    private readonly Dictionary<Group, ulong> _blockedUntil = new();
    private readonly HashSet<string> _warnings = new();
    private AudioStreamPlayer? _music;
    private Tween? _fade;
    public int ActiveCount => _active.Count;
    /// <summary>房间、限流和优先级检查通过后才通知。居中短音的位置为空。</summary>
    internal event Action<AudioCue, Vector2?>? VoiceStarted;

    public override void _EnterTree()
    {
        if (Instance == null) Instance = this;
        ProcessMode = ProcessModeEnum.Always;
    }

    public override void _Ready()
    {
        if (CueLibrary != null)
            foreach (var error in CueLibrary.Rebuild()) WarnOnce(error);
        int count = Math.Clamp(OneShotPlayerCount, 0, Math.Max(1, MaxPlayersPerPool));
        for (int i = 0; i < count; i++)
        {
            _global.Push(CreatePlayer(false));
            _spatial.Push(CreatePlayer(true));
        }
        SetProcess(false);
    }

    public override void _ExitTree()
    {
        if (Instance == this) Instance = null;
        StopBgm();
        while (_active.Count > 0) _active[^1].Handle.Stop();
        _blockedUntil.Clear();
    }

    private void WarnOnce(string message)
    {
        if (OS.IsDebugBuild() && _warnings.Add(message)) GD.PushWarning($"[AudioManager] {message}");
    }

    private AudioCue? Lookup(string id)
    {
        var cue = CueLibrary?.GetCue(id);
        if (cue == null) WarnOnce($"未找到可用 Cue: {id}");
        return cue;
    }

    public void PlaySfx(string cueId, Vector2? position = null)
    {
        if (Lookup(cueId) is { } cue) PlayCue(cue, position);
    }

    public void PlayCue(AudioCue cue, Vector2? position = null)
    {
        if (position.HasValue) PlayWorld(cue, position.Value, null, null);
        else PlayGlobal(cue);
    }

    /// <summary>全局短音可在菜单暂停时播放。世界音即使居中也应走 PlayAt。</summary>
    public AudioPlayback? PlayGlobal(AudioCue cue) => StartVoice(cue, null, null, null, null);

    public AudioPlayback? PlayAt(AudioCue cue, Node2D source, Node2D? crossRoomRecipient = null,
        float pitchMultiplier = 1f)
    {
        if (!Live(source) || source.GetWorld2D() != GetViewport().FindWorld2D()) return null;
        return PlayWorld(cue, source.GlobalPosition, source, crossRoomRecipient, pitchMultiplier);
    }

    /// <summary>物体即将销毁时，用事发世界和坐标播放固定短音，不依赖之后是否还能找到物体。</summary>
    public AudioPlayback? PlayOneShotAt(AudioCue cue, World2D world, Vector2 point, float pitchMultiplier = 1f)
    {
        if (!IsInstanceValid(world) || world != GetViewport().FindWorld2D()) return null;
        return PlayWorld(cue, point, null, null, pitchMultiplier);
    }

    private AudioPlayback? PlayWorld(AudioCue cue, Vector2 point, Node2D? source, Node2D? recipient,
        float pitchMultiplier = 1f)
    {
        if (cue == null || (GetTree().Paused && !cue.PlayWhilePaused) ||
            ResolveAudience(GetViewport(), this) is not { } audience ||
            !RoomScope2D.TryResolve(GetTree(), GetViewport().FindWorld2D(), point, out var room)) return null;
        if (room != audience.Room && !(cue.AllowCrossRoom && Live(recipient) && recipient == audience.Listener))
            return null;
        return StartVoice(cue, cue.Spatial ? point : null, audience, source, room, pitchMultiplier);
    }

    private static bool Live(Node? node) => IsInstanceValid(node) && node!.IsInsideTree() && !node.IsQueuedForDeletion();

    internal static bool IsInListenerRoom(Node2D source) =>
        Live(source) && ResolveAudience(source.GetViewport(), Instance) is { } audience &&
        RoomScope2D.TryResolve(source, out var room) && room == audience.Room;

    // 已分房的世界中，进入空隙或换层期间不能用“最近的玩家/房间”替代实际听众。
    private static Audience? ResolveAudience(Viewport viewport, AudioManager? manager)
    {
        var world = viewport.FindWorld2D();
        Node2D? listener = manager?.Listener;
        if (listener == null)
        {
            foreach (var node in viewport.GetTree().GetNodesInGroup(manager?.ListenerGroup ?? "player"))
            {
                if (node is not Node2D candidate || !Live(candidate) || candidate.GetWorld2D() != world) continue;
                if (listener != null) return null;
                listener = candidate;
            }
        }
        if (listener == null) return RoomScope2D.HasRooms(viewport.GetTree(), world)
            ? null : new Audience(null, null); // 独立无分房的预览
        if (!Live(listener) || listener.GetWorld2D() != world ||
            !RoomScope2D.TryResolve(listener, out var listenerRoom)) return null;
        return new Audience(listener, listenerRoom);
    }

    private AudioPlayback? StartVoice(AudioCue cue, Vector2? position, Audience? audience,
        Node2D? source, RoomScope2D? sourceRoom, float pitchMultiplier = 1f)
    {
        if (cue?.Stream == null) return null;
        bool bound = cue.Loop || cue.FollowSource;
        if (bound && source == null)
        {
            WarnOnce($"{cue.CueId} 循环或跟随需要 PlayAt 和有效声源");
            return null;
        }

        string name = string.IsNullOrWhiteSpace(cue.ConcurrencyGroup) ? cue.CueId : cue.ConcurrencyGroup;
        var group = new Group(audience.HasValue, sourceRoom?.GetInstanceId(),
            string.IsNullOrWhiteSpace(name) ? cue.GetInstanceId().ToString() : name.Trim().ToUpperInvariant());
        ulong now = Time.GetTicksMsec();
        if (_blockedUntil.TryGetValue(group, out ulong until) && now < until) return null;

        bool spatial = position.HasValue;
        Voice? weakest = null;
        int used = 0, same = 0;
        for (int i = _active.Count - 1; i >= 0; i--)
        {
            var voice = _active[i];
            // 同一帧换房后，新房的第一声不应被旧房的通道占用挡住。
            if (audience != null && voice.Audience != null && voice.Audience != audience)
            {
                voice.Handle.Stop();
                continue;
            }
            if (voice.Group == group) same++;
            if ((voice.Player is AudioStreamPlayer2D) != spatial) continue;
            used++;
            if (voice.Priority < cue.Priority && (weakest == null || voice.Priority <= weakest.Priority))
                weakest = voice;
        }
        if (cue.MaxSimultaneous > 0 && same >= cue.MaxSimultaneous) return null;
        if (used >= Math.Max(1, MaxPlayersPerPool))
        {
            if (weakest == null) return null;
            weakest.Handle.Stop();
        }

        var pool = spatial ? _spatial : _global;
        var player = pool.Count > 0 ? pool.Pop() : CreatePlayer(spatial);
        var handle = new AudioPlayback();
        var current = new Voice(player, handle, group, cue.Priority, audience,
            bound ? source : null, sourceRoom, cue.FollowSource);
        handle.Release = () => Recycle(current);
        _active.Add(current);
        if (cue.MinIntervalSeconds > 0)
            _blockedUntil[group] = now + (ulong)Math.Ceiling(cue.MinIntervalSeconds * 1000);
        SetProcess(true);
        player.ProcessMode = audience.HasValue && !cue.PlayWhilePaused ? ProcessModeEnum.Pausable : ProcessModeEnum.Always;
        var stream = PrepareStream(cue, cue.SampleStream());
        float pitch = cue.SamplePitchScale() * (float.IsFinite(pitchMultiplier) && pitchMultiplier > 0 ? pitchMultiplier : 1f);
        if (player is AudioStreamPlayer2D local)
        {
            local.GlobalPosition = position!.Value;
            local.MaxDistance = Mathf.Max(1, cue.MaxDistance);
            local.Attenuation = Mathf.Max(0, cue.Attenuation);
            local.Bus = ResolveBus(cue, "SFX");
            local.VolumeDb = cue.VolumeDb;
            local.PitchScale = pitch;
            local.Stream = stream;
            local.Play();
        }
        else PlayNonSpatial((AudioStreamPlayer)player, cue, stream, "SFX", pitch);
        VoiceStarted?.Invoke(cue, position);
        return handle;
    }

    public override void _Process(double delta)
    {
        if (_blockedUntil.Count > 0)
        {
            ulong now = Time.GetTicksMsec();
            foreach (var (key, until) in _blockedUntil)
                if (now >= until) _blockedUntil.Remove(key);
        }

        bool resolved = false;
        Audience? current = null;
        for (int i = _active.Count - 1; i >= 0; i--)
        {
            var voice = _active[i];
            if (voice.Audience is not { } audience) continue;
            if (!resolved)
            {
                current = ResolveAudience(GetViewport(), this);
                resolved = true;
            }
            var source = voice.Source;
            if (audience != current ||
                (voice.SourceRoom != null && !Live(voice.SourceRoom)) ||
                (source != null && (!Live(source) || source.GetWorld2D() != GetViewport().FindWorld2D() ||
                    (voice.SourceRoom != null && !voice.SourceRoom.Contains(source.GlobalPosition)))))
            {
                voice.Handle.Stop();
                continue;
            }
            if (voice.Follow && voice.Player is AudioStreamPlayer2D player)
                player.GlobalPosition = source!.GlobalPosition;
        }
        if (_active.Count == 0 && _blockedUntil.Count == 0) SetProcess(false);
    }

    private Node CreatePlayer(bool spatial)
    {
        Node node;
        if (spatial)
        {
            var player = new AudioStreamPlayer2D();
            player.Finished += () => Finished(player);
            node = player;
        }
        else
        {
            var player = new AudioStreamPlayer();
            player.Finished += () => Finished(player);
            node = player;
        }
        AddChild(node);
        return node;
    }

    private void Finished(Node node)
    {
        foreach (var voice in _active)
            if (voice.Player == node)
            {
                voice.Handle.Stop();
                return;
            }
    }

    private void Recycle(Voice voice)
    {
        _active.Remove(voice);
        if (voice.Player is AudioStreamPlayer2D local)
        {
            local.Stop();
            local.Stream = null;
            _spatial.Push(local);
        }
        else
        {
            var global = (AudioStreamPlayer)voice.Player;
            global.Stop();
            global.Stream = null;
            _global.Push(global);
        }
    }

    private string ResolveBus(AudioCue cue, string fallback)
    {
        if (!string.IsNullOrWhiteSpace(cue.Bus))
        {
            if (AudioServer.GetBusIndex(cue.Bus) >= 0) return cue.Bus;
            WarnOnce($"{cue.CueId} 无效总线: {cue.Bus}");
        }
        return AudioServer.GetBusIndex(fallback) >= 0 ? fallback : "Master";
    }

    private void PlayNonSpatial(AudioStreamPlayer player, AudioCue cue, AudioStream stream, string fallback, float pitch)
    {
        player.Bus = ResolveBus(cue, fallback);
        player.VolumeDb = cue.VolumeDb;
        player.PitchScale = pitch;
        player.Stream = stream;
        player.Play();
    }

    public void PlayBgm(string cueId)
    {
        if (Lookup(cueId) is { } cue) PlayBgm(cue);
    }

    public void PlayBgm(AudioCue cue)
    {
        if (cue?.Stream == null) return;
        StopBgm();
        if (_music == null)
        {
            _music = new AudioStreamPlayer();
            AddChild(_music);
        }
        PlayNonSpatial(_music, cue, PrepareStream(cue, cue.Stream), "Music", cue.SamplePitchScale());
    }

    public void StopBgm(float fadeSeconds = 0f)
    {
        _fade?.Kill();
        _fade = null;
        if (_music == null) return;
        if (fadeSeconds <= 0 || !_music.Playing)
        {
            _music.Stop();
            _music.Stream = null;
            return;
        }
        _fade = CreateTween();
        _fade.TweenProperty(_music, "volume_db", -80f, fadeSeconds)
            .SetTrans(Tween.TransitionType.Sine).SetEase(Tween.EaseType.Out);
        _fade.TweenCallback(Callable.From(() =>
        {
            _fade = null;
            _music.Stop();
            _music.Stream = null;
        }));
    }

    // 同一音源可用于循环和短音。仅在导入设置与 Cue 不同的情况下复制，绝不改写共享资源。
    private static AudioStream PrepareStream(AudioCue cue, AudioStream stream)
    {
        switch (stream)
        {
            case AudioStreamWav wav when (wav.LoopMode != AudioStreamWav.LoopModeEnum.Disabled) != cue.Loop:
                var copy = (AudioStreamWav)wav.Duplicate();
                if (cue.Loop && copy.LoopEnd <= copy.LoopBegin)
                {
                    copy.LoopBegin = 0;
                    copy.LoopEnd = (int)Math.Round(copy.GetLength() * copy.MixRate);
                }
                copy.LoopMode = cue.Loop ? AudioStreamWav.LoopModeEnum.Forward : AudioStreamWav.LoopModeEnum.Disabled;
                return copy;
            case AudioStreamOggVorbis ogg when ogg.Loop != cue.Loop:
                var oggCopy = (AudioStreamOggVorbis)ogg.Duplicate();
                oggCopy.Loop = cue.Loop;
                return oggCopy;
            case AudioStreamMP3 mp3 when mp3.Loop != cue.Loop:
                var mp3Copy = (AudioStreamMP3)mp3.Duplicate();
                mp3Copy.Loop = cue.Loop;
                return mp3Copy;
            default:
                return stream;
        }
    }
}

