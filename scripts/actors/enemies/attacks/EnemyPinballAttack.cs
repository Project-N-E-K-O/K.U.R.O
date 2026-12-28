using Godot;
using System.Collections.Generic;
using Kuros.Core;
using Kuros.Core.Events;

namespace Kuros.Actors.Enemies.Attacks
{
	/// <summary>
	/// 弹球攻击。施放者朝当前行动目标高速冲刺。
	/// 接触碰撞体后按入射角反射，每次命中造成伤害，持续时间结束后收尾。
	/// </summary>
	public partial class EnemyPinballAttack : EnemyAttackTemplate
	{
        protected override bool RequiresAttackArea => true;
		// 区域由基类统一提供：TriggerAreaPath（起手检测区，供选招钩子用；未配置 = 不限制）、
		// AttackAreaPath（弹球接触判定带）。旧的 DetectionAreaPath / PinballAreaPath 已并入基类。
		// 本招伤害按接触逐个结算（不按区域），所以不涉及 DamageArea。

		[ExportCategory("Pinball")]
		[Export(PropertyHint.Range, "0,3000,10")] public float PinballMaxSpeed = 800f;
		[Export(PropertyHint.Range, "0,3000,10")] public float PinballMinSpeed = 200f;
		[Export(PropertyHint.Range, "0,3000,10")] public float SpeedDecayPerSecond = 300f;
		[Export(PropertyHint.Range, "0.5,60,0.1")] public float PinballDuration = 3.0f;
		[Export(PropertyHint.Range, "0.05,0.5,0.01")] public float BounceCooldown = 0.1f;
		[Export(PropertyHint.Range, "0,5,0.01")] public float MinBounceTimeBeforeDamage = 0f;
		[Export] public bool AllowWallBounce = true;

		public bool IsStopping { get; private set; }

		private bool _isDashing;
		private Vector2 _dashDirection = Vector2.Right;
		protected override Vector2 ContactDirection => _dashDirection;
		private float _currentSpeed;
		// 衰减、反弹重置和速度上下限都使用动作时间。提交物理速度时才换算一次。
		private Vector2 DashVelocity => _dashDirection * (_currentSpeed * ActionRate);
		private int _bounceCount;
		private float _bounceCooldownRemaining;
		private bool _canDealDamage;
		private float _dashTimeElapsed;
		private AttackContext? _dashContext;
		private HashSet<ulong> _contacts = new();
		private HashSet<ulong> _currentContacts = new();

		protected override void OnInitialized()
		{
			base.OnInitialized();
			SetPhysicsProcess(true);
		}

		/// <summary>选招时检查当前目标是否处于已配置的触发区。</summary>
		protected override bool IsPlayerInDetectionRangeCore() => IsPlayerInTriggerArea();

		protected override void OnAttackStarted()
		{
			base.OnAttackStarted();
			IsStopping = false;
			_isDashing = false;
			_bounceCount = 0;
			_bounceCooldownRemaining = 0f;
			_canDealDamage = MinBounceTimeBeforeDamage <= 0f;
			_dashTimeElapsed = 0f;

			_contacts.Clear();
			GameActor.AnyDamageTaken += OnAnyDamageTaken;
		}

		// 预热阶段：停止敌人移动，准备弹射
		protected override void OnWarmupStarted()
		{
			base.OnWarmupStarted();
			if (Enemy != null)
				Enemy.Velocity = Vector2.Zero;
		}

		// 弹射启动时锁定方向，处理已在区域内的对象。
		protected override void OnActivePhase()
		{
			if (Enemy == null) return;

			_dashContext = Enemy.CombatProfile == null ? null : AttackContext.Capture(Enemy);
			if (Enemy.CombatProfile != null && _dashContext == null) return;
			Vector2 direction = Enemy.CombatTarget is { } target
				? (target.GlobalPosition - Enemy.GlobalPosition).Normalized()
				: (Enemy.FacingRight ? Vector2.Right : Vector2.Left);
			if (direction == Vector2.Zero)
				direction = Enemy.FacingRight ? Vector2.Right : Vector2.Left;

			_dashDirection = direction;
			_currentSpeed = PinballMaxSpeed;
			Enemy.Velocity = DashVelocity;
			_isDashing = true;

			CheckContacts();
		}

