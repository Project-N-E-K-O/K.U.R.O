using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Godot;
using Godot.Collections;
using Kuros.Core;

namespace Kuros.Controllers;

/// <summary>
/// 顺序执行 WavePaths 中的波次，每波同时启动 SpawnerPaths 中的所有 EnemySpawnManager。
/// 等待所有生成器完成且本波敌人全部死亡后进入下一波；整个序列保持 BattleArena 锁定。
/// 生成器的 SpawnOnReady/EnableTrigger 应关闭。WavePaths 留空时，按直属生成器顺序各执行一波。
/// </summary>
[GlobalClass]
public partial class WaveSpawnManager : Node2D
{
    [ExportCategory("波次配置")]
    [Export] public Array<WaveSpawnEntry> WavePaths { get; set; } = new();
    [Export(PropertyHint.Range, "0,30,0.1")] public float WaveClearDelay { get; set; } = 1.5f;
    [Export(PropertyHint.Range, "0.1,5,0.1")] public float PollInterval { get; set; } = 0.5f;

    [ExportCategory("触发器")]
    [Export] public Area2D? TriggerArea { get; set; }
    [Export] public string TriggerGroupName { get; set; } = "player";
    [Export] public bool TriggerOnce { get; set; } = true;
    [Export] public bool SpawnOnReady { get; set; }

    [ExportCategory("联动 BattleArena")]
    [Export] public NodePath BattleArenaPath { get; set; } = new();

    [ExportCategory("调试")]
    [Export] public bool LogWaveEvents { get; set; } = true;

    [Signal] public delegate void WaveStartedEventHandler(int waveIndex);
    [Signal] public delegate void WaveClearedEventHandler(int waveIndex);
    [Signal] public delegate void AllWavesClearedEventHandler();
    [Signal] public delegate void WaveFailedEventHandler(int waveIndex, string reason);

    private sealed record Wave(string Name, List<EnemySpawnManager> Spawners);
    private readonly List<Wave> _waves = new();
    private readonly List<EnemySpawnManager> _activeManagers = new();
    private readonly List<Node> _currentWaveEnemies = new();
    private readonly HashSet<ulong> _currentWaveEnemyIds = new();
    private readonly List<GameActor> _spawnedEnemies = new();
    private readonly HashSet<ulong> _spawnedEnemyIds = new();
    private CancellationTokenSource? _runCancellation;
    private bool _isRunning;
    private bool _hasTriggered;
    private Kuros.Managers.BattleArena? _battleArena;

    public bool IsRunning => _isRunning;
    public bool IsEncounterCompleted { get; private set; }
    public IReadOnlyList<GameActor> SpawnedEnemies => _spawnedEnemies;
    public IReadOnlyCollection<ulong> SpawnedEnemyIds => _spawnedEnemyIds;

    /// <summary>终点达成：取消后续波次及在途生成，不伪造逐波清场或挑战成功。</summary>
    public void CompleteEncounter()
    {
        if (IsEncounterCompleted) return;
        IsEncounterCompleted = true;
        foreach (var manager in _waves.SelectMany(w => w.Spawners).Distinct())
            if (GodotObject.IsInstanceValid(manager)) manager.StopSpawning();
        _runCancellation?.Cancel();
        SetArenaLock(false);
    }

    public override void _Ready()
    {
        if (!BattleArenaPath.IsEmpty)
            _battleArena = GetNodeOrNull<Kuros.Managers.BattleArena>(BattleArenaPath);
        if (TriggerArea != null)
            TriggerArea.BodyEntered += OnTriggerBodyEntered;
        if (SpawnOnReady)
            StartWaves();
    }

    public override void _ExitTree()
    {
        _runCancellation?.Cancel();
        DetachActiveManagers();
        SetArenaLock(false, interrupted: true);
        if (GodotObject.IsInstanceValid(TriggerArea))
            TriggerArea!.BodyEntered -= OnTriggerBodyEntered;
    }

    public void StartWaves()
    {
        if (IsEncounterCompleted || _isRunning || (TriggerOnce && _hasTriggered) || !IsInsideTree()) return;
        if (!BuildWaves(out string error))
        {
            ReportFailure(-1, error);
            return;
        }

        _hasTriggered = true;
        _isRunning = true;
        _spawnedEnemies.Clear();
        _spawnedEnemyIds.Clear();
        var cancellation = new CancellationTokenSource();
        _runCancellation = cancellation;
        _ = RunWavesAsync(cancellation);
    }

    public void ResetTrigger() => _hasTriggered = false;

