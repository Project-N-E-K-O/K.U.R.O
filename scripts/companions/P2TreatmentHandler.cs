using Godot;
using Kuros.Actors.Heroes.States;
using Kuros.Core.Interactions;
using Kuros.Items;

namespace Kuros.Companions;

[GlobalClass]
public abstract partial class P2TreatmentHandler : P2SupportSkillHandler
{
    internal override void StartAutomatic(P2SupportExecutor executor, P2SupportSkillDefinition skill)
        => executor.ApproachForSupport(skill, this);

    internal virtual bool CanContinue(P2SupportExecutor executor) => true;

    [Export(PropertyHint.Range, "1,6000,10,or_greater")] public float ApproachSpeed { get; set; } = 2400;
    [Export(PropertyHint.Range, "1,500,1")] public float StandOff { get; set; } = 320;
    [Export(PropertyHint.Range, "0,1,0.01")] public float ActionImpact { get; set; } = .5f;
}

internal sealed class P2Treatment(SamplePlayer patient, P2TreatmentHandler settings, PlayerDownedState? downed = null)
{
    internal readonly SamplePlayer Patient = patient;
    internal readonly PlayerDownedState? Downed = downed;
    internal readonly P2TreatmentHandler Settings = settings;
    internal long? StandbyOrder;
    // 到达施放范围即可停下。动作一旦开始，目标在同房内移动不会再发起追赶。
    internal bool CanCastInPlace(Vector2 origin) => Settings is P2PlayerSupportHandler support &&
        (Acting || support.InReach(origin, Patient.GlobalPosition));

    internal bool AllowsAction(P2CompanionController actor) => Downed != null
        ? actor.Tasks is not { Active: true, IsRescuing: false }
        : actor.MatchesSupportOrder(StandbyOrder);
    internal Vector2 Offset;
    internal Vector2? FixedTarget;
    internal Vector2? Waypoint;
    internal System.Func<Vector2, Vector2, bool>? CanMove;
    internal System.Func<Vector2?>? FaceTarget;
    internal ItemDefinition? HeldItem;
    private Node2D? _heldVisual;
    internal bool Blocked;
    internal bool Acting;
    internal bool Impact;

    internal void ShowHeldVisual(P2WeaponCarrier? carrier)
    {
        if (HeldItem == null || !WorldInteractionFocus.Valid(carrier) || carrier!.IsCarrying) return;
        _heldVisual = carrier.CreateHeldVisual(HeldItem);
    }

    internal void ReleaseHeldVisual()
    {
        P2WeaponCarrier.ReleaseHeldVisual(_heldVisual);
        _heldVisual = null;
    }
}

public partial class P2SupportExecutor
{
    // 接近和前摇期间尚未施放。仅在动作生效帧提交 Cast，沿用统一的权限和冷却结算。
    internal void ApproachForSupport(P2SupportSkillDefinition skill, P2TreatmentHandler handler, Vector2? target = null,
        Vector2? waypoint = null, System.Func<Vector2, Vector2, bool>? canMove = null,
        System.Func<Vector2?>? faceTarget = null, ItemDefinition? heldItem = null, System.Action? onFinished = null)
    {
        var partner = Actor;
        var patient = Player;
        long? standby = partner.StandbyOrder;
        var treatment = new P2Treatment(patient, handler)
        {
            StandbyOrder = standby,
            FixedTarget = standby == null ? target : partner.GlobalPosition,
            Waypoint = standby == null ? waypoint : null, CanMove = canMove,
            FaceTarget = faceTarget, HeldItem = heldItem
        };
        partner.BeginTreatment(treatment);
        bool ready = false;
        bool Keep()
        {
            if (treatment.Blocked || Actor != partner || partner.Treatment != treatment || partner.Player != patient ||
                !treatment.AllowsAction(partner) || partner.Flight != null ||
                patient.CurrentHealth <= 0 || !handler.CanContinue(this)) return false;
            ready = treatment.Impact;
            return !ready;
        }
        Track(skill, float.PositiveInfinity, Keep, () =>
        {
            try
            {
                treatment.ReleaseHeldVisual();
                if (!IsInstanceValid(partner) || partner.Treatment != treatment) return;
                partner.EndTreatment();
                if (ready) CastAutomatic(skill);
            }
            finally { onFinished?.Invoke(); }
        });
    }
}
