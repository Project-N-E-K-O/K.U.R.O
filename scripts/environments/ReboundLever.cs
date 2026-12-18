using Godot;
using Kuros.Companions;
using Kuros.Core;
using Kuros.Core.Interactions;
using Kuros.Scenes;

namespace Kuros.Environments;

/// <summary>一次按下开启计时，保持按下时补满，所有操作者松开后回弹。</summary>
[GlobalClass]
public partial class ReboundLever : WorldActionInteractable
{
    [Export(PropertyHint.Range, "0.1,60,0.1,or_greater")] public float ReturnSeconds { get; set; } = 5f;
    [Export] public CompanionInteractable2D? CompanionHandle { get; set; }
    [Export(PropertyHint.Range, "0,5,0.1,or_greater")] public float WarnAtSeconds { get; set; } = 1;
    [Export] public AudioStreamPlayer2D? WarningSound { get; set; }
    private GameActor? _operator;
    public float Remaining { get; private set; }
    public long Cycle { get; private set; }
    public bool WindowOpen => IsEnabled && Remaining > 0;
    public bool Held => _operator != null || CompanionHandle?.Holder != null;
    public bool IsWarning => WindowOpen && !Held && Remaining <= WarnAtSeconds;
    public float Fraction => Mathf.Clamp(Remaining / Duration, 0, 1);
    private float Duration => Mathf.Max(0.1f, ReturnSeconds);

    public override void _Ready()
    {
        base._Ready();
        if (CompanionHandle != null) CompanionHandle.Activated += OnCompanionPress;
    }

    private void OnCompanionPress(P2CompanionController actor) => Press();
    protected override bool CanActivate(GameActor actor) => IsEnabled;
    protected override string GetPrompt(GameActor actor) => "[{KEY}]";
    protected override void PerformAction(GameActor actor)
    {
        _operator = actor;
        Press();
    }

    private void Press()
    {
        if (!IsEnabled) return;
        if (!WindowOpen) Cycle++;
        Remaining = Duration;
        WarningSound?.Stop();
    }

    public override void _Process(double delta)
    {
        base._Process(delta);
        if (!WindowOpen || WorldInteractionFocus.Suspended(this)) return;
        if (_operator != null && (!IsInteractionAvailable(_operator) || !Input.IsActionPressed(ActionName)))
            _operator = null;
        float previous = Remaining;
        Remaining = Held ? Duration : Mathf.Max(0, Remaining - (float)delta);
        if (previous > WarnAtSeconds && IsWarning && WarningSound != null
            && RoomScope2D.TryResolve(this, out var scope) && (scope == null
                || GetTree().GetFirstNodeInGroup("player") is Node2D hero && scope.Contains(hero.GlobalPosition)))
            WarningSound.Play();
    }

    public void Retire()
    {
        IsEnabled = false;
        WarningSound?.Stop();
        _operator = null;
        Remaining = 0;
        if (CompanionHandle == null) return;
        CompanionHandle.Enabled = false;
        CompanionHandle.Holder?.Tasks?.CompleteHold(CompanionHandle);
    }
}
