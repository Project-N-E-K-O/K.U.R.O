using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Kuros.Controllers;
using Kuros.Core;
using Kuros.Core.Events;
using Kuros.Environments;
using Kuros.Items.World;
using Kuros.Managers;

namespace Kuros.Systems.Challenges;

/// <summary>房间本地挑战调度。世界生成、波次、封锁和奖励各自保留所有权。</summary>
public partial class ChallengeRoomController : Node2D
{
    [Signal] public delegate void ChallengeSucceededEventHandler();
    [Signal] public delegate void ChallengeFailedEventHandler(string reason);
    [Export] public Godot.Collections.Array<ChallengeDefinition> Definitions { get; set; } = new();
    [Export] public Godot.Collections.Array<WaveSpawnEntry> BaseWaves { get; set; } = new();
    [Export] public NodePath WaveManagerPath { get; set; } = new("../WaveSpawnManager");
    [Export] public NodePath ArenaPath { get; set; } = new("../BattleArena");
    [Export] public NodePath ChestPath { get; set; } = new("../RewardChest");
    [Export] public bool SupportsCounterObjectives { get; set; }
    [Export] public ChallengeSettings Settings { get; set; } = new();
    /// <summary>装配前由楼层传入上下文，不自行查找 StageSession 或目录。</summary>
    public void ConfigureSettings(ChallengeSettings? settings)
    { if (Run == null && settings != null) Settings = (ChallengeSettings)settings.Duplicate(); }
    [Export] public long RandomSeed { get; set; }
    public ChallengeRun? Run { get; private set; }
    public string ConfigurationError { get; private set; } = "";
    public bool CombatActive { get; private set; }
    public int CurrentWave { get; private set; }
    public int TotalWaves => BaseWaves.Count + (Run?.ExtraWaves ?? 0);
    private WaveSpawnManager? _waves;
    private BattleArena? _arena;
    private RewardChest? _chest;
    private GameActor? _player;
    private Label _hud = null!;
    private readonly HashSet<ulong> _ownedEnemies = new();
    private readonly List<EnemySpawnManager> _spawners = new();
    private bool _reported;

