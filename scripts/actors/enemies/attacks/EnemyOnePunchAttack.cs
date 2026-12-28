using Godot;
using Kuros.Core;
using Kuros.Actors.Heroes.States;

namespace Kuros.Actors.Enemies.Attacks
{
    /// <summary>
    /// 一拳冲刺攻击（极简版）：
    /// 1. 开始攻击时快照一次玩家方向；
    /// 2. 在 Active 阶段按该方向持续冲刺；
    /// 3. Active 结束即停止冲刺，其余逻辑交给基础攻击模板。
    /// </summary>
    public partial class EnemyOnePunchAttack : EnemyAttackTemplate
    {
        protected override bool RequiresAttackArea => true;
        protected override Vector2 ContactDirection => _dashDirection;
        // 区域由基类统一提供：TriggerAreaPath（起手检测区；未配置 = 不做额外限制）、
        // AttackAreaPath（命中判定带）、DamageAreaPath（伤害落点；未配置不执行区域伤害）。
        // 旧的 DetectionAreaPath / OnePunchAttackAreaPath 已并入基类。

        [ExportCategory("Dash")]
		/// <summary>冲刺速度 = 基础 Speed × 倍率（倍率语义：基础速度调整时冲刺自动适配）。</summary>
		[Export(PropertyHint.Range, "0.1,10,0.1")] public float DashSpeedMultiplier = 2f;
		private float DashSpeed => Enemy?.Speed * DashSpeedMultiplier ?? 0f;
		[Export(PropertyHint.Range, "0,2000,10")] public float DashDistance = 0f;
        [Export] public bool LockFacingDuringDash = true;
		[Export(PropertyHint.Range, "0,500,1")] public float MinDashDistanceBeforeSmash = 24f;
		[Export(PropertyHint.Range, "0,5,0.1")] public float SnapshotDelaySeconds = 0f; // 冲刺前等待一段时间再记录玩家位置

		[ExportCategory("Dash Prop Clear")]
		/// <summary>冲刺期间销毁沿路经过的一次性投掷道具(家具类:天然家具与乱码块件都清,不含投掷武器)。</summary>
		[Export] public bool DestroyFurnitureDuringDash { get; set; } = false;
		/// <summary>清障探测盒长度(世界像素):自敌人中心沿冲刺方向向前延伸。</summary>
		[Export(PropertyHint.Range, "0,600,5")] public float PropClearLength { get; set; } = 140f;
		/// <summary>清障探测盒高度(世界像素):以敌人原点垂直居中。</summary>
		[Export(PropertyHint.Range, "0,600,5")] public float PropClearHeight { get; set; } = 220f;

        private const float MinDashDistance = 32f;
		private const float PostCooldownDuration = 0.5f;

        private Area2D? _detectionArea;
        private EnemyAttackController? _controller;
		private bool _playerInsideDetection;

        private Vector2 _dashDirection = Vector2.Right;
		private Vector2 _dashTarget;
		private bool _isDashing;
		private bool _dashFinalized;
		private bool _skipRecoveryOnePunch;
		private float _postAttackCooldown;
		private bool _pendingCooldownExit;
        private Vector2 _dashPreviousPosition;
        private float _dashDistanceTraveled;
		private bool _canAttemptOnePunch;
		private float _snapshotTimer = 0f;
		private bool _waitingForSnapshot = false;

		public bool IsDashing => _isDashing;
		public bool IsDashFinished => _dashFinalized;

        protected override void OnInitialized()
        {
            base.OnInitialized();
            _controller = GetParent() as EnemyAttackController;

            _detectionArea = TriggerArea;
            if (_detectionArea != null && Enemy.CombatProfile == null)
            {
				_detectionArea.Monitoring = true;
                _detectionArea.BodyEntered += OnDetectionAreaBodyEntered;
				_detectionArea.BodyExited += OnDetectionAreaBodyExited;
			}

			SetPhysicsProcess(true);
        }

        public override void _ExitTree()
        {
            if (_detectionArea != null)
            {
				var entered = new Callable(this, MethodName.OnDetectionAreaBodyEntered);
				var exited = new Callable(this, MethodName.OnDetectionAreaBodyExited);
				if (_detectionArea.IsConnected(Area2D.SignalName.BodyEntered, entered))
				{
					_detectionArea.BodyEntered -= OnDetectionAreaBodyEntered;
				}

				if (_detectionArea.IsConnected(Area2D.SignalName.BodyExited, exited))
				{
					_detectionArea.BodyExited -= OnDetectionAreaBodyExited;
				}
            }

            base._ExitTree();
        }

