using Godot;
using Kuros.Core;
using Kuros.Core.Interactions;

namespace Kuros.Companions;

internal partial class P2GuardArea : Area2D, IAttackInterceptor
{
    internal P2CompanionController Actor = null!;
    internal float MinDot;
    internal long? Task;
    internal bool Active => WorldInteractionFocus.Valid(this) && Actor.IsCompanionAvailable
        && Actor.Guard == this && Actor.Tasks?.TaskId == Task && Actor.Tasks is not { BlocksSupport: true };

    public bool Intercept(GameActor? attacker, Vector2? direction, Vector2? origin)
    {
        if (!Active || !WorldInteractionFocus.Valid(attacker) || !attacker!.IsInGroup("enemies")) return false;
        var incoming = direction.GetValueOrDefault();
        if (incoming.IsZeroApprox()) incoming = GlobalPosition - (origin ?? attacker.GlobalPosition);
        return !incoming.IsZeroApprox() && incoming.Normalized().Dot(-GlobalTransform.X.Normalized()) >= MinDot;
    }
}
