using Godot;

namespace Kuros.Companions.States;

/// <summary>由飞行会话管理持续时间，眩晕等中断可以随时接管。</summary>
public partial class P2FlightCarryState : P2State
{
    [Export] public string CarryAnimation { get; set; } = "flight_carry";

    public override bool CanEnterFrom(string? currentStateName) => P2.Flight is { Airborne: true };

    public override void Enter() => PlayAnimation(CarryAnimation);
}
