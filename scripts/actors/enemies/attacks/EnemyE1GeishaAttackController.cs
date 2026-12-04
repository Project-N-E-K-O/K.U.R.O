using Godot;
using Kuros.Actors.Enemies;

namespace Kuros.Actors.Enemies.Attacks
{
	/// <summary>
	/// Geisha 系蜘蛛形态攻击控制器（A/B 共用）：疲劳权重基类（连续同招降权 / 超时降权 / 打断还原）。
	/// 普攻为 "Attack"；技能节点按名字登记（Attack / Skill2 / Skill3）。
	/// 人形态无法进入 Attack（根脚本 CanStartAttack 门控）+ 控制器 CanStartCore 形态门控
	/// （控制器的强制进入 Attack 路径不经过根脚本 CanStartAttack）；技能权重与冷却沿用各节点的节点配置。
	/// </summary>
	public partial class EnemyE1GeishaAttackController : EnemyFatigueAttackControllerBase
	{
		public EnemyE1GeishaAttackController()
		{
			MeleeAttackName = "Attack";
		}

		/// <summary>人形 / 变形中禁止一切攻击。控制器的空闲循环与检测区进入会直接
		/// ChangeState("Attack")（ShouldForceAttackState），不经过 Enemy.CanStartAttack()，
		/// 必须在源头补门控；注意不能调用 Enemy.CanStartAttack()（它会回调本控制器造成递归）。</summary>
		protected override bool CanStartCore()
		{
			if (Enemy is not EnemyE1GeishaBase geisha
				|| geisha.CurrentForm != GeishaForm.Spider
				|| geisha.IsTransforming)
			{
				return false;
			}
			return base.CanStartCore();
		}
	}
}
