using Godot;
using Kuros.Core;

namespace Kuros.Actors.Enemies.Attacks
{
	/// <summary>
	/// 轨道类炮台（Cannon / MachineGun）的 SimpleMeleeAttack：射出的弹体（<see cref="EnergyBullet"/> /
	/// <see cref="EnergyOrbShot"/>）挂到**玩家父级（World）**，与玩家同属一个 y-sorted 父节点，按 Y 排序
	/// （与罐子 <see cref="JarAssistAttack"/> 的父级处理同一套）。
	/// 其他特效（蓄力/枪口闪光等）仍走基类——挂在敌人父级、保留原行为。
	/// </summary>
	public partial class EnemyF1RogueAITurretSimpleMeleeAttack : EnemySimpleMeleeAttack
	{
		/// <summary>两台守卫同时进入核心时，重炮与长扫从预热到收招互斥。</summary>
		[Export] public bool HeavyFire { get; set; }
		internal virtual bool UsesHeavyFireSlot => HeavyFire;

		// 离房与命中可能和动画事件同帧。检查正在出手的这一台及其目标，已离膛弹体自行结算。
		protected bool CanFire => Enemy is EnemyF1RogueAITurret { IsAIShutdown: false } turret
			&& !turret.IsDeadOrDying && turret.CombatTarget is { } target
			&& AttackContext.SameRoom(turret, target) && turret.IsPlayerWithinDetectionRange();

		protected override Node? ResolveEffectParent(AttackEffectEntry? entry, Node2D effect)
		{
			if (Enemy?.CombatProfile == null && effect is (EnergyBullet or EnergyOrbShot))
			{
				var player = Enemy?.PlayerTarget;
				if (player != null && GodotObject.IsInstanceValid(player) && player.GetParent() is Node world)
					return world;
			}

			return base.ResolveEffectParent(entry, effect);
		}
	}
}
