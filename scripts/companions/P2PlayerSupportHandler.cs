using Godot;

namespace Kuros.Companions;

[GlobalClass]
public abstract partial class P2PlayerSupportHandler : P2TreatmentHandler
{
    /// <summary>Yui 与玩家之间能原地施放的世界距离。技能的 CastRange 另行限制响应距离。</summary>
    [Export(PropertyHint.Range, "1,5000,1,or_greater")] public float SupportRadius { get; set; } = 320;

    internal sealed override bool AutomaticOnly => true;
    internal sealed override bool Automatic(P2SupportExecutor executor)
    {
        var actor = executor.Actor;
        if (!float.IsFinite(SupportRadius) || SupportRadius <= 0) return false;
        if (!actor.CanApproachForSupport &&
            !(actor.CanSupportAtStandby && InReach(actor.GlobalPosition, executor.Player.GlobalPosition))) return false;
        return NeedsSupport(executor);
    }

    internal abstract bool NeedsSupport(P2SupportExecutor executor);
    internal bool InReach(Vector2 origin, Vector2 player) =>
        origin.DistanceSquaredTo(player) <= SupportRadius * SupportRadius;
}
