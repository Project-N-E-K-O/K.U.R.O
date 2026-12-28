using Godot;
using System;
using System.Collections.Generic;
using Kuros.Core.Interactions;

namespace Kuros.Companions;

internal readonly record struct IntrusionOffer(string Name, string Preview, Func<bool> Confirm);

internal interface IHotelTerminal
{
    const string Group = "hotel_intrusion_terminals";
    Node2D? Anchor { get; }
    IEnumerable<IntrusionOffer> Offers(SamplePlayer player, Node2D operatorNode);
}

[GlobalClass]
public partial class P2IntrusionSkillHandler : P2SupportSkillHandler
{
    [Export(PropertyHint.Range, "0,5000,10,or_greater")] public float TerminalRange { get; set; } = 700;
    [Export] public bool AllowChallengeRefresh { get; set; }
    [Export] public bool AllowMapReveal { get; set; }
    public override string GetHandlerTypeNormalized() => "intrusion";
    internal override void ScalePower(float scale) => TerminalRange *= scale;
    internal override bool ManualOnly => true;

    private bool Accessible(P2SupportExecutor executor, Node2D anchor) =>
        WorldInteractionFocus.Valid(anchor) && anchor.IsVisibleInTree() && executor.InRoom(anchor) &&
        (TerminalRange == 0 || anchor.GlobalPosition.DistanceTo(executor.Actor.GlobalPosition) <= TerminalRange);

    internal override IEnumerable<P2SkillChoice> Choices(P2SupportExecutor executor, P2SupportSkillDefinition skill, Vector2 aim)
    {
        IHotelTerminal? chosen = null;
        float best = float.PositiveInfinity;
        foreach (var node in executor.GetTree().GetNodesInGroup(IHotelTerminal.Group))
        {
            if (node is not IHotelTerminal { Anchor: { } anchor } terminal || !Accessible(executor, anchor)) continue;
            float d = aim.DistanceSquaredTo(anchor.GlobalPosition);
            if (d >= best) continue;
            best = d;
            chosen = terminal;
        }
        if (chosen?.Anchor is not { } target) yield break;
        var player = executor.Player;
        foreach (var option in chosen.Offers(player, executor.Actor))
        {
            bool CanConfirm() => WorldInteractionFocus.Valid(chosen as Node) && chosen.Anchor == target
                && executor.Player == player && Accessible(executor, target);
            yield return new(skill, option.Name, aim, option.Preview, () => CanConfirm() && option.Confirm(), CanConfirm);
        }
    }

    internal override bool CanQueueManual(P2SupportExecutor executor, P2SkillChoice choice) =>
        choice.Confirm != null && choice.CanConfirm?.Invoke() == true;

    internal override bool Apply(P2SupportExecutor executor, P2SkillChoice choice, out string detail)
    {
        bool ok = choice.Confirm?.Invoke() == true;
        detail = ok ? choice.Preview : "酒店终端授权已失效";
        return ok;
    }
}
