using Godot;
using Kuros.Core;

namespace Kuros.Actors.Enemies.Attacks
{
    /// <summary>
    /// 基类按当前行动目标检查 TriggerArea，并在配置的出手时机生成轮盘。
    /// 伤害由各飞碟的实际接触结算。
    /// </summary>
    [GlobalClass]
    public partial class EnemyWheelAttack : EnemyAttackTemplate
    {
        /// <summary>部署时的起手距离。原版预警范围比飞碟射程大，先走近再选招。</summary>
        [Export(PropertyHint.Range, "0,4000,1,or_greater")]
        public float DeploymentStartRange { get; set; } = EnemyWaiterA02ProjectileInstance.DefaultDistance;

        private bool InDeploymentRange() => Enemy.CombatProfile == null
            || Enemy.CombatTarget is { } target && Enemy.GlobalPosition.DistanceSquaredTo(AttackContext.AimCenter(target))
                <= DeploymentStartRange * DeploymentStartRange;

        protected override bool IsPlayerInDetectionRangeCore() => InDeploymentRange();
        protected override bool CanStartCore() => base.CanStartCore() && InDeploymentRange();
    }
}
