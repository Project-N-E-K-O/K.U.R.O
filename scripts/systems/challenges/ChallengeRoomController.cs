using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Kuros.Controllers;
using Kuros.Core;
using Kuros.Core.Events;
using Kuros.Items.World;
using Kuros.Managers;

namespace Kuros.Systems.Challenges;

/// <summary>房间本地挑战调度。世界生成、波次、封锁和奖励各自保留所有权。</summary>
public partial class ChallengeRoomController : Node2D
{
    public const string ProgressGroup = "challenge_progress_sources";
    [Signal] public delegate void ChallengeSucceededEventHandler();
    [Signal] public delegate void ChallengeFailedEventHandler(string reason);
    [Export] public Godot.Collections.Array<ChallengeDefinition> Definitions { get; set; } = new();
    /// <summary>所有战斗挑战共用的基础波次，按数组顺序执行。</summary>
    [Export] public Godot.Collections.Array<WaveSpawnEntry> BaseWaves { get; set; } = new();
    /// <summary>加波时依次追加前N项，N由词条ExtraWaves决定；不足时配置不可用，不重复基础波次。</summary>
    [Export] public Godot.Collections.Array<WaveSpawnEntry> ExtraWaveTemplates { get; set; } = new();
    [Export] public NodePath WaveManagerPath { get; set; } = new("../WaveSpawnManager");
    [Export] public NodePath ArenaPath { get; set; } = new("../BattleArena");
    [Export] public bool SupportsCounterObjectives { get; set; }
    [Export] public ChallengeSettings Settings { get; set; } = new();
    /// <summary>装配前由楼层传入上下文，不自行查找 StageSession 或目录。</summary>
    public void ConfigureSettings(ChallengeSettings? settings)
    { if (Run == null && settings != null) Settings = (ChallengeSettings)settings.Duplicate(); }
    [Export] public long RandomSeed { get; set; }
    public ChallengeRun? Run { get; private set; }
    public string ConfigurationError { get; private set; } = "";
    public bool CombatActive { get; private set; }
    public bool EntryClosed { get; private set; }
    public bool CanStart => !EntryClosed && Run?.State == ChallengeState.Ready;
    /// <summary>准备界面的只读校验；不改变Run、计时、随机数或家具目标。</summary>
    public bool CanStartWithCurrentConfiguration(out string reason)
    {
        reason="";
        if(!CanStart) { reason=Run==null?ConfigurationError:ChallengeTexts.Get(Run.State==ChallengeState.Failed?"error.cannot_retry":"error.cannot_start"); return false; }
        if(!Run!.IsExternal && !TryBuildCombatWaves(Run.ExtraWaves,out _,out reason)) return false;
        if(Run.Definitions.Any(d=>!Eligible(d))) { reason=ChallengeTexts.Get("error.conditions"); return false; }
        return true;
    }
    public GameActor? ActivePlayer => GodotObject.IsInstanceValid(_player) && !_player!.IsQueuedForDeletion()
        && _player.IsInsideTree() && !_player.IsDeadOrDying ? _player : null;
    /// <summary>宝箱通过其他方式解锁后关闭尚未开始的入口；不伪造挑战成功或重置失败。</summary>
    public void CloseEntry() { if (Run == null || Run.State == ChallengeState.Ready) EntryClosed = true; }
    public int CurrentWave { get; private set; }
    public int TotalWaves => BaseWaves.Count + (Run?.ExtraWaves ?? 0);
    private WaveSpawnManager? _waves;
    private BattleArena? _arena;
    private GameActor? _player;
    private readonly HashSet<ulong> _ownedEnemies = new();
    private readonly List<EnemySpawnManager> _spawners = new();
    private bool _reported;

