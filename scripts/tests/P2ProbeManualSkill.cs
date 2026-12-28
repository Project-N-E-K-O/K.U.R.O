using Godot;
using Kuros.Companions;

// 只记录实际施放的瞄准点，便于区分指令入队、被替换和最终执行。
public partial class P2ProbeManualSkill : P2SupportSkillHandler
{
    internal override bool ManualOnly => true;
    internal int Casts { get; private set; }
    internal Vector2 LastAim { get; private set; }

    internal override bool CanQueueManual(P2SupportExecutor executor, P2SkillChoice choice) =>
        choice.Aim.IsFinite() && !choice.Aim.IsEqualApprox(executor.Actor.GlobalPosition);

    internal override bool Apply(P2SupportExecutor executor, P2SkillChoice choice, out string detail)
    {
        detail = choice.Text;
        if (!CanQueueManual(executor, choice)) return false;
        LastAim = choice.Aim;
        Casts++;
        return true;
    }
}