        protected override bool CanStartCore()
        {
			if (Enemy?.CombatTarget == null) return false;
			if (IsRunning || IsOnCooldown) return false;
			if (Enemy.AttackTimer > 0) return false;
			if (_postAttackCooldown > 0f)
			{
				return false;
			}
			// TriggerArea 的选招和起手限制由非虚公共入口统一检查。

            AlignFacingWithPlayer();

			Vector2 toPlayer = Enemy.GetDirectionToPlayer();
			if (toPlayer == Vector2.Zero) return false;

			Vector2 facing = Enemy.FacingRight ? Vector2.Right : Vector2.Left;
			float angle = Mathf.RadToDeg(facing.AngleTo(toPlayer));
			return Mathf.Abs(angle) <= MaxAllowedAngleToPlayer;
		}

		protected override void OnAttackStarted()
		{
			base.OnAttackStarted();
			_isDashing = false;
			_dashFinalized = false;
			_skipRecoveryOnePunch = false;
			_postAttackCooldown = 0f;
			_pendingCooldownExit = false;
			_dashDistanceTraveled = 0f;
			_canAttemptOnePunch = MinDashDistanceBeforeSmash <= 0f;
			PrepareDashTowardsPlayer();
		}

		protected override void OnWarmupStarted()
		{
			base.OnWarmupStarted();
			if (Enemy != null)
			{
				Enemy.Velocity = Vector2.Zero;
			}

			// 有延迟则等待，无延迟直接快照
			if (SnapshotDelaySeconds > 0f)
			{
				_snapshotTimer = SnapshotDelaySeconds;
				_waitingForSnapshot = true;
			}
			else
			{
				_waitingForSnapshot = false;
				PrepareDashTowardsPlayer();
			}
        }

        protected override void OnActivePhase()
        {
			if (Enemy == null) return;
			_dashPreviousPosition = Enemy.GlobalPosition;
			_isDashing = true;
			Enemy.Velocity = _dashDirection * (DashSpeed * ActionRate);
        }

        protected override void OnRecoveryStarted()
        {
            base.OnRecoveryStarted();
			_playerInsideDetection = false;
			if (Enemy != null)
			{
				Enemy.Velocity = Vector2.Zero;
			}

			if (_skipRecoveryOnePunch)
			{
				_skipRecoveryOnePunch = false;
				return;
			}

			if (!_dashFinalized)
			{
				// 状态机可能在移动后先于本节点的物理帧结束冲刺，补查最后一段。
				UpdateDashTravelProgress();
				FinishDash();
			}

			if (!_canAttemptOnePunch)
			{
				//StartPostCooldown();
				_pendingCooldownExit = true;
				return;
			}

			if (!TryExecuteOnePunch())
			{
				//StartPostCooldown();
				_pendingCooldownExit = true;
			}
		}

		public override void _PhysicsProcess(double delta)
		{
			if (Enemy == null || !GodotObject.IsInstanceValid(Enemy) || !Enemy.IsInsideTree())
			{
				return;
			}

			// 快照延迟计时
			if (_waitingForSnapshot)
			{
				_snapshotTimer -= (float)delta * ActionRate;
				if (_snapshotTimer <= 0f)
				{
					_waitingForSnapshot = false;
					PrepareDashTowardsPlayer(); // 延迟结束，此时快照玩家位置
				}
				return; 
			}

			if (_postAttackCooldown > 0f)
			{
				// 若其他攻击已接管（本攻击未运行但状态为 Attack），
				// 立即放弃冷却追踪，避免 FinishCooldownState 误打断无关攻击。
				var currentStateName = Enemy?.StateMachine?.CurrentState?.Name;
				if (currentStateName == "Attack" && !IsRunning)
				{
					_postAttackCooldown = 0f;
					_pendingCooldownExit = false;
					return;
				}

				_postAttackCooldown -= (float)delta;
				if (_postAttackCooldown <= 0f)
				{
					_postAttackCooldown = 0f;
					if (_pendingCooldownExit)
					{
						FinishCooldownState();
						_pendingCooldownExit = false;
					}
				}
				return;
			}

			UpdateDashMovement(delta);
			UpdateDetectionTracking();
		}

		protected override bool ShouldHoldRecoveryPhase()
		{
			return false;
		}

