using Godot;
using Kuros.Audio;
using Kuros.Core.Interactions;

namespace Kuros.Environments;

[Tool, GlobalClass]
public partial class PressurePlate : Node2D, IRunControl
{
    [Export] public PressurePlateVisual? Visual { get; set; }
    [Export] public Area2D? InteractArea { get; set; }

    public bool Lit { get; private set; }
    bool IRunControl.Available => WorldInteractionFocus.Valid(InteractArea) && IsAncestorOf(InteractArea!);
    bool IRunControl.Active => Lit;

    public override void _Ready() => Visual?.ShowState(Lit);

    internal bool ContainsFoot(Vector2 foot) => WorldInteractionFocus.Valid(InteractArea)
        && IsAncestorOf(InteractArea!) && WorldActionInteractable.ContainsPoint(InteractArea!, foot);

    internal void SetPressed(bool pressed)
    {
        if (Lit == pressed) return;
        Lit = pressed;
        Visual?.ShowState(Lit);
        if (pressed && AudioManager.Instance is { } audio && audio.Cooperation?.LeverPress is { } cue)
            audio.PlayAt(cue, this);
    }
}
