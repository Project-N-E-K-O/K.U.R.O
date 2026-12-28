using Godot;

namespace Kuros.Builds.Replica;

[GlobalClass]
public partial class ReplicaSwapEffect : ReplicaCardEffect
{
    protected override void OnApply()
    {
        base.OnApply();
        Actor.BeforeDamageAccepted += TrySwap;
    }

    private bool TrySwap() => Controller.GetEffect<BuildCore.ReplicaCoreEffect>()?.TrySwap(Mathf.Max(0, Value)) == true;

    public override void OnRemoved()
    {
        if (IsInstanceValid(Actor)) Actor.BeforeDamageAccepted -= TrySwap;
        base.OnRemoved();
    }
}
