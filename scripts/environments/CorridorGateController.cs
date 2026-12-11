using Godot;
using Kuros.Controllers;
using Kuros.Managers;

namespace Kuros.Environments;

/// <summary>过道两端的本地封锁；消费本房波次/终点事件，不创建BattleArena边界。</summary>
[GlobalClass]
public partial class CorridorGateController : Node2D
{
    [Export] public NodePath WaveManagerPath { get; set; } = new("../WaveSpawnManager");
    [Export] public NodePath CompletionPath { get; set; } = new("../RoomCompletion");
    [Export] public Godot.Collections.Array<NodePath> GatePaths { get; set; } = new() { new("EntranceGate"), new("ExitGate") };
    public bool IsLocked { get; private set; }
    private bool _resolved;
    private WaveSpawnManager? _waves;
    private RoomCompletionController? _completion;
    private readonly System.Collections.Generic.List<BattleExitGate> _gates = new();

    public override void _Ready()
    {
        foreach (var path in GatePaths)
            if (GetNodeOrNull<BattleExitGate>(path) is { } gate && !_gates.Contains(gate)) _gates.Add(gate);
        SetLocked(false);
        _waves = GetNodeOrNull<WaveSpawnManager>(WaveManagerPath);
        _completion = GetNodeOrNull<RoomCompletionController>(CompletionPath);
        if (_waves == null || _completion == null || _gates.Count == 0 || _gates.Count != GatePaths.Count)
        { GD.PushWarning($"{GetPath()}: corridor gates require valid wave, completion and gate paths; left open."); return; }
        _waves.WaveStarted += OnWaveStarted;
        _waves.WaveFailed += OnWaveFailed;
        _completion.Completed += Release;
        if (_completion.IsCompleted || _waves.IsEncounterCompleted) _resolved = true;
        else if (_waves.IsRunning) SetLocked(true);
    }

    private void OnWaveStarted(int index)
    {
        if (!_resolved && _completion?.IsCompleted == false && _waves?.IsRunning == true) SetLocked(true);
    }
    private void OnWaveFailed(int index, string reason) => Release();
    private void Release() { _resolved = true; SetLocked(false); }
    private void SetLocked(bool locked)
    {
        IsLocked = locked;
        foreach (var gate in _gates)
            if (GodotObject.IsInstanceValid(gate) && !gate.IsQueuedForDeletion()) gate.SetClosed(locked);
    }
    public override void _ExitTree()
    {
        if (GodotObject.IsInstanceValid(_waves))
        { _waves!.WaveStarted -= OnWaveStarted; _waves.WaveFailed -= OnWaveFailed; }
        if (GodotObject.IsInstanceValid(_completion)) _completion!.Completed -= Release;
        SetLocked(false);
    }
}
