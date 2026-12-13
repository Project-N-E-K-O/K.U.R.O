using System;
using Godot;
using Kuros.Core;
using Kuros.Systems.Rewards;

public partial class ChallengeProbeChoiceReward : RewardDefinition, IInteractiveReward
{
    [Export] public int Mode { get; set; }
    private Action<RewardChoiceResult>? _callback;
    public bool RequiresChoice => Mode != 3;
    public override bool IsValid => true;
    protected override string GetDefaultDescription() => "Probe reward";
    public override bool TryGrant(GameActor receiver, out string reason) { reason="Expected failure"; return false; }
    public bool BeginChoice(GameActor receiver, Action<RewardChoiceResult> completed, out string reason)
    { reason=""; if (Mode==1) return false; _callback=completed; return true; }
    public void Complete(RewardChoiceOutcome outcome)
    {
        var callback=_callback; _callback=null;
        callback?.Invoke(new(outcome, new RewardChoice(() => new(true), () => new(true))));
    }
    public void CancelChoice(GameActor receiver) => Complete(RewardChoiceOutcome.Cancelled);
}
