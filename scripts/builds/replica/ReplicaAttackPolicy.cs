using Kuros.Actors.Enemies.Attacks;

namespace Kuros.Builds.Replica;

/// <summary>部署时将本型号的首招和本次冷却倍率交给实际控制器。后续由原状态机执行。</summary>
internal static class ReplicaAttackPolicy
{
    internal static void Install(SampleEnemy projection, ReplicaModel model, bool signature, float cooldownRate)
    {
        if (!model.Scannable || projection.CombatProfile == null || (!signature && cooldownRate == 1f)) return;
        var opening = signature && !model.SignatureAttackPath.IsEmpty
            ? projection.GetNodeOrNull<EnemyAttackTemplate>(model.SignatureAttackPath) : null;
        foreach (var node in projection.FindChildren("*", "", true, false))
            if (node is EnemyAttackController controller)
                controller.ConfigureDeployment(projection, opening, cooldownRate);
    }
}