    public override void _EnterTree() => AddToGroup(ProgressGroup);
    public override void _Ready() => Callable.From(Initialize).CallDeferred();
    private void Initialize()
    {
        if (!IsInsideTree() || IsQueuedForDeletion()) return;
        _waves = GetNodeOrNull<WaveSpawnManager>(WaveManagerPath);
        _arena = GetNodeOrNull<BattleArena>(ArenaPath);
        if (_waves != null)
        { _waves.AllWavesCleared += OnCleared; _waves.WaveFailed += OnWaveFailed; _waves.WaveStarted += OnWaveStarted; }
        if (_arena == null) { ConfigurationError = ChallengeTexts.Get("error.no_arena"); return; }
        if (!Settings.IsValid) { ConfigurationError = ChallengeTexts.Get("error.settings"); return; }
        var candidates = Definitions.Where(d => d?.IsValid == true).Select(Settings.Scale).Where(Eligible).ToList();
        if (candidates.Count == 0) { ConfigurationError = ChallengeTexts.Get("error.no_configuration"); return; }
        var rng = new RandomNumberGenerator(); if (RandomSeed == 0) rng.Randomize(); else rng.Seed = (ulong)RandomSeed;
        int extraWaveCapacity = ExtraWaveTemplates.TakeWhile(IsUsableWave).Count();
        var selected = ChallengeObjectiveSelector.Select(candidates, Settings, BaseWaves.Count, rng, out var error, extraWaveCapacity);
        if (selected == null) { ConfigurationError = error; return; }
        Run = new ChallengeRun(selected, Settings.RequiredCompletedObjectives);
    }
    internal ChallengeRun? PrepareRefresh(ChallengeRun expected)
    {
        if (Run != expected || !CanStart || expected.IsExternal || !Settings.IsValid) return null;
        var candidates = Definitions.Where(d => d?.IsValid == true).Select(Settings.Scale)
            .Where(d => d.Objective != ChallengeObjectiveKind.External && Eligible(d)).ToList();
        using var rng = new RandomNumberGenerator();
        if (RandomSeed == 0) rng.Randomize(); else rng.Seed = (ulong)RandomSeed;
        var selected = ChallengeObjectiveSelector.Select(candidates, Settings, BaseWaves.Count, rng, out _,
            ExtraWaveTemplates.TakeWhile(IsUsableWave).Count(), expected.Definitions);
        return selected == null ? null : new ChallengeRun(selected, Settings.RequiredCompletedObjectives);
    }

    internal bool CommitRefresh(ChallengeRun expected)
    {
        if (PrepareRefresh(expected) is not { } replacement) return false;
        Run = replacement;
        ConfigurationError = "";
        return true;
    }

