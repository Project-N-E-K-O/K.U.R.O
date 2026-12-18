using Godot;

namespace Kuros.Companions.States;

public partial class P2CarryState : P2State
{
    [Export] public string CarryAnimation { get; set; } = "carry";
    public override bool CanEnterFrom(string? currentStateName) => P2.Tasks?.IsReturningCargo == true;
    public override void Enter() => PlayAnimation(CarryAnimation);
}
