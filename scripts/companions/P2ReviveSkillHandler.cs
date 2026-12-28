using Godot;
using Kuros.Core.Interactions;
using Kuros.Core.Effects;

using Kuros.Scenes;

namespace Kuros.Companions;

[GlobalClass]
public partial class P2ReviveSkillHandler : P2TreatmentHandler
{
    [Export] public PackedScene? RevivalScene { get; set; }
    [Export] public PackedScene? RevivalEffect { get; set; }
    public override string GetHandlerTypeNormalized() => "heal";
    internal override bool AutomaticOnly => true;
    internal override bool Apply(P2SupportExecutor executor, P2SkillChoice choice, out string detail)
    {
        detail = "仅致命伤触发";
        return false;
    }
}

public partial class P2SupportExecutor
{
    private int Revive()
    {
        if (!WorldInteractionFocus.Valid(this) || !WorldInteractionFocus.Valid(_companionController)
            || Actor.Tasks?.Skills != this || Actor.Player != _player || !Actor.IsVisibleInTree()
            || !Actor.StationAllowsSkills || !Actor.CanProcess() || !InRoom(Player) || Player.IsDeadOrDying || Player.CurrentHealth != 0) return 0;
        foreach (var skill in _slots)
        {
            if (skill?.Handler is not P2ReviveSkillHandler handler || handler.RevivalScene?.CanInstantiate() != true) continue;
            var node = handler.RevivalScene.Instantiate();
            if (node is not RevivalEffect revival)
            {
                node?.Free();
                continue;
            }
            var healEffect = revival.HealEffect;
            int amount = revival.TryRevive(Player);
            revival.Free();
            if (amount == 0) continue;
            var patient = Player;
            var partner = Actor;
            partner.CancelDecoy();
            var downed = patient.BeginRevival(amount, healEffect);
            if (downed == null)
            {
                // 未配置倒地状态的旧场景仍可立即复活。
                P2HealSkillHandler.Feedback(this, amount, true, healEffect);
                return amount;
            }
            var treatment = new P2Treatment(patient, handler, downed);
            RoomScope2D.TryResolve(patient, out var room);
            partner.BeginTreatment(treatment);
            bool Keep()
            {
                if (Actor != partner || partner.Treatment != treatment || partner.Player != patient ||
                    !patient.IsDowned || !partner.IsCompanionAvailable || !InRoom(patient)
                    || !RoomScope2D.TryResolve(patient, out var current) || current != room) return false;
                return !treatment.Impact;
            }
            // 先从生命周期列表移除，再发回血通知，避免信号重入时二次结算。
            Track(skill, float.PositiveInfinity, Keep, () =>
            {
                if (IsInstanceValid(partner) && partner.Treatment == treatment) partner.EndTreatment();
                if (!WorldInteractionFocus.Valid(patient) || !patient.IsDowned || !IsInstanceValid(downed)) return;
                if (!treatment.Impact)
                {
                    downed.Interrupted = true;
                    return;
                }
                int restored = patient.FinishRevival(downed);
                if (restored <= 0) return;
                TotalHealFromSkills += restored;
                if (WorldInteractionFocus.Valid(partner)) partner.Dialogue?.Speak(P2DialogueEvent.Healed, restored);
                if (Player == patient && SpawnVisual(handler.RevivalEffect, patient) is { } fx)
                    Track(skill, skill.EffectSeconds, () => WorldInteractionFocus.Valid(fx), () => FreeVisual(fx), false);
            }, false);
            return 0;
        }
        return 0;
    }
}