    public override void _Ready() => Callable.From(Initialize).CallDeferred();
    private void Initialize()
    {
        if (!IsInsideTree() || IsQueuedForDeletion()) return;
        _waves = GetNodeOrNull<WaveSpawnManager>(WaveManagerPath);
        _arena = GetNodeOrNull<BattleArena>(ArenaPath);
        _chest = GetNodeOrNull<RewardChest>(ChestPath);
        if (_waves != null)
        { _waves.AllWavesCleared += OnCleared; _waves.WaveFailed += OnWaveFailed; _waves.WaveStarted += OnWaveStarted; }
        var layer = new CanvasLayer { Name = "ChallengeHUD", Layer = 5 }; AddChild(layer);
        _hud = new Label { Position = new Vector2(32, 180), Size = new Vector2(850, 180),
            AutowrapMode = TextServer.AutowrapMode.WordSmart, MouseFilter = Control.MouseFilterEnum.Ignore };
        _hud.AddThemeFontOverride("font", GD.Load<Font>("res://assets/fonts/NotoSansSC-VF.ttf"));
        _hud.AddThemeFontSizeOverride("font_size", 26);
        _hud.AddThemeConstantOverride("outline_size", 8); _hud.AddThemeColorOverride("font_outline_color", new Color(.05f,.07f,.1f));
        layer.AddChild(_hud); _hud.Hide();
        if (_arena == null || _chest == null) { ConfigurationError = "挑战缺少区域或宝箱"; return; }
        if (!Settings.IsValid) { ConfigurationError = "挑战难度配置无效"; return; }
        var candidates = Definitions.Where(d => d?.IsValid == true).Select(Settings.Scale).Where(Eligible).ToList();
        if (candidates.Count == 0) { ConfigurationError = "没有可行的挑战配置"; return; }
        var rng = new RandomNumberGenerator(); if (RandomSeed == 0) rng.Randomize(); else rng.Seed = (ulong)RandomSeed;
        var selected = ChallengeObjectiveSelector.Select(candidates, Settings, BaseWaves.Count, rng, out var error);
        if (selected == null) { ConfigurationError = error; return; }
        Run = new ChallengeRun(selected, Settings.RequiredCompletedObjectives);
    }
    private bool Eligible(ChallengeDefinition definition)
    {
        if (definition.Objective == ChallengeObjectiveKind.External) return true;
        if (_waves == null || BaseWaves.Count == 0) return false;
        if (_waves.SpawnOnReady || _waves.TriggerArea != null) return false;
        if (BaseWaves.Any(w => w == null || w.SpawnerPaths.Count == 0
            || w.SpawnerPaths.Any(path => path.IsEmpty || _waves.GetNodeOrNull<EnemySpawnManager>(path) == null))) return false;
        if (BaseWaves.SelectMany(w => w.SpawnerPaths).Select(path => _waves.GetNode<EnemySpawnManager>(path))
            .Any(s => s.SpawnOnReady || s.EnableTrigger || s.GetConfiguredEnemyScenes().Count == 0)) return false;
        if (definition.Objective == ChallengeObjectiveKind.PreserveFurniture && CountFurniture() < definition.TargetCount) return false;
        if (definition.Objective == ChallengeObjectiveKind.Counters)
        {
            int opportunities = BaseWaves.Sum(w => w.SpawnerPaths.Sum(path => _waves.GetNode<EnemySpawnManager>(path).SpawnCount));
            if (!SupportsCounterObjectives || opportunities < definition.TargetCount) return false;
        }
        return true;
    }
    public bool ContainsWorldPoint(Vector2 point) => _arena != null && new Rect2(-_arena.ArenaSize * .5f, _arena.ArenaSize).HasPoint(_arena.ToLocal(point));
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
        if (Run?.State != ChallengeState.Ready || !GodotObject.IsInstanceValid(player) || player.IsDeadOrDying
            || !player.IsInGroup("player") || !ContainsWorldPoint(player.GlobalPosition)) return false;
        if (Run.Definitions.Any(d => !Eligible(d))) { ConfigurationError = "当前家具或波次条件不足，无法启动"; return false; }
        if (!Run.Start()) return false;
        ConfigurationError = "";
        _player = player; _player.DamageTaken += OnPlayerDamage;
        CombatChallengeEvents.CounterSucceeded += OnCounter;
        if (Run.IsExternal) return true;
        _waves!.WavePaths = new Godot.Collections.Array<WaveSpawnEntry>(BaseWaves);
        for (int i = 0; i < Run.ExtraWaves; i++) _waves.WavePaths.Add(BaseWaves[i % BaseWaves.Count]);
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
        CombatActive = false; Run?.Fail("波次生成失败：" + reason);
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
            if (!GodotObject.IsInstanceValid(_player) || _player!.IsQueuedForDeletion() || _player.IsDeadOrDying) Run.Fail("玩家已倒下或离开");
            AnnounceResult();
        }
        if (GodotObject.IsInstanceValid(_hud))
        {
            _hud.Visible = _player != null && GodotObject.IsInstanceValid(_player) && ContainsWorldPoint(_player.GlobalPosition)
                && (Run.State == ChallengeState.Running || CombatActive);
            _hud.Text = StatusText;
        }
    }
    public string StatusText => Run == null || !string.IsNullOrEmpty(ConfigurationError) ? ConfigurationError :
        string.Join(" / ", Run.Definitions.Select(d => d.DisplayName)) + "\n" + (Run.State switch
    {
        ChallengeState.Ready => string.Join("\n", Run.Definitions.Select(d => d.Description)),
        ChallengeState.Succeeded => $"完成{Run.CompletedObjectives}/{Run.Definitions.Count}项，宝箱已解锁",
        ChallengeState.Failed => Run.FailureReason + (CombatActive ? "；清场后解除封锁" : ""),
        _ => $"波次{CurrentWave}/{TotalWaves}  耗时{Run.Elapsed:0.0}秒\n" + string.Join("\n",Run.Definitions.Select(d => d.Objective switch
        {
            ChallengeObjectiveKind.NoDamage => $"累计受伤{Run.DamageReceived}",
            ChallengeObjectiveKind.TimedClear => $"限时{d.TimeLimit:0.0}秒，清场后结算",
            ChallengeObjectiveKind.PreserveFurniture => $"家具{CountFurniture()}/{d.TargetCount}",
            ChallengeObjectiveKind.Counters => $"反制{Run.CounterCount}/{d.TargetCount}",
            ChallengeObjectiveKind.External => "等待机关或谜题完成",
            _ => d.Description
        }))
    });
    private void AnnounceResult()
    {
        if (_reported || Run == null || Run.State is ChallengeState.Ready or ChallengeState.Running) return;
        _reported = true;
        if (Run.State == ChallengeState.Succeeded)
        {
            _chest?.ConfigureRewardContext(Settings.DifficultyTier, Run.CompletedObjectives);
            _chest?.Unlock(); EmitSignal(SignalName.ChallengeSucceeded);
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