		private void PrepareDashTowardsPlayer()
        {
            if (Enemy == null) return;

			Vector2 dashStart = Enemy.GlobalPosition;
			Vector2 direction;

			if (Enemy.CombatTarget != null)
			{
				// 只在冲刺开始时快照玩家方向；冲刺过程中不再追踪玩家位置点。
				direction = Enemy.AimPosition - dashStart;
			}
			else
			{
				direction = Enemy.FacingRight ? Vector2.Right : Vector2.Left;
			}

			if (direction == Vector2.Zero)
			{
				direction = Enemy.FacingRight ? Vector2.Right : Vector2.Left;
            }

			_dashDirection = direction.Normalized();
			float targetDistance;

			if (DashDistance > 0f)
			{
				targetDistance = DashDistance;
			}
			else
			{
				// 未配置 DashDistance 时，沿方向按当前 ActiveDuration 推导冲刺距离。
				float configuredDuration = Mathf.Max(ActiveDuration, 0.05f);
				targetDistance = DashSpeed * configuredDuration;
			}

			if (targetDistance < MinDashDistance)
			{
				targetDistance = MinDashDistance;
			}

			_dashTarget = dashStart + _dashDirection * targetDistance;

            if (LockFacingDuringDash && _dashDirection.X != 0)
            {
                Enemy.FlipFacing(_dashDirection.X > 0);
            }

			float dashTime = Mathf.Max(targetDistance / Mathf.Max(DashSpeed, 1f), 0.05f);
            ActiveDuration = dashTime;
        }

		private bool TryExecuteOnePunch()
        {
			if (Enemy == null) return false;

            if (Enemy.CombatProfile != null)
            {
                bool contact = AttackArea != null && Enemy.TargetOverlaps(AttackArea);
                DealDamage(DamageArea);
                return contact;
            }
            var player = Enemy.PlayerTarget;
			if (player == null)
			{
				return false;
			}

            ApplyAttackAreaMaskOverride(AttackArea);
            DealDamage(DamageArea!);

            if (!IsPlayerInsideOnePunchZone(player))
            {
				_playerInsideDetection = false;
				return false;
            }

			// 成功命中，施加伤害并击退。
			ApplyOnePunchDamage(player);
			ApplyOnePunchKnockback(player);
			_playerInsideDetection = false;

			// 命中后先保持当前攻击流程，避免动画被立即切到冷却状态。
			return true;
        }

		private void ApplyOnePunchDamage(SamplePlayer player)
		{
			if (Enemy == null) return;

			int damage = GetDamage();
		}

        private bool IsPlayerInsideOnePunchZone(SamplePlayer player)
        {
            return player.IsHitByArea(AttackArea);
        }

		private void ApplyOnePunchKnockback(SamplePlayer player)
		{
            if (DamageArea == null || !player.IsHitByArea(DamageArea)) return;
			if (Enemy == null) return;

			TryApplyPlayerKnockback(
				player,
				KnockbackDistance,
				KnockbackDuration,
				_dashDirection);
		}


		private void StartPostCooldown()
        {
			if (Enemy == null) return;

			bool starting = _postAttackCooldown <= 0f;
			_postAttackCooldown = PostCooldownDuration;
			Enemy.AttackTimer = Mathf.Max(Enemy.AttackTimer, PostCooldownDuration);
			Enemy.Velocity = Vector2.Zero;

			if (starting)
			{
				Enemy.Velocity = Vector2.Zero;
			}

			_pendingCooldownExit = true;
		}

		private void FinishCooldownState()
		{
			if (Enemy?.StateMachine == null) return;

			if (Enemy.StateMachine.CurrentState?.Name == "Attack")
			{
				Enemy.StateMachine.ChangeState("Walk");
			}

			if (IsRunning)
			{
				Cancel();
            }
        }

        private void OnDetectionAreaBodyEntered(Node body)
        {
            if (Enemy == null || Enemy.Distracted || body != Enemy.PlayerTarget) return;

			_playerInsideDetection = true;

			TryRequestAttackFromDetection("SignalEntered");
		}

		private void OnDetectionAreaBodyExited(Node body)
		{
			if (Enemy == null || Enemy.Distracted || body != Enemy.PlayerTarget) return;
			_playerInsideDetection = false;
		}

		private void UpdateDetectionTracking()
		{
			if (_detectionArea == null || Enemy?.CombatTarget == null) return;
			if (_postAttackCooldown > 0f) return;

			bool overlaps = Enemy.TargetBodyOverlaps(_detectionArea);
			if (overlaps)
			{
				_playerInsideDetection = true;
				TryRequestAttackFromDetection("Poll");
				return;
			}

			_playerInsideDetection = false;
		}

