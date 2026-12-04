using Godot;
using Kuros.Environments;

namespace Kuros.Core;

public partial class GameActor
{
    /// <summary>引力牵引独立于命中击退；统一保留强制位移免疫和生死门。</summary>
    protected bool CanReceiveGravityPull => IsInsideTree() && !IsQueuedForDeletion()
        && IsVisibleInTree() && CanProcess() && !IsDeadOrDying
        && !ActiveImmunities.HasFlag(ImmunityFlags.ForcedMovement);

    public virtual void ApplyGravityPull(Vector2 displacement, Vector2 velocityChange, float velocityDamping, uint obstacleMask)
    {
        if (!CanReceiveGravityPull) return;
        if (!displacement.IsZeroApprox())
        {
            var exclude = new Godot.Collections.Array<Rid>();
            PlatformCarryPhysics.CollectBodyRids(this, exclude);
            GlobalPosition += PlatformCarryPhysics.ClipMotion(this, displacement, obstacleMask, exclude);
        }
        Velocity = (Velocity + velocityChange) * Mathf.Clamp(velocityDamping, 0f, 1f);
    }
}
