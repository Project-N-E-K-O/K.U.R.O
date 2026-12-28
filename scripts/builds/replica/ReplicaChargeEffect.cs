using Godot;
using Kuros.Builds.BuildCore;
using Kuros.Core;
using Kuros.Core.Events;

namespace Kuros.Builds.Replica;

[GlobalClass]
public partial class ReplicaChargeEffect : ReplicaCardEffect
{
    [Export(PropertyHint.Range, "0,10,0.05")] public float Interval { get; set; } = 1;
    private float _cooldown;

    protected override void OnApply()
    {
        base.OnApply();
        Actor.AttackAccepted += OnHit;
    }

    protected override void OnTick(double delta) => _cooldown = Mathf.Max(0, _cooldown - (float)delta);

    private void OnHit(GameActor target, DamageSource source)
    {
        if (_cooldown > 0 || source is not (DamageSource.DirectAttack or DamageSource.ThrowableDirectAttack or DamageSource.ThrowImpact)
            || !AttackContext.Live(Actor) || DamageDispatcher.GetFaction(target) != TargetableFactions.Enemy
            || !AttackContext.SameRoom(Actor, target)) return;
        if (Controller.GetEffect<ReplicaCoreEffect>()?.TryChargeFromHit(Value / 100f) == true)
            _cooldown = Interval;
    }

    public override void OnRemoved()
    {
        Actor.AttackAccepted -= OnHit;
        base.OnRemoved();
    }
}
