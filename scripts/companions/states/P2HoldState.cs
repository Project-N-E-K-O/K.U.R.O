using Godot;

namespace Kuros.Companions.States;

public partial class P2HoldState : P2State
{
    [Export] public string HoldAnimation { get; set; } = "hold";
    public override bool CanEnterFrom(string? currentStateName) => P2.Tasks?.IsHoldingMechanism == true;
    public override void Enter() => PlayAnimation(HoldAnimation);
}