		// 启动帧和飞行帧使用同一批重叠数据。以接收者为单位记住接触，整帧离开后才可再次命中。
		private void CheckContacts()
		{
			if (!IsInstanceValid(AttackArea) || !AttackArea!.IsInsideTree()) return;
			_currentContacts.Clear();
			if (_dashContext is { } context)
			{
				foreach (var actor in context.TargetsInArea(AttackArea))
				{
					if (!_isDashing) break;
					if (!NewContact(actor)) continue;
					if (_bounceCooldownRemaining <= 0f)
						Reflect(ResolveBounceNormal(actor, actor.GlobalPosition));
					if (_canDealDamage)
						ResolveDeploymentContact(context, actor, GetDamage(), Enemy.GlobalPosition,
							(actor.GlobalPosition - Enemy.GlobalPosition).Normalized());
				}
			}
			else
			{
				foreach (var body in AttackArea.GetOverlappingBodies())
					CheckContact(body);
				foreach (var area in AttackArea.GetOverlappingAreas())
					CheckContact(area);
			}
			(_contacts, _currentContacts) = (_currentContacts, _contacts);
		}

		private bool NewContact(Node receiver)
		{
			ulong id = receiver.GetInstanceId();
			return _currentContacts.Add(id) && !_contacts.Contains(id);
		}

		private void CheckContact(Node2D collider)
		{
			if (!_isDashing || !IsInstanceValid(collider) || collider.IsQueuedForDeletion()
				|| !AllowSelfDamage && DamageDispatcher.BelongsToActor(collider, Enemy)) return;

			var receiver = DamageDispatcher.ResolveDamageReceiver(collider, TargetableFactions);
			// 保留无伤害接收器的实体墙反弹。警戒、攻击、抓取等附属 Area 不参与。
			if (receiver == null)
			{
				if (collider is Area2D or GameActor) return;
				receiver = collider;
			}
			if (!AttackContext.SameRoom(Enemy, receiver as Node2D ?? collider)) return;

			if (receiver is IPassThroughHitReceiver { FeedbackArea: { } hit })
			{
				if (hit == collider && NewContact(receiver) && _canDealDamage)
					DamageDispatcher.DealDamage(hit, GetDamage(), Enemy.GlobalPosition, Enemy,
						DamageSource.MeleeContact, TargetableFactions, AllowSelfDamage, AttackArea, _dashDirection,
						impact: ContactImpact(hit));
				return;
			}

			if (receiver is GameActor actor)
			{
				if (!AttackContext.Live(actor) || (collider is Area2D && collider != actor.CombatHitArea)
					|| !actor.IsHitByArea(AttackArea)) return;
			}
			if (!NewContact(receiver)) return;
			if (_bounceCooldownRemaining <= 0f)
				Reflect(ResolveBounceNormal(receiver, collider.GlobalPosition));
			if (_canDealDamage && DamageDispatcher.DealDamage(collider, GetDamage(), Enemy.GlobalPosition, Enemy,
				DamageSource.MeleeContact, TargetableFactions, AllowSelfDamage, AttackArea, _dashDirection,
				requireAcceptedDamage: true) && IsInstanceValid(receiver))
				TryApplyKnockback(receiver);
		}

		// 恢复阶段：停止弹射与移动
		protected override void OnRecoveryStarted()
		{
			base.OnRecoveryStarted();
			_isDashing = false;
			if (Enemy != null)
				Enemy.Velocity = Vector2.Zero;
		}

		// 攻击完全结束：清除接触记录、取消事件订阅
		protected override void OnAttackFinished()
		{
			base.OnAttackFinished();
			_dashContext = null;
			_contacts.Clear();
			// 清冲刺状态与残留速度：dash 中被打断（眩晕/冰冻）会跳过 Recovery，
			// _isDashing 残留 true 会让 _PhysicsProcess 在后续攻击期间持续运行
			_isDashing = false;
			if (Enemy != null)
				Enemy.Velocity = Vector2.Zero;
			GameActor.AnyDamageTaken -= OnAnyDamageTaken;
			_currentContacts.Clear();
		}