    private async Task RunWavesAsync(CancellationTokenSource cancellation)
    {
        CancellationToken token = cancellation.Token;
        int currentWave = -1;
        bool completed = false;
        try
        {
            SetArenaLock(true);
            for (int i = 0; i < _waves.Count; i++)
            {
                token.ThrowIfCancellationRequested();
                currentWave = i;
                var wave = _waves[i];
                _currentWaveEnemies.Clear();
                _currentWaveEnemyIds.Clear();

                // 在任何生成器启动前完成订阅，避免立即完成或同时出场时漏记敌人。
                foreach (var manager in wave.Spawners)
                {
                    if (!GodotObject.IsInstanceValid(manager) || manager.IsQueuedForDeletion()
                        || !manager.IsInsideTree() || manager.IsSpawning)
                        throw new InvalidOperationException($"{wave.Name} 的生成器已失效或正在生成。");
                    manager.EnemySpawned += OnEnemySpawned;
                    _activeManagers.Add(manager);
                }

                if (LogWaveEvents)
                    GD.Print($"[{Name}] ▶ {wave.Name} 开始，{wave.Spawners.Count} 个生成器");
                EmitSignal(SignalName.WaveStarted, i);
                token.ThrowIfCancellationRequested();

                var tasks = new Task<bool>[wave.Spawners.Count];
                for (int j = 0; j < wave.Spawners.Count; j++)
                    tasks[j] = wave.Spawners[j].SpawnForWaveAsync();
                bool[] results = await Task.WhenAll(tasks).WaitAsync(token);
                token.ThrowIfCancellationRequested();
                DetachActiveManagers();
                if (System.Array.Exists(results, success => !success))
                    throw new InvalidOperationException($"{wave.Name} 有生成器未能完成，请检查敌人池和生成日志。");

                while (HasLivingEnemies())
                    await WaitSecondsAsync(Mathf.Max(0.01f, PollInterval)).WaitAsync(token);
                token.ThrowIfCancellationRequested();

                if (LogWaveEvents) GD.Print($"[{Name}] ✔ {wave.Name} 已消灭");
                EmitSignal(SignalName.WaveCleared, i);
                token.ThrowIfCancellationRequested();
                if (i < _waves.Count - 1 && WaveClearDelay > 0f)
                    await WaitSecondsAsync(WaveClearDelay).WaitAsync(token);
            }
            completed = true;
        }
        catch (OperationCanceledException) { }
        catch (Exception exception)
        {
            if (!token.IsCancellationRequested && GodotObject.IsInstanceValid(this) && IsInsideTree())
                ReportFailure(currentWave, exception.Message);
        }
        finally
        {
            DetachActiveManagers();
            SetArenaLock(false, interrupted: !completed && !IsEncounterCompleted);
            _isRunning = false;
            _runCancellation = null;
            cancellation.Dispose();
        }

        if (completed && GodotObject.IsInstanceValid(this) && IsInsideTree() && !IsQueuedForDeletion())
            EmitSignal(SignalName.AllWavesCleared);
    }

    private async Task WaitSecondsAsync(float seconds)
    {
        var timer = GetTree().CreateTimer(seconds);
        await timer.ToSignal(timer, SceneTreeTimer.SignalName.Timeout);
    }

    private bool HasLivingEnemies()
    {
        foreach (var enemy in _currentWaveEnemies)
        {
            if (!GodotObject.IsInstanceValid(enemy) || enemy.IsQueuedForDeletion()) continue;
            if (enemy is not GameActor actor || !actor.IsDeadOrDying) return true;
        }
        return false;
    }

    private void OnEnemySpawned(Node enemy, int index)
    {
        if (GodotObject.IsInstanceValid(enemy) && _currentWaveEnemyIds.Add(enemy.GetInstanceId()))
            _currentWaveEnemies.Add(enemy);
        if (enemy is GameActor actor && _spawnedEnemyIds.Add(actor.GetInstanceId())) _spawnedEnemies.Add(actor);
    }

    private void DetachActiveManagers()
    {
        foreach (var manager in _activeManagers)
            if (GodotObject.IsInstanceValid(manager))
                manager.EnemySpawned -= OnEnemySpawned;
        _activeManagers.Clear();
    }

    private void SetArenaLock(bool locked, bool interrupted = false)
    {
        if (GodotObject.IsInstanceValid(_battleArena) && !_battleArena!.IsQueuedForDeletion())
            _battleArena.ApplyForceLock(locked, interrupted);
    }

    private void ReportFailure(int index, string reason)
    {
        GD.PushWarning($"[{Name}] 波次失败：{reason}");
        EmitSignal(SignalName.WaveFailed, index, reason);
    }

    private void OnTriggerBodyEntered(Node2D body)
    {
        if (!string.IsNullOrWhiteSpace(TriggerGroupName) && !body.IsInGroup(TriggerGroupName)) return;
        Callable.From(() =>
        {
            if (GodotObject.IsInstanceValid(this) && IsInsideTree() && !IsQueuedForDeletion()
                && Kuros.Scenes.RoomScope2D.AcceptsEntry(TriggerArea, body)) StartWaves();
        }).CallDeferred();
    }

    private bool BuildWaves(out string error)
    {
        _waves.Clear();
        error = "";
        if (WavePaths.Count == 0)
        {
            foreach (var child in GetChildren())
                if (child is EnemySpawnManager manager)
                    _waves.Add(new Wave($"Wave {_waves.Count + 1}", new List<EnemySpawnManager> { manager }));
        }
        else
        {
            foreach (var entry in WavePaths)
            {
                int index = _waves.Count + 1;
                if (entry == null || entry.SpawnerPaths.Count == 0)
                {
                    error = $"WavePaths 第 {index} 波没有配置 SpawnerPaths。";
                    return false;
                }
                var managers = new List<EnemySpawnManager>();
                var seen = new HashSet<ulong>();
                foreach (NodePath path in entry.SpawnerPaths)
                {
                    var manager = path.IsEmpty ? null : GetNodeOrNull<EnemySpawnManager>(path);
                    if (manager == null)
                    {
                        error = $"WavePaths 第 {index} 波的路径 '{path}' 不是有效的 EnemySpawnManager。";
                        return false;
                    }
                    if (seen.Add(manager.GetInstanceId())) managers.Add(manager);
                }
                string name = string.IsNullOrWhiteSpace(entry.WaveName) ? $"Wave {index}" : entry.WaveName;
                _waves.Add(new Wave(name, managers));
            }
        }
        if (_waves.Count == 0)
        {
            error = "没有配置波次，也未发现直属 EnemySpawnManager。";
            return false;
        }
        return true;
    }
}
