using Godot;
using Kuros.Actors.Enemies;

namespace Kuros.Actors.Enemies.States
{
	/// <summary>
	/// Geisha 系人 → 蜘蛛变形过渡状态（A/B 共用）：锁移动/出招、超甲，动画控制器按状态名播一次 trans；
	/// 到时先让本体切到蜘蛛形态，再回 NextStateName。
	/// 预留：变形期间累计受击达到阈值（TransformStunRequested）→ 立即切蜘蛛形态并进入 Frozen
	/// （蜘蛛形态的 Frozen 由动画控制器映射为 stun_trans）。
	/// 过渡期间只允许退出到 Dying/Dead（或阈值触发时的 Frozen）。
	/// </summary>
	public partial class EnemyE1GeishaTransformState : EnemyState
	{
		/// <summary>过渡时长（秒）：与骨架 trans 的时长对齐（约 1.333s）。</summary>
		[Export(PropertyHint.Range, "0.1,5,0.05")] public float DurationSeconds { get; set; } = 1.333f;
		/// <summary>过渡结束后回到的状态。</summary>
		[Export] public string NextStateName { get; set; } = "Idle";
		/// <summary>过渡期间忽略受击硬直。</summary>
		[Export] public bool EnableSuperArmor { get; set; } = true;

		private float _timer;
		private bool? _previousIgnoreHitStateOnDamage;

		private EnemyE1GeishaBase? Geisha => Enemy as EnemyE1GeishaBase;

		public override void Enter()
		{
			Enemy.Velocity = Vector2.Zero;
			_timer = Mathf.Max(DurationSeconds, 0.01f);
			if (EnableSuperArmor)
			{
				_previousIgnoreHitStateOnDamage = Enemy.IgnoreHitStateOnDamage;
				Enemy.IgnoreHitStateOnDamage = true;
			}
		}

		public override void Exit()
		{
			Enemy.Velocity = Vector2.Zero;
			if (_previousIgnoreHitStateOnDamage.HasValue)
			{
				Enemy.IgnoreHitStateOnDamage = _previousIgnoreHitStateOnDamage.Value;
				_previousIgnoreHitStateOnDamage = null;
			}
		}

		public override bool CanExitTo(string nextStateName)
		{
			if (nextStateName is "Dying" or "Dead") return true;
			if (nextStateName == "Frozen" && Geisha?.TransformStunRequested == true) return true;
			return _timer <= 0f;
		}

		public override void PhysicsUpdate(double delta)
		{
			Enemy.Velocity = Vector2.Zero;

			var geisha = Geisha;
			if (geisha == null) return;

			// 预留：变形期间累计受击达到阈值 → 切蜘蛛形态并转 stun_trans
			if (geisha.TransformStunRequested)
			{
				geisha.EnterSpiderForm();
				ChangeState(Enemy.StateMachine?.HasState("Frozen") == true ? "Frozen" : FallbackState());
				return;
			}

			_timer -= (float)delta;
			if (_timer > 0f) return;

			geisha.EnterSpiderForm();
			ChangeState(FallbackState());
		}

		private string FallbackState()
			=> !string.IsNullOrEmpty(NextStateName) && Enemy.StateMachine?.HasState(NextStateName) == true
				? NextStateName
				: "Idle";
	}
}
