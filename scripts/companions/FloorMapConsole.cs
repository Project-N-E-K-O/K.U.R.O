using Godot;
using Kuros.Core.Interactions;
using Kuros.Scenes;
using Kuros.UI;

namespace Kuros.Companions;

/// <summary>由已装配的治疗房提供本层地图。破解进度只属于当前操作。</summary>
[GlobalClass]
public partial class FloorMapConsole : CompanionInteractable2D, ICommandHighlight
{
    [Export(PropertyHint.Range, "0.1,60,0.1,or_greater")] public float HackSeconds { get; set; } = 3f;
    [Export] public CanvasItem? Outline { get; set; }

    private RoomScope2D? _room;
    private CharacterBody2D? _player;
    private StageTestMinimap? _map;
    private double _elapsed;
    private bool _pointed;

    internal void Bind(RoomScope2D room, CharacterBody2D player, StageTestMinimap map)
    {
        _room = room;
        _player = player;
        _map = map;
    }

    public override void _EnterTree()
    {
        base._EnterTree();
        Activated += BeginHack;
        Released += EndHack;
    }

    public override void _ExitTree()
    {
        SetCommandHighlighted(false);
        base._ExitTree();
        Activated -= BeginHack;
        Released -= EndHack;
        _map = null;
        _room = null;
        _player = null;
    }

    public override bool CanUse(P2CompanionController actor) =>
        base.CanUse(actor) && Mode == InteractionMode.Hold && float.IsFinite(HackSeconds) && HackSeconds > 0
        && actor.Tasks?.Cracking is { AllowMapReveal: true } && actor.StationAllowsSkills
        && actor.Player is { IsDeadOrDying: false, IsDowned: false, IsFalling: false } player && player == _player
        && WorldInteractionFocus.Valid(_map) && _map!.CanHack(this) && WorldInteractionFocus.Valid(_room)
        && _room!.Contains(GlobalPosition) && _room.Contains(Point)
        && RoomScope2D.TryResolve(player, out var current) && current == _room;

    public void SetCommandHighlighted(bool highlighted)
    {
        _pointed = highlighted;
        if (IsInstanceValid(Outline)) Outline.Visible = highlighted && Holder == null;
    }

    private void BeginHack(P2CompanionController actor)
    {
        _elapsed = 0;
        if (IsInstanceValid(Outline)) Outline.Hide();
        _map!.BeginHack(this);
    }

    private void EndHack(P2CompanionController actor)
    {
        _elapsed = 0;
        if (WorldInteractionFocus.Valid(_map)) _map!.CancelHack(this);
        if (_pointed && CanUse(actor)) SetCommandHighlighted(true);
    }

    internal override void TickHold(P2CompanionController actor, float delta)
    {
        _elapsed += delta;
        if (!_map!.ReportHack(this, (float)(_elapsed / HackSeconds)))
        {
            actor.Tasks!.Cancel();
            return;
        }
        if (_elapsed < HackSeconds) return;
        if (_map.TryRevealFloor(this)) actor.Tasks!.CompleteHold(this);
        else actor.Tasks!.Cancel();
    }
}
