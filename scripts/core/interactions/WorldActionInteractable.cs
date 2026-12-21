using Godot;
using Kuros.Managers;
using Kuros.Systems.Loot;
using Kuros.UI;
using System;

namespace Kuros.Core.Interactions;

/// <summary>世界装置共用的靠近提示与按键消费；具体业务留给子类。</summary>
public abstract partial class WorldActionInteractable : BaseInteractable, IWorldInteractionSource
{
    [Export] public string ActionName { get; set; } = "interact";
    [Export] public NodePath BubbleAnchorPath { get; set; } = new("BubbleAnchor");
    [Export] public PackedScene? BubbleScene { get; set; }
    private Area2D _area = null!;

    // 无实体碰撞的同伴只读预览，使用与玩家交互区同一组形状。
    internal bool ContainsInteractionPoint(Vector2 point)
        => ContainsPoint(_area,point);

    internal static bool ContainsPoint(Area2D _area, Vector2 point)
    {
        if (!WorldInteractionFocus.Valid(_area) || (!_area.Monitoring && !_area.Monitorable)) return false;
        foreach (uint owner in _area.GetShapeOwners())
        {
            if (_area.IsShapeOwnerDisabled(owner)) continue;
            var local = (_area.GlobalTransform * _area.ShapeOwnerGetTransform(owner)).AffineInverse() * point;
            for (int i = 0; i < _area.ShapeOwnerGetShapeCount(owner); i++)
            {
                var shape = _area.ShapeOwnerGetShape(owner, i);
                if (shape is CircleShape2D circle && local.LengthSquared() <= circle.Radius * circle.Radius) return true;
                if (shape is RectangleShape2D rect && new Rect2(-rect.Size/2, rect.Size).HasPoint(local)) return true;
                if (shape is ConvexPolygonShape2D poly && Geometry2D.IsPointInPolygon(local,poly.Points)) return true;
                if (shape is CapsuleShape2D cap && new Vector2(local.X,
                    Mathf.Max(0, Mathf.Abs(local.Y)-cap.Height/2+cap.Radius)).Length() <= cap.Radius) return true;
            }
        }
        return false;
    }
    private Label _hint = null!;
    public Node InteractionNode => this;
    public virtual Vector2 InteractionPosition => GlobalPosition;
    public virtual bool AutoOpenBubble => false;
    public Node2D BubbleAnchor => GetNodeOrNull<Node2D>(BubbleAnchorPath) ?? this;
    public virtual bool HasInteractionBubble(GameActor actor) => false;
    public virtual InteractionBubbleData DescribeBubble(GameActor actor) => new("","","",false);
    public virtual bool ConfirmBubble(GameActor actor, InteractionBubbleData expected) => false;
    public void RetractWorldHint(Action completed)
        => _hint.GetNode<KeyHintPresenter>("KeyHintPresenter").HideAndNotify(completed);
    /// <summary>本帧进入交互范围的有效玩家，供装置显示靠近效果；不要求当前可执行交互。</summary>
    protected GameActor? NearbyPlayer { get; private set; }
    /// <summary>复用本帧提示判定的焦点，避免范围重叠时多个物品同时高亮。</summary>
    protected bool HasInteractionFocus { get; private set; }
    protected abstract bool CanActivate(GameActor actor);
    protected abstract string GetPrompt(GameActor actor);
    protected abstract void PerformAction(GameActor actor);

    public override void _Ready()
    {
        base._Ready();
        _area = GetNode<Area2D>("InteractArea");
        _hint = GetNode<Label>("HintLabel");
        Kuros.UI.KeyHintPresenter.Attach(_hint, actionName: ActionName);
        AddToGroup(WorldInteractionFocus.Group);
        InteractionBubblePresenter.Ensure(this);
        _hint.Hide();
    }

    public virtual bool IsInteractionAvailable(GameActor actor) => IsEnabled && IsVisibleInTree() && CanProcess()
        && !GetTree().Paused && !LootDropMotion.IsInFlight(this)
        && GodotObject.IsInstanceValid(actor) && !actor.IsQueuedForDeletion() && actor.IsInsideTree()
        && actor.IsInGroup("player") && actor.CanProcess() && !actor.IsDeadOrDying && !actor.IsDowned
        && actor.IsVisibleInTree() && _area.OverlapsBody(actor);

    protected override bool OnCanInteract(GameActor actor) => IsInteractionAvailable(actor) && CanActivate(actor);
    protected override void OnInteract(GameActor actor) => PerformAction(actor);

    public GameActor? FindInteractionPlayer()
    {
        foreach (var body in _area.GetOverlappingBodies())
            if (body is GameActor candidate && IsInteractionAvailable(candidate)) return candidate;
        return null;
    }
    public override void _Process(double delta)
    {
        var actor = FindInteractionPlayer();
        NearbyPlayer = actor;
        HasInteractionFocus = actor != null && ReferenceEquals(WorldInteractionFocus.Resolve(actor), this);
        if (actor == null) { _hint.Hide(); return; }
        var presenter = InteractionBubblePresenter.For(this);
        _hint.Visible = HasInteractionFocus && !AutoOpenBubble && presenter?.Owns(this) != true;
        if (!_hint.Visible) return;
        string prompt = GetPrompt(actor);
        _hint.Text = GameSettingsManager.Instance?.FormatActionPrompt(prompt, ActionName)
            ?? prompt.Replace("{KEY}", InputMap.ActionGetEvents(ActionName) is { Count: > 0 } bindings ? bindings[0].AsText() : "?");
        if (CanInteract(actor) && SamplePlayer.IsActionJustPressedGlobal(ActionName))
        { WorldInteractionFocus.Consume(ActionName); Interact(actor); }
    }
}