    private bool Eligible(ChallengeDefinition definition)
    {
        if (definition.Objective == ChallengeObjectiveKind.External) return true;
        if (!TryBuildCombatWaves(definition.ExtraWaves, out var plan, out _)) return false;
        if (definition.Objective == ChallengeObjectiveKind.PreserveFurniture && CountFurniture() == 0) return false;
        if (definition.Objective == ChallengeObjectiveKind.Counters)
        {
            int opportunities = plan.Sum(w => w.SpawnerPaths.Distinct().Sum(path => _waves!.GetNode<EnemySpawnManager>(path).SpawnCount));
            if (!SupportsCounterObjectives || opportunities < definition.TargetCount) return false;
        }
        return true;
    }
    private bool IsUsableWave(WaveSpawnEntry entry) => _waves != null && entry != null && entry.SpawnerPaths.Count > 0
        && entry.SpawnerPaths.All(path => !path.IsEmpty
            && _waves.GetNodeOrNull<EnemySpawnManager>(path) is { SpawnOnReady: false, EnableTrigger: false } manager
            && manager.GetConfiguredEnemyScenes().Count > 0);
    private bool TryBuildCombatWaves(int extraWaves, out Godot.Collections.Array<WaveSpawnEntry> plan, out string error)
    {
        plan = new(); error = "";
        if (_waves == null || BaseWaves.Count == 0 || _waves.SpawnOnReady || _waves.TriggerArea != null)
        { error = ChallengeTexts.Get("error.base_waves"); return false; }
        if (extraWaves < 0 || extraWaves > ExtraWaveTemplates.Count)
        { error = ChallengeTexts.Get("error.extra_waves", ("required", extraWaves), ("available", ExtraWaveTemplates.Count)); return false; }
        foreach (var entry in BaseWaves.Concat(ExtraWaveTemplates.Take(extraWaves)))
        {
            if (!IsUsableWave(entry)) { error = ChallengeTexts.Get("error.wave_configuration", ("wave", plan.Count + 1)); return false; }
            plan.Add(entry);
        }
        return true;
    }
    public bool ContainsWorldPoint(Vector2 point) => GodotObject.IsInstanceValid(_arena) && _arena!.IsInsideTree()
        && !_arena.IsQueuedForDeletion() && new Rect2(-_arena.ArenaSize * .5f, _arena.ArenaSize).HasPoint(_arena.ToLocal(point));
    public int CountFurniture()
    {
        if (_arena == null) return 0;
        return GetTree().GetNodesInGroup("world_items").OfType<RigidBodyWorldItemEntity>().Count(item =>
            !item.IsQueuedForDeletion() && item.ItemDefinition?.IsFurniture == true && !item.IsDisposableCopy
            && item.IsPickupAvailable && item.IsSettledForExpiry && item.IsVisibleInTree()
            && (!item.Destructible || item.CurrentHP > 0) && ContainsWorldPoint(item.PlatformGroundPosition));
    }
    public bool StartChallenge(GameActor player)
    {
        if (Run == null || !CanStart || !GodotObject.IsInstanceValid(player) || player.IsDeadOrDying
            || !player.IsInGroup("player") || !ContainsWorldPoint(player.GlobalPosition)) return false;
        Godot.Collections.Array<WaveSpawnEntry> plan = new();
        if (!Run.IsExternal && !TryBuildCombatWaves(Run.ExtraWaves, out plan, out var error))
        { ConfigurationError = error; return false; }
        if (Run.Definitions.Any(d => !Eligible(d))) { ConfigurationError = ChallengeTexts.Get("error.conditions"); return false; }
        int furnitureCount = Run.Definitions.Any(d => d.Objective == ChallengeObjectiveKind.PreserveFurniture) ? CountFurniture() : 0;
        if (!Run.Start(furnitureCount)) return false;
        ConfigurationError = "";
        _player = player; _player.DamageTaken += OnPlayerDamage;
        CombatChallengeEvents.CounterSucceeded += OnCounter;
        if (Run.IsExternal) return true;
        _waves!.WavePaths = plan;
        foreach (var manager in _waves.WavePaths.SelectMany(w => w.SpawnerPaths)
            .Select(path => _waves.GetNode<EnemySpawnManager>(path)).Distinct())
        { _spawners.Add(manager); manager.EnemySpawned += OnSpawned; }
        CombatActive = true;
        _arena!.TriggerBattleOnce(.2f);
        _waves.StartWaves();
        return true;
    }
    private void OnWaveStarted(int index) => CurrentWave = index + 1;
    private void OnSpawned(Node enemy, int index) { if (enemy is GameActor) _ownedEnemies.Add(enemy.GetInstanceId()); }
    private void OnPlayerDamage(int damage) => Run?.RecordDamage(damage);
    private void OnCounter(GameActor target, GameActor? attacker)
    {
        if (Run?.State != ChallengeState.Running || !CombatActive || !_ownedEnemies.Contains(target.GetInstanceId())
            || !ContainsWorldPoint(target.GlobalPosition)) return;
        if (attacker == _player || attacker?.IsInGroup("companions") == true) Run.RecordCounter();
    }
    private void OnCleared()
    {
        CombatActive = false;
        Run?.CompleteWaves(CountFurniture()); AnnounceResult(); UnsubscribeRun();
    }
    private void OnWaveFailed(int index, string reason)
    {
        CombatActive = false; Run?.Fail(ChallengeTexts.Get("failure.wave", ("reason", reason)));
        _arena?.SetForceLock(false); AnnounceResult(); UnsubscribeRun();
    }
    public void CompleteExternalObjective(string objectiveId)
    {
        if (Run?.CompleteExternal(objectiveId) == true) { AnnounceResult(); UnsubscribeRun(); }
    }
    public override void _Process(double delta)
    {
        if (Run == null) return;
        if (Run.State == ChallengeState.Running)
        {
            Run.Tick(delta);
            if (!GodotObject.IsInstanceValid(_player) || _player!.IsQueuedForDeletion() || _player.IsDeadOrDying) Run.Fail(ChallengeTexts.Get("failure.player_unavailable"));
            AnnounceResult();
        }
    }

    public bool CanDisplayProgressFor(GameActor actor) => IsInsideTree() && !IsQueuedForDeletion()
        && IsVisibleInTree() && ActivePlayer == actor && Run != null
        && (Run.State == ChallengeState.Running || CombatActive) && ContainsWorldPoint(actor.GlobalPosition);

