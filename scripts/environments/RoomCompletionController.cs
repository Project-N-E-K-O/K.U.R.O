using System.Linq;
using Godot;
using Kuros.Controllers;
using Kuros.Core;
using Kuros.Fx;

namespace Kuros.Environments;

public enum RoomCompletionTrigger { EnterGoalArea, ChestOpeningStarted }

/// <summary>穿越房的单次终点结算。只处理指定波次的敌人与攻击物，不接管宝箱发奖或词条挑战。</summary>
[GlobalClass]
public partial class RoomCompletionController : Node
{
    [Signal] public delegate void CompletedEventHandler();
    [Export] public bool IsEnabled { get; set; } = true;
    [Export] public RoomCompletionTrigger CompletionTrigger { get; set; }
    [Export] public NodePath WaveManagerPath { get; set; } = new("../WaveSpawnManager");
    [Export] public NodePath GoalAreaPath { get; set; } = new("../RewardChest/GoalArea");
    [Export] public NodePath ChestPath { get; set; } = new("../RewardChest");
    /// <summary>可选的潜入路线。玩家触发第一波后本次遭遇只能亲自开箱。</summary>
    [Export] public bool DisableCompanionOpenOnWaveStart { get; set; }
    [Export] public bool DropLootOnCompletion { get; set; }
    [Export] public bool GrantExperienceOnCompletion { get; set; }
    [Export] public bool ClearAttackEffectsOnCompletion { get; set; } = true;
    public bool IsCompleted { get; private set; }
    private WaveSpawnManager? _waves;
    private Area2D? _goal;
    private RewardChest? _chest;

    public override void _Ready()
    {
        _waves = GetNodeOrNull<WaveSpawnManager>(WaveManagerPath);
        if (_waves == null) { GD.PushWarning($"{GetPath()}: RoomCompletionController requires a WaveSpawnManager."); return; }
        if (CompletionTrigger == RoomCompletionTrigger.EnterGoalArea)
        {
            _goal = GetNodeOrNull<Area2D>(GoalAreaPath);
            if (_goal == null) { GD.PushWarning($"{GetPath()}: GoalArea is missing."); return; }
            _goal.BodyEntered += OnGoalEntered;
            Callable.From(CheckInitialOverlap).CallDeferred();
        }
        else
        {
            _chest = GetNodeOrNull<RewardChest>(ChestPath);
            if (_chest == null) { GD.PushWarning($"{GetPath()}: RewardChest is missing."); return; }
            _chest.OpeningStarted += OnChestOpening;
            if (DisableCompanionOpenOnWaveStart) _waves.WaveStarted += OnWaveStarted;
        }
    }

    private void CheckInitialOverlap()
    {
        if (!GodotObject.IsInstanceValid(_goal) || !IsInsideTree()) return;
        foreach (var body in _goal!.GetOverlappingBodies()) OnGoalEntered(body);
    }

    private void OnGoalEntered(Node2D body)
    {
        if (body is not GameActor actor || !actor.IsInGroup("player")) return;
        // 死亡状态会停用碰撞体；在物理信号回调结束后再执行。
        Callable.From(() =>
        {
            if (GodotObject.IsInstanceValid(this) && IsInsideTree()
                && GodotObject.IsInstanceValid(actor) && GodotObject.IsInstanceValid(_goal)
                && _goal!.OverlapsBody(actor)) TryComplete(actor);
        }).CallDeferred();
    }

    private void OnChestOpening(GameActor actor) => TryComplete(actor);

    private void OnWaveStarted(int index)
    {
        if (IsEnabled && !IsCompleted && GodotObject.IsInstanceValid(_chest))
            _chest!.AllowCompanionOpen = false;
    }

    public bool TryComplete(GameActor actor)
    {
        if (!IsEnabled || IsCompleted || !IsInsideTree() || IsQueuedForDeletion() || GetTree().Paused
            || !GodotObject.IsInstanceValid(_waves) || !GodotObject.IsInstanceValid(actor)
            || !actor.IsInsideTree() || actor.IsQueuedForDeletion() || !actor.IsInGroup("player")
            || actor.IsDeadOrDying || !actor.CanProcess() || !actor.IsVisibleInTree()) return false;
        IsCompleted = true;
        _waves!.CompleteEncounter();
        foreach (var enemy in _waves.SpawnedEnemies.ToArray())
            if (GodotObject.IsInstanceValid(enemy))
                enemy.DefeatForRoomCompletion(DropLootOnCompletion, GrantExperienceOnCompletion);
        if (ClearAttackEffectsOnCompletion) EnemyAttackLifetime.Clear(GetTree(), _waves.SpawnedEnemyIds);
        EmitSignal(SignalName.Completed);
        return true;
    }

    public override void _ExitTree()
    {
        if (GodotObject.IsInstanceValid(_waves)) _waves!.WaveStarted -= OnWaveStarted;
        if (GodotObject.IsInstanceValid(_goal)) _goal!.BodyEntered -= OnGoalEntered;
        if (GodotObject.IsInstanceValid(_chest)) _chest!.OpeningStarted -= OnChestOpening;
    }
}
