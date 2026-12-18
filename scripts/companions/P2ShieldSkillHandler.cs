using Godot;
using Kuros.Core;
using Kuros.Core.Events;
using Kuros.Effects;
using Kuros.Fx;
using Kuros.Scenes;
using Kuros.Core.Effects;
using Kuros.Core.Interactions;

namespace Kuros.Companions;

[GlobalClass]
public partial class P2ShieldSkillHandler : P2TreatmentHandler
{
    [Export(PropertyHint.Range, "1,10,1")] public int Charges { get; set; } = 1;
    [Export(PropertyHint.Range, "0.1,5,0.05")] public float ImmunitySeconds { get; set; } = 1;
    [Export(PropertyHint.Range, "0,3000,10")] public float AutoDangerRadius { get; set; } = 320;
    [Export] public PackedScene? ActiveEffect { get; set; }
    [Export] public float IdleSeconds { get; set; } = 10;
    [Export] public int ShockDamage { get; set; }
    [Export] public float ShockRadius { get; set; } = 320;
    [Export(PropertyHint.Range, "0.1,1,0.01")] public float ShockDepthRatio { get; set; } = 1;
    private float Depth => ShockDamage > 0 ? Mathf.Clamp(ShockDepthRatio, .1f, 1) : 1;
    [Export] public float PulseSeconds { get; set; } = 1;
    [Export] public float SlowPercent { get; set; } = 30;
    [Export] public PackedScene? ShockEffect { get; set; }
    [Export] public float StunSeconds { get; set; }
    internal override bool AutomaticOnly => true;
    public override string GetHandlerTypeNormalized() => "shield";
    internal override void ScalePower(float scale) => Charges = Mathf.Max(1, Mathf.RoundToInt(Charges * scale));

    internal override bool Automatic(P2SupportExecutor executor)
    {
        if (!executor.Actor.CanApproachForSupport || AutoDangerRadius <= 0 || !CanContinue(executor)) return false;
        foreach (var node in executor.GetTree().GetNodesInGroup("enemies"))
            if (node is SampleEnemy { IsDeadOrDying: false } enemy && enemy.IsVisibleInTree() &&
                ShieldEllipse.Contains(enemy.GlobalPosition - executor.Player.GlobalPosition, AutoDangerRadius, Depth) && executor.InRoom(enemy))
                return true;
        return false;
    }

    internal override bool CanContinue(P2SupportExecutor executor) =>
        executor.GetActiveShieldPoints() == 0 && ChargeShieldController.Find(executor.Player) is not { WindowRemaining: > 0 };

    internal override bool Apply(P2SupportExecutor executor, P2SkillChoice choice, out string detail)
    {
        detail = "已有同等或更强护盾，或处于免疫时间";
        var shield = ChargeShieldController.GetOrCreate(executor.Player);
        if (Charges <= shield.Charges || shield.WindowRemaining > 0 || !(ImmunitySeconds > 0)) return false;
        if (IdleSeconds <= 0 || !RoomScope2D.TryResolve(executor.Player, out var room)) return false;
        var owner = new object();
        shield.Apply(owner, Charges, ActiveEffect, null, ImmunitySeconds, new Color(1,.42f,.42f), .14f, 1.12f);
        shield.IdleRemaining = IdleSeconds;
        var expires = executor.SkillTime + IdleSeconds;
        var nextPulse = executor.SkillTime + PulseSeconds;
        ShieldDischarge? arcs = null;
        void Discharge(SampleEnemy enemy)
        {
            if (ShockEffect == null) return;
            if (!WorldInteractionFocus.Valid(arcs))
            {
                var visual = P2SupportExecutor.SpawnVisual(ShockEffect, executor.Player);
                arcs = visual as ShieldDischarge;
                if (arcs == null) P2SupportExecutor.FreeVisual(visual);
            }
            arcs?.Strike(enemy, ShockRadius, Depth, shield.RingRadius);
        }

        bool SameRoom(Node2D node) => WorldInteractionFocus.Valid(node) &&
            RoomScope2D.TryResolve(node, out var current) && current == room;

        bool expired = false;
        bool Keep()
        {
            if (!WorldInteractionFocus.Valid(shield) || !shield.IsOwnedBy(owner) || !SameRoom(executor.Player))
                return false;
            // 即使最后一刻才受击，也保留完整的免疫窗口。
            shield.IdleRemaining = Mathf.Max(0, (float)(expires - executor.SkillTime));
            expired = executor.SkillTime + 1e-6 >= expires && shield.WindowRemaining <= 0;
            if (ShockDamage > 0 && PulseSeconds > 0 && executor.SkillTime + 1e-6 >= nextPulse && (!expired || nextPulse <= expires + 1e-6))
            {
                nextPulse += PulseSeconds;
                foreach (var node in executor.GetTree().GetNodesInGroup("enemies"))
                {
                    if (node is not SampleEnemy { IsDeadOrDying: false } enemy || !enemy.IsVisibleInTree()
                        || !ShieldEllipse.Contains(enemy.GlobalPosition - executor.Player.GlobalPosition, ShockRadius, Depth)
                        || !SameRoom(enemy) || enemy.GetWorld2D() != executor.Player.GetWorld2D()) continue;
                    Discharge(enemy);
                    if (!enemy.TakeDamage(ShockDamage, executor.Player.GlobalPosition, executor.Player, DamageSource.AreaEffect)) continue;
                    if (SlowPercent <= 0 || enemy.IsDeadOrDying || enemy.EffectController == null) continue;
                    if (enemy.EffectController.GetEffect("yui_shield_slow") is { } slow) slow.Refresh();
                    else enemy.ApplyEffect(new SlowOnHitEffect.SpeedSlowDebuff {
                        EffectId = "yui_shield_slow", SlowPercent = SlowPercent, Duration = PulseSeconds
                    });
                }
            }
            return !expired;
        }
        void Counter(GameActor attacker)
        {
            if (!shield.IsOwnedBy(owner) || attacker is not SampleEnemy enemy || !SameRoom(enemy)
                || !SameRoom(executor.Player) || enemy.IsDeadOrDying || enemy.ActiveImmunities.HasFlag(ImmunityFlags.Stun)) return;
            if (enemy.EffectController == null) return;
            if (enemy.EffectController.GetEffect("yui_shield_stun") is { } stun) stun.Refresh();
            else enemy.ApplyEffect(new FreezeEffect { EffectId = "yui_shield_stun", Duration = StunSeconds });
        }
        void Blocked(int amount)
        {
            if (shield.IsOwnedBy(owner)) executor.TotalShieldAbsorbedDamage += amount;
        }
        shield.Blocked += Blocked;
        if (StunSeconds > 0) shield.MeleeBlocked += Counter;
        executor.Track(choice.Skill, float.PositiveInfinity, Keep, () => {
            if (GodotObject.IsInstanceValid(shield))
            {
                shield.Blocked -= Blocked;
                shield.MeleeBlocked -= Counter;
                shield.ClearIfOwned(owner);
            }
            if (expired && WorldInteractionFocus.Valid(arcs)) arcs!.Finish();
            else P2SupportExecutor.FreeVisual(arcs);
        }, false);
        executor.Actor.Dialogue?.Speak(P2DialogueEvent.ShieldApplied, Charges);
        detail = $"护盾 {Charges} 次";
        return true;
    }
}