		// 每帧更新：速度衰减、墙壁反弹（GetLastSlideCollision）、超时结束、维护速度
		public override void _PhysicsProcess(double delta)
		{
			if (Enemy == null || Enemy.IsDead || Enemy.IsDeathSequenceActive) return;

			var stateName = Enemy.StateMachine?.CurrentState?.Name;
			if (stateName == "Frozen" || stateName == "CooldownFrozen"
				|| stateName == "Hit" || stateName == "Dying" || stateName == "Dead")
				return;

			if (!_isDashing) return;

			float dt = (float)delta * ActionRate;
			_bounceCooldownRemaining -= dt;
			_dashTimeElapsed += dt;

			if (!_canDealDamage && _dashTimeElapsed >= MinBounceTimeBeforeDamage)
				_canDealDamage = true;

			if (_dashTimeElapsed >= PinballDuration || _dashContext?.IsCancelled == true)
			{
				FinishDash();
				return;
			}

			// 速度衰减：每秒减少 SpeedDecayPerSecond，不低于 PinballMinSpeed
			_currentSpeed = Mathf.Max(PinballMinSpeed, _currentSpeed - SpeedDecayPerSecond * dt);
			CheckContacts();
			if (!_isDashing) return;

			// 墙壁反弹：利用 MoveAndSlide 物理引擎的实际碰撞法线（全向覆盖）
			if (AllowWallBounce && _bounceCooldownRemaining <= 0f)
			{
				var collision = Enemy.GetLastSlideCollision();
				if (collision != null)
				{
					var collider = collision.GetCollider();
					if (collider is not GameActor)
						Reflect(collision.GetNormal());
				}
			}

			Enemy.Velocity = DashVelocity;
		}

		// 弹射期间挂起 Active 阶段（由 _isDashing 控制退出时机）
		protected override bool ShouldHoldActivePhase() => _isDashing;

		// enemy 在弹射期间受到伤害时：弹射速度重置为满速
		private void OnAnyDamageTaken(GameActor victim, GameActor? attacker, int damage)
		{
			if (victim != Enemy || !_isDashing) return;
			_currentSpeed = PinballMaxSpeed;
		}

		// 反射方向计算：优先使用 MoveAndSlide 物理引擎的实际碰撞法线（方向与"谁撞谁"无关），
		// 回退到几何中心近似 (enemyPos - targetPos).Normalized()
		private Vector2 ResolveBounceNormal(Node target, Vector2 targetPos)
		{
			var collision = Enemy?.GetLastSlideCollision();
			if (collision != null)
			{
				var collider = collision.GetCollider();
				if (collider == target || (target is Area2D area && collider == (area.Owner ?? area)))
					return collision.GetNormal();
			}

			Vector2 normal = (Enemy!.GlobalPosition - targetPos).Normalized();
			return normal == Vector2.Zero ? -_dashDirection : normal;
		}

		// 执行一次弹射：计数+1 → 冷却重置 → 反射公式计算新方向 → 速度重置为满速
		private void Reflect(Vector2 normal)
		{
			_bounceCount++;
			_bounceCooldownRemaining = BounceCooldown;

			_dashDirection = _dashDirection - 2 * _dashDirection.Dot(normal) * normal;
			if (_dashDirection == Vector2.Zero)
				_dashDirection = -normal;

			_currentSpeed = PinballMaxSpeed;
			if (Enemy != null)
				Enemy.Velocity = DashVelocity;
		}

		// 对被命中目标施加位移驱动击退（duration 内滑完 distance，受击方 Hit 状态消费）
		private void TryApplyKnockback(Node? target)
		{
			if (Enemy == null || target is not GameActor actor) return;
			if (KnockbackDistance <= 0f) return;

			actor.ApplyKnockbackDisplacement(
				(actor.GlobalPosition - Enemy.GlobalPosition).Normalized(),
				KnockbackDistance,
				Mathf.Max(KnockbackDuration, 0.01f));
		}

		// 结束弹射：停止 dash、进入 Recovery
		private void FinishDash()
		{
			if (Enemy == null) return;
			IsStopping = true;
			_isDashing = false;
			Enemy.Velocity = Vector2.Zero;
			ForceEnterRecoveryPhase();
		}

		public override void _ExitTree()
		{
			GameActor.AnyDamageTaken -= OnAnyDamageTaken;
			_currentContacts.Clear();
			base._ExitTree();
		}
	}
}
