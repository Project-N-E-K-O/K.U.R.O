using Godot;
using Kuros.Systems.FSM;

namespace Kuros.Actors.Heroes.States;

/// <summary>复用倒地动画，等待已确认的救援。不会进入死亡倒计时。</summary>
public partial class PlayerDownedState : PlayerDyingState, IPriorityInterruptState
{
    [Export(PropertyHint.Range, "0,3,0.01")] public float MinimumSeconds { get; set; } = 1;
    [Export(PropertyHint.Range, "0.1,10,0.1")] public float RescueTimeout { get; set; } = 3;
    [Export(PropertyHint.Range, "0,5,0.1")] public float RecoveryProtection { get; set; } = 1;
    internal float Elapsed { get; private set; }
    internal bool Interrupted { get; set; }

    public override bool CanEnterFrom(string? previous) => Player.IsDowned && !Player.IsDeadOrDying;
    public bool CanInterrupt(string? previous) => CanEnterFrom(previous);
    public override bool CanExitTo(string next) => !Player.IsDowned || Player.IsDeadOrDying;
    public override void Enter()
    {
        Elapsed = 0;
        Interrupted = false;
        Player.ClearFallInputBuffers();
        Player.CurrentMoveSpeed = 0;
        Player.CurrentMoveDirection = Vector2.Zero;
        base.Enter();
    }

    public override void PhysicsUpdate(double delta)
    {
        Player.Velocity = Vector2.Zero;
        Elapsed += (float)delta;
        if (Elapsed >= MinimumSeconds && (Interrupted || Elapsed >= RescueTimeout))
            Player.FinishRevival(this);
    }
}