		private void TryRequestAttackFromDetection(string reason)
		{
			if (Enemy == null) return;
			if (Enemy.IsDeathSequenceActive || Enemy.IsDead) return;
            if (IsRunning || IsOnCooldown) return;
			if (Enemy.AttackTimer > 0) return;
			if (_postAttackCooldown > 0f) return;

			if (_controller != null && _controller.PeekQueuedAttack() != this)
			{
				return;
			}
			if (_controller != null && !_controller.CanStart()) return;

			if (Enemy.StateMachine?.CurrentState?.Name != "Attack")
            {
                Enemy.StateMachine?.ChangeState("Attack");
            }
        }

		private void UpdateDashMovement(double delta)
		{
			if (!_isDashing || Enemy == null) return;

			if (DestroyFurnitureDuringDash)
				EnemyDashPropClearer.ClearAhead(Enemy, _dashDirection, PropClearLength, PropClearHeight);
			UpdateDashTravelProgress();

			if (_canAttemptOnePunch && (Enemy.CombatProfile != null
                ? AttackArea != null && Enemy.TargetOverlaps(AttackArea)
                : Enemy.PlayerTarget != null && IsPlayerInsideOnePunchZone(Enemy.PlayerTarget)))
			{
				FinishDash(forceGrab: true);
				return;
			}

			Vector2 toTarget = _dashTarget - Enemy.GlobalPosition;
			float projected = toTarget.Dot(_dashDirection);

			if (projected <= 0f)
			{
				FinishDash();
				return;
			}

			// 快照距离沿用原速推导。MoveAndSlide 用物理步长，末步按实际剩余距离限速。
			float speed = DashSpeed * ActionRate;
			if (delta > 0) speed = Mathf.Min(speed, projected / (float)delta);
			Enemy.Velocity = _dashDirection * speed;
		}

		private void FinishDash(bool forceGrab = false)
		{
			if (Enemy == null) return;

			_dashFinalized = true;

			if (!forceGrab)
        	{
				//Enemy.GlobalPosition = _dashTarget;
			}

			Enemy.Velocity = Vector2.Zero;
			_dashPreviousPosition = Enemy.GlobalPosition;
			_isDashing = false;
			if (forceGrab)
			{
				_skipRecoveryOnePunch = true;
				ForceEnterRecoveryPhase();
				_canAttemptOnePunch = true;
				if (!TryExecuteOnePunch())
				{
					StartPostCooldown();
					FinishCooldownState();
				}
				return;
			}

			ForceEnterRecoveryPhase();
        }

		private void UpdateDashTravelProgress()
		{
			if (Enemy == null) return;
			Vector2 currentPosition = Enemy.GlobalPosition;
			Vector2 motion = _dashPreviousPosition - currentPosition;
			_dashPreviousPosition = currentPosition;
			_dashDistanceTraveled += motion.Length();
			if (!_canAttemptOnePunch)
			{
				float activeDistance = _dashDistanceTraveled - MinDashDistanceBeforeSmash;
				if (activeDistance < 0f) return;
				_canAttemptOnePunch = true;
				motion = motion.LimitLength(activeDistance);
			}
			// 穿透目标不截停冲刺，沿途与终点共用一次命中记录。
			CheckDashContacts(DamageArea, motion, _dashDirection);
		}

        private void AlignFacingWithPlayer()
        {
            if (Enemy == null) return;
            Vector2 toPlayer = Enemy.GetDirectionToPlayer();
            if (Mathf.Abs(toPlayer.X) > 0.01f)
            {
                Enemy.FlipFacing(toPlayer.X > 0f);
            }
        }

		protected override void OnAttackFinished()
		{
			base.OnAttackFinished();
			_waitingForSnapshot = false;
			// 清冲刺状态与残留速度：dash 中被 Cancel 打断会跳过 FinishDash/Recovery
			// （_isDashing 残留 true）——_PhysicsProcess 的 UpdateDashMovement 会在后续
			// 攻击期间每帧写入 dash 速度（如 Guard1 近战攻击时移动）
			_isDashing = false;
			_canAttemptOnePunch = false;
			if (Enemy != null)
				Enemy.Velocity = Vector2.Zero;
			_playerInsideDetection = false;
			if (_postAttackCooldown <= 0f)
			{
				StartPostCooldown();
			}
			_skipRecoveryOnePunch = false;
    }
}
}