    public ChallengeProgressSnapshot? GetProgressSnapshot()
    {
        if (Run == null) return null;
        int furniture = Run.Definitions.Any(d => d.Objective == ChallengeObjectiveKind.PreserveFurniture) ? CountFurniture() : 0;
        var objectives = Run.Definitions.Select(d => new ChallengeObjectiveProgress(d.Objective, d.ResolvedDisplayName,
            d.Objective switch {
                ChallengeObjectiveKind.DamageLimit => Run.DamageHitCount,
                ChallengeObjectiveKind.PreserveFurniture => furniture,
                ChallengeObjectiveKind.Counters => Run.CounterCount,
                _ => CurrentWave
            }, d.Objective switch {
                ChallengeObjectiveKind.DamageLimit => d.MaxDamageHits,
                ChallengeObjectiveKind.PreserveFurniture or ChallengeObjectiveKind.Counters => d.TargetCount,
                _ => TotalWaves
            }, d.Description, d.ResolvedProgressTextKey)).ToArray();
        var timed = Run.Definitions.FirstOrDefault(d => d.Objective == ChallengeObjectiveKind.TimedClear);
        return new(ChallengeName, Run.State, CurrentWave, TotalWaves, Run.IsExternal, Run.Elapsed,
            timed == null ? null : timed.TimeLimit, objectives, Run.FailureReason);
    }
    private string ReadyDescription()
    {
        int furnitureCount = Run!.Definitions.Any(d => d.Objective == ChallengeObjectiveKind.PreserveFurniture) ? CountFurniture() : 0;
        return string.Join(ChallengeTexts.Get("join.objectives"), Run.Definitions.Select(d => d.GetDescription(furnitureCount)));
    }
    public string ChallengeName => Run == null ? ChallengeTexts.Get("status.unavailable") : string.Join(ChallengeTexts.Get("join.names"), Run.Definitions.Select(d => d.ResolvedDisplayName));
    public string StatusDescription => EntryClosed ? ChallengeTexts.Get("status.entry_closed") : Run == null || !string.IsNullOrEmpty(ConfigurationError) ? ConfigurationError : Run.State switch
    {
        ChallengeState.Ready => ReadyDescription(),
        ChallengeState.Succeeded => ChallengeTexts.Get("status.succeeded", ("completed", Run.CompletedObjectives), ("total", Run.Definitions.Count)),
        ChallengeState.Failed => Run.FailureReason + (CombatActive ? ChallengeTexts.Get("status.clearing_suffix") : ""),
        _ => ChallengeTexts.Get("status.running", ("wave", CurrentWave), ("waves", TotalWaves), ("elapsed", Run.Elapsed),
            ("objectives", string.Join(ChallengeTexts.Get("join.objectives"), Run.Definitions.Select(d => d.Objective switch
        {
            ChallengeObjectiveKind.DamageLimit => ChallengeTexts.Get("legacy.progress.DamageLimit", ("current", Run.DamageHitCount), ("target", d.MaxDamageHits)),
            ChallengeObjectiveKind.TimedClear => ChallengeTexts.Get("legacy.progress.TimedClear", ("seconds", d.TimeLimit)),
            ChallengeObjectiveKind.PreserveFurniture => ChallengeTexts.Get("legacy.progress.PreserveFurniture", ("current", CountFurniture()), ("target", d.TargetCount)),
            ChallengeObjectiveKind.Counters => ChallengeTexts.Get("legacy.progress.Counters", ("current", Run.CounterCount), ("target", d.TargetCount)),
            ChallengeObjectiveKind.External => ChallengeTexts.Get("legacy.progress.External"),
            _ => d.Description
        }))))
    };
    public string StatusText => EntryClosed || Run == null || !string.IsNullOrEmpty(ConfigurationError)
        ? StatusDescription : ChallengeTexts.Get("status.with_name", ("name", ChallengeName), ("description", StatusDescription));
    private void AnnounceResult()
    {
        if (_reported || Run == null || Run.State is ChallengeState.Ready or ChallengeState.Running) return;
        _reported = true;
        if (Run.State == ChallengeState.Succeeded)
        {
            EmitSignal(SignalName.ChallengeSucceeded);
        }
        else EmitSignal(SignalName.ChallengeFailed, Run.FailureReason);
    }
    private void UnsubscribeRun()
    {
        if (GodotObject.IsInstanceValid(_player)) _player!.DamageTaken -= OnPlayerDamage;
        CombatChallengeEvents.CounterSucceeded -= OnCounter;
        foreach (var manager in _spawners) if (GodotObject.IsInstanceValid(manager)) manager.EnemySpawned -= OnSpawned;
        _spawners.Clear();
    }
    public override void _ExitTree()
    {
        UnsubscribeRun();
        if (GodotObject.IsInstanceValid(_waves))
        { _waves!.AllWavesCleared -= OnCleared; _waves.WaveFailed -= OnWaveFailed; _waves.WaveStarted -= OnWaveStarted; }
    }
}
