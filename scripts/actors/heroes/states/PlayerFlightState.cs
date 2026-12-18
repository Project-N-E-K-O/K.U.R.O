using Godot;
using Kuros.Systems.FSM;

namespace Kuros.Actors.Heroes.States;

/// <summary>由同伴接住后进入。只借用持物姿势，空手也能维持飞行。</summary>
public partial class PlayerFlightState : PlayerState, IPriorityInterruptState
{
    [Export] public float AnimationSpeed { get; set; } = 1;

    public override bool CanEnterFrom(string? previous) =>
        Player.InCompanionFlight && !Player.IsFalling && !Player.IsDeadOrDying;
    public bool CanInterrupt(string? previous) => CanEnterFrom(previous);
    public override bool CanExitTo(string next) =>
        next is "Dying" or "Dead" || (next == "Hit" && Player.DroppingFromFlight)
        || (!Player.InCompanionFlight && next == "Idle");

    public override void Enter()
    {
        StopMotion();
        if (Player is MainCharacter hero)
            PlayAnimation(hero.IdleHoldingAnimationName, true, AnimationSpeed);
    }

    public override void PhysicsUpdate(double delta)
    {
        var direction = ShouldProcessPlayerInput() ? GetMovementInput() : Vector2.Zero;
        Actor.Velocity = direction * Actor.MovementBaseSpeed * (1f + Actor.SpeedBonusPercent / 100f);
        Actor.CurrentMoveSpeed = Actor.Velocity.Length();
        Actor.CurrentMoveDirection = direction.Normalized();
        if (direction.X != 0) Actor.FlipFacing(direction.X > 0);
        Actor.MoveAndSlide();
        Actor.ClampPositionToScreen();
        Player.NotifyFlightMotionApplied();
    }

    public override void Exit() => StopMotion();

    private void StopMotion()
    {
        Actor.Velocity = Actor.CurrentMoveDirection = Vector2.Zero;
        Actor.CurrentMoveSpeed = 0;
    }
}
