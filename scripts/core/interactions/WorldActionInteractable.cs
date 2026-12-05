using Godot;
using Kuros.Managers;
using Kuros.Systems.Loot;

namespace Kuros.Core.Interactions;

/// <summary>世界装置共用的靠近提示与按键消费；具体业务留给子类。</summary>
public abstract partial class WorldActionInteractable : BaseInteractable
{
    private const string FocusGroup = "world_action_interactables";
    [Export] public string ActionName { get; set; } = "interact";
    private Area2D _area = null!;
    private Label _hint = null!;
    private static ulong _handledFrame = ulong.MaxValue;
    protected abstract bool CanActivate(GameActor actor);
    protected abstract string GetPrompt(GameActor actor);
    protected abstract void PerformAction(GameActor actor);

    public override void _Ready()
    {
        base._Ready();
        _area = GetNode<Area2D>("InteractArea");
        _hint = GetNode<Label>("HintLabel");
        AddToGroup(FocusGroup);
        _hint.Hide();
    }

    private bool Available(GameActor actor) => IsEnabled && IsVisibleInTree() && CanProcess()
        && !GetTree().Paused && !LootDropMotion.IsInFlight(this)
        && GodotObject.IsInstanceValid(actor) && !actor.IsQueuedForDeletion() && actor.IsInsideTree()
        && actor.IsInGroup("player") && actor.CanProcess() && !actor.IsDeadOrDying
        && actor.IsVisibleInTree() && _area.OverlapsBody(actor);

    protected override bool OnCanInteract(GameActor actor) => Available(actor) && CanActivate(actor);
    protected override void OnInteract(GameActor actor) => PerformAction(actor);

    public override void _Process(double delta)
    {
        GameActor? actor = null;
        foreach (var body in _area.GetOverlappingBodies())
            if (body is GameActor candidate && Available(candidate)) { actor = candidate; break; }
        if (actor == null) { _hint.Hide(); return; }
        WorldActionInteractable nearest = this;
        float distance = GlobalPosition.DistanceSquaredTo(actor.GlobalPosition);
        foreach (var node in GetTree().GetNodesInGroup(FocusGroup))
            if (node is WorldActionInteractable action && action != this && action.Available(actor))
            {
                float other = action.GlobalPosition.DistanceSquaredTo(actor.GlobalPosition);
                if (other < distance || other == distance && action.GetInstanceId() < nearest.GetInstanceId())
                { nearest = action; distance = other; }
            }
        _hint.Visible = nearest == this;
        if (!_hint.Visible) return;
        string prompt = GetPrompt(actor);
        _hint.Text = GameSettingsManager.Instance?.FormatActionPrompt(prompt, ActionName)
            ?? prompt.Replace("{KEY}", InputMap.ActionGetEvents(ActionName) is { Count: > 0 } bindings ? bindings[0].AsText() : "?");
        ulong frame = Engine.GetProcessFrames();
        if (_handledFrame != frame && CanInteract(actor) && SamplePlayer.IsActionJustPressedGlobal(ActionName))
        { _handledFrame = frame; Interact(actor); }
    }
}
