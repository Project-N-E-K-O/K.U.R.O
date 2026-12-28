using Godot;

namespace Kuros.Actors.Enemies.Attacks
{
	/// <summary>
	/// rogueAI 近身下砸攻击（普通/Pro 共用）：给动画控制器暴露 Warmup/Active 相位与循环圈数，
	/// 并按 part2 控制器的**通用血量阈值**做普通/Pro 二选一（同一时刻只有一个能进选招池/起手）。
	/// 范围检测、伤害、击退全部继承 <see cref="EnemyF1RogueAITurretMeleeAttack"/>（机枪台/炮台同款）。
	/// </summary>
	public partial class EnemyF1RogueAIDownSlamAttack : EnemyF1RogueAITurretMeleeAttack
	{
		/// <summary>Active 段 up_to_down 的循环圈数（1 = 原版；Pro 配 3）。</summary>
		[Export(PropertyHint.Range, "1,10,1")] public int StrikeLoopCount { get; set; } = 1;
		/// <summary>true = 仅 Pro 解锁后可用；false = 仅 Pro 解锁前可用。</summary>
		[Export] public bool RequiresProUpgrade { get; set; }
		[Export(PropertyHint.Range, "1,2000,10")] public float ProximityRadius { get; set; } = 580f;
		[Export(PropertyHint.Range, "0.2,3,0.05")] public float StrikePeriod { get; set; } = .8f;

		private const float StrikeAnimationSeconds = .8f;
		private int _strikes;
		public float StrikePlaybackSpeed => StrikeAnimationSeconds * StrikeLoopCount / Mathf.Max(ActiveDuration, .01f);

		protected override void OnInitialized()
		{
			base.OnInitialized();
			if (Enemy.CombatProfile != null) return;
			ActiveDuration = StrikePeriod * StrikeLoopCount;
			MaxAllowedAngleToPlayer = 180f;
		}

		protected override void OnActivePhase()
		{
			_strikes = 0;
			base.OnActivePhase();
		}

		protected override void OnAnimationHit()
		{
			// 动画帧与物理帧可错开，收尾时不接受下一圈迟到的 hit。
			if (_strikes >= StrikeLoopCount) return;
			_strikes++;
			base.OnAnimationHit();
		}

		public bool IsWarmup => CurrentPhase == EnemyAttackTemplate.AttackPhase.Warmup;
		public bool IsActive => CurrentPhase == EnemyAttackTemplate.AttackPhase.Active;

		/// <summary>选招资格同样受血量门限制，避免另一个变体被随机选中后起不了手。</summary>
		protected override bool IsPlayerInDetectionRangeCore()
			=> InReach() && IsUpgradeStateAllowed() && base.IsPlayerInDetectionRangeCore();

		/// <summary>起手门：普通/Pro 变体按通用血量阈值二选一。</summary>
		protected override bool CanStartCore()
			=> InReach() && IsUpgradeStateAllowed() && base.CanStartCore();

		private bool InReach() => Enemy.CombatProfile != null || Enemy.CombatTarget is { } target
			&& Enemy.GlobalPosition.DistanceSquaredTo(target.GlobalPosition) <= ProximityRadius * ProximityRadius;

		protected override bool TryResolveEffectSpawnPosition(Node2D effect, AttackEffectEntry? entry,
			ref Vector2 position, ref Node2D? marker)
			=> Enemy.CombatProfile == null || effect is not Kuros.Effects.CameraShakeEffect;

		private bool IsUpgradeStateAllowed()
		{
			var controller = Enemy?.StateMachine?
				.GetNodeOrNull<EnemyF1RogueAIPart2AttackController>("Attack/AttackController");
			bool upgraded = controller != null && controller.IsProUnlocked;
			return RequiresProUpgrade == upgraded;
		}
	}
}
