using Godot;
using Kuros.Core;
using Kuros.Core.Effects;
using Kuros.Actors.Enemies.States;
using Kuros.Actors.Heroes.States;

namespace Kuros.Actors.Enemies.Attacks
{
    /// <summary>
    /// 冲刺抓取攻击：
	/// 1. 玩家进入检测区域后触发预热；
	/// 2. 预热结束直线冲刺至玩家先前位置；
	/// 3. 冲刺结束若命中，施加冻结并进入逃脱判定；
	/// 4. 抓取期间由 Spine hit 关键帧触发伤害结算。
    /// </summary>
    public partial class EnemyChargeGrabAttack : EnemyAttackTemplate
    {
        protected override bool RequiresAttackArea => true;
        // 区域由基类统一提供：TriggerAreaPath（起手检测区；未配置 = 不做额外限制）、
        // AttackAreaPath（命中判定带）、DamageAreaPath（伤害落点；未配置不执行区域伤害）。
        // 旧的 DetectionAreaPath / GrabAreaPath 已并入基类。

        [ExportCategory("Dash")]
		/// <summary>冲刺速度 = 基础 Speed × 倍率（倍率语义：基础速度调整时冲刺自动适配）。</summary>
		[Export(PropertyHint.Range, "0.1,10,0.1")] public float DashSpeedMultiplier = 2f;
		private float DashSpeed => Enemy?.Speed * DashSpeedMultiplier ?? 0f;
		[Export(PropertyHint.Range, "0,2000,10")] public float DashDistance = 0f;
        [Export] public bool LockFacingDuringDash = true;
		[Export(PropertyHint.Range, "0,500,1")] public float MinDashDistanceBeforeGrab = 24f;
		[Export(PropertyHint.Range, "0,5,0.1")] public float SnapshotDelaySeconds = 0f; // 冲刺前等待一段时间再记录玩家位置

		[ExportCategory("Dash Prop Clear")]
		/// <summary>冲刺期间销毁沿路经过的一次性投掷道具(家具类:天然家具与乱码块件都清,不含投掷武器)。</summary>
		[Export] public bool DestroyFurnitureDuringDash { get; set; } = false;
		/// <summary>清障探测盒长度(世界像素):自敌人中心沿冲刺方向向前延伸。</summary>
		[Export(PropertyHint.Range, "0,600,5")] public float PropClearLength { get; set; } = 140f;
		/// <summary>清障探测盒高度(世界像素):以敌人原点垂直居中。</summary>
		[Export(PropertyHint.Range, "0,600,5")] public float PropClearHeight { get; set; } = 220f;

        [ExportCategory("Effects")]
		[Export(PropertyHint.Range, "0,10,0.1")] public float AppliedFrozenDuration = 5.0f;
		[Export] public StringName CooldownStateName = "CooldownFrozen";

		[ExportCategory("Escape")]
		[Export(PropertyHint.Range, "0,10,0.1")] public float EscapeWindowSeconds = 0.0f;
		[Export] public bool GrantInvincibilityOnEscape = true;
		[Export(PropertyHint.Range, "0,5,0.01")] public float EscapeInvincibilityDuration = 0.0f;

		private const float MinDashDistance = 32f;
		private const float PostCooldownDuration = 1.0f;

        private Area2D? _detectionArea;
        private EnemyAttackController? _controller;
		private bool _playerInsideDetection;

        private Vector2 _dashDirection = Vector2.Right;
		private Vector2 _dashTarget;
		private SamplePlayer? _grabbedPlayer;
		private bool _isEvaluatingEscape;	// 正在进行逃脱判定（玩家被抓住后或逃脱过程中）
		private float _escapeTimer;
		private bool _isDashing;
		private bool _dashFinalized;
		private bool _skipRecoveryGrab;
		private float _postAttackCooldown;
		private bool _pendingCooldownExit;
        private Vector2 _dashPreviousPosition;
        private float _dashDistanceTraveled;
        private bool _canAttemptGrab;
		private float _snapshotTimer = 0f;
		private bool _waitingForSnapshot = false;
		private bool _pendingSkill3Finisher;
		private PlayerFrozenState? _grabState;
		private GameActor? _heldEnemy;
		private FreezeEffect? _holdEffect;
		private AttackContext? _holdContext;

		public bool IsEvaluatingEscape => _isEvaluatingEscape;
		public bool IsDashing => _isDashing;
		public bool IsDashFinished => _dashFinalized;
		public virtual bool AreEscapeCountersCleared => true;
		public bool HasPendingSkill3Finisher => _pendingSkill3Finisher;
		protected float EscapeTimerRemaining => _escapeTimer;

		public void ConsumeSkill3FinisherRequest()
		{
			_pendingSkill3Finisher = false;
		}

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
            // 直接卸载不会经过死亡或收招，须解开仍在场的玩家。
            ReleaseEnemy();
            ReleasePlayer();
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
			_skipRecoveryGrab = false;
			_postAttackCooldown = 0f;
			_pendingCooldownExit = false;
			_dashPreviousPosition = Enemy?.GlobalPosition ?? Vector2.Zero;
			_dashDistanceTraveled = 0f;
			_canAttemptGrab = MinDashDistanceBeforeGrab <= 0f;
			_pendingSkill3Finisher = false;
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
			_isDashing = true;
			Enemy.Velocity = _dashDirection * (DashSpeed * ActionRate);

			if (RequireAnimationHitTrigger)
			{
				_animationHitReady = true;
			}
        }

        internal bool HasActiveGrab => _heldEnemy != null || _grabbedPlayer != null || _isEvaluatingEscape;

        // 抓住后由受控方的冻结时长决定释放时刻，循环动画和命中频率与之同速。
        public override float ActionRate => HasActiveGrab ? 1f : base.ActionRate;

        protected override void OnRecoveryStarted()
        {
            base.OnRecoveryStarted();
			_playerInsideDetection = false;
			if (Enemy != null)
			{
				Enemy.Velocity = Vector2.Zero;
			}

			if (_skipRecoveryGrab)
			{
				_skipRecoveryGrab = false;
				if (RequireAnimationHitTrigger && HasActiveGrab)
				{
					_animationHitReady = true;
				}
				return;
			}

			if (!_dashFinalized)
			{
				FinishDash();
			}

			if (HasActiveGrab)
			{
				if (RequireAnimationHitTrigger)
				{
					_animationHitReady = true;
				}
				return;
			}

			if (!_canAttemptGrab)
			{
				// 未达到可抓取条件时，等待攻击流程自然结束后再进入冷却。
				_pendingSkill3Finisher = true;
				return;
			}

			if (!TryExecuteGrab())
			{
				// 未抓到玩家时，不立即切冷却状态，避免直接打断攻击收尾动画。
				_pendingSkill3Finisher = true;
				return;
			}
		}

		public override void _PhysicsProcess(double delta)
		{
			if (Enemy == null || !GodotObject.IsInstanceValid(Enemy) || !Enemy.IsInsideTree())
			{
				return;
			}

			if (!IsEnemyAlive())
			{
				AbortActiveGrabDueToEnemyDeath();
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

			if (_heldEnemy != null && !IsEnemyHeld())
			{
				ReleaseEnemy();
				_animationHitReady = false;
				_pendingSkill3Finisher = true;
			}

			if (_isEvaluatingEscape && _grabbedPlayer != null)
			{
				if (!IsEnemyActionable() || !AttackContext.Live(_grabbedPlayer)
					|| !IsInstanceValid(_grabState) || !_grabState!.IsGrabbedBy(this))
				{
					Cancel();
					return;
				}
				_escapeTimer -= (float)delta;
				UpdateEscapeSequence(_grabbedPlayer, delta);

				if (_isEvaluatingEscape && _escapeTimer <= 0f)
				{
					ResolveEscape(false);
				}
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

		protected virtual void UpdateEscapeSequence(SamplePlayer player, double delta)
		{
			// 子类实现具体逃脱判定逻辑
		}

		protected override bool ShouldHoldRecoveryPhase()
		{
			return HasActiveGrab;
		}

		protected void ResolveEscape(bool escaped)
		{
			var player = _grabbedPlayer;
			if (player == null) return;
			ReleasePlayer(escaped);
			if (!IsRunning || !AttackContext.Live(player)) return;
			GrantPlayerInvincibilityAfterEscape(player, escaped);

			// 抓到后进入挣脱，判定结束（成功/失败）都进入 skill3 收尾；伤害由 hit 帧事件结算。
			_pendingSkill3Finisher = true;

			// 挣脱判定结束后不立即取消攻击，让恢复阶段自然收尾，避免瞬切冷却状态。
		}

		protected virtual void OnEscapeSequenceStarted(SamplePlayer player) { }

		protected virtual void OnEscapeSequenceFinished(SamplePlayer player, bool escaped) { }

		protected virtual void GrantPlayerInvincibilityAfterEscape(SamplePlayer player, bool escaped)
		{
			if (!escaped || !GrantInvincibilityOnEscape)
			{
				return;
			}

			if (player is not Kuros.Actors.Heroes.MainCharacter mainCharacter)
			{
				return;
			}

			float duration = EscapeInvincibilityDuration > 0f
				? EscapeInvincibilityDuration
				: mainCharacter.HitInvincibilityDuration;

			mainCharacter.StartHitInvincibility(duration);
		}

		private void PrepareDashTowardsPlayer()
        {
            if (Enemy == null) return;

			Vector2 dashStart = Enemy.GlobalPosition;
			Vector2 recordedTarget;

			if (Enemy.CombatTarget != null)
			{
				// Snapshot player position only once at dash start; no realtime retargeting during dash.
				recordedTarget = Enemy.AimPosition;
			}
			else
			{
				recordedTarget = dashStart + (Enemy.FacingRight ? Vector2.Right : Vector2.Left) * MinDashDistance;
			}

			Vector2 direction = recordedTarget - dashStart;
			if (direction == Vector2.Zero)
			{
				direction = Enemy.FacingRight ? Vector2.Right : Vector2.Left;
            }

			_dashDirection = direction.Normalized();

			float distanceToRecorded = direction.Length();
			float targetDistance = distanceToRecorded;

			if (DashDistance > 0)
			{
				targetDistance = Mathf.Min(distanceToRecorded, DashDistance);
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
			RecoveryDuration = 1.0f;
        }

		private bool TryExecuteGrab()
        {
			if (Enemy == null) return false;

            if (Enemy.CombatProfile != null) return TryGrabEnemy();
            var player = Enemy.PlayerTarget;
			if (!AttackContext.Live(player))
			{
				return false;
			}

			if (player is Kuros.Actors.Heroes.MainCharacter mainCharacter && mainCharacter.IsHitInvincible)
			{
				_playerInsideDetection = false;
				return false;
			}

            if (!IsPlayerInsideGrabZone(player))
            {
				_playerInsideDetection = false;
				return false;
            }

			// 玩家霸体（免疫眩晕）：抓取无效——不冻结、不进入挣脱流程（EscapeHUD 不显示），
			// 伤害由 hit 帧事件照常结算
			if (player.ActiveImmunities.HasFlag(ImmunityFlags.Stun))
			{
				_playerInsideDetection = false;
				return false;
			}

			_playerInsideDetection = false;
			var frozen = player.StateMachine?.GetNodeOrNull<PlayerFrozenState>("Frozen");
			if (frozen == null || !frozen.TryBeginGrab(this, AppliedFrozenDuration)) return false;
			_grabbedPlayer = player;
			_grabState = frozen;
			player.TreeExiting += OnGrabbedPlayerExiting;

			_isEvaluatingEscape = true;
			_escapeTimer = EscapeWindowSeconds > 0f ? EscapeWindowSeconds : AppliedFrozenDuration;
			if (RequireAnimationHitTrigger)
			{
				_animationHitReady = true;
			}
			OnEscapeSequenceStarted(player);
			return true;
        }

		// 只抓本次接触的战斗目标。身体、警戒区和同处伤害区的其他角色均不代替受击区。
		private static bool Touches(AttackContext context, GameActor target, Area2D? area)
		{
			foreach (var actor in context.TargetsInArea(area))
				if (actor == target) return true;
			return false;
		}

		private bool TryGrabEnemy()
		{
			if (Enemy.CombatTarget is not GameActor target || AttackContext.Capture(Enemy) is not { } context
				|| !Touches(context, target, AttackArea)) return false;

			if (AppliedFrozenDuration > 0 && !target.ActiveImmunities.HasFlag(ImmunityFlags.Stun)
				&& target.StateMachine?.HasState("Frozen") == true && target.EffectController is { } effects
				// 独立计时的眩晕由 Frozen → Hit → Frozen 自行续计，不能用可撤销的抓取覆盖。
				&& (target.StateMachine.CurrentState is not EnemyFrozenState || effects.GetEffect<FreezeEffect>() != null))
			{
				var hold = new FreezeEffect
				{
					Duration = AppliedFrozenDuration, ResumePreviousState = false,
					ManageAttackCooldown = false, IsBuff = false
				};
				target.ApplyEffect(hold);
				if (effects.GetEffect(hold.EffectId) == hold)
				{
					if (target.StateMachine.CurrentState?.Name == "Frozen")
					{
						_heldEnemy = target;
						_holdEffect = hold;
						_holdContext = context;
						_animationHitReady = RequireAnimationHitTrigger;
						return true;
					}
					effects.RemoveEffect(hold);
				}
				else hold.Free();
			}

			// 免控或已有独立眩晕时只结算原有冲撞，不开启循环命中或玩家挣脱。
			if (Touches(context, target, DamageArea))
				ResolveDeploymentContact(context, target, GetDamage(), DamageArea!.GlobalPosition, _dashDirection);
			return false;
		}

		private bool IsEnemyHeld() => AttackContext.Live(_heldEnemy) && _holdContext is { IsCancelled: false }
			&& _holdContext.Allows(_heldEnemy) && IsInstanceValid(_holdEffect) && !_holdEffect!.IsQueuedForDeletion()
			&& _heldEnemy.EffectController?.GetEffect(_holdEffect.EffectId) == _holdEffect
			&& !_heldEnemy.ActiveImmunities.HasFlag(ImmunityFlags.Stun) && _heldEnemy.CanBeAffected(_holdEffect);

		private void ReleaseEnemy()
		{
			var target = _heldEnemy;
			var hold = _holdEffect;
			_heldEnemy = null;
			_holdEffect = null;
			_holdContext = null;
			if (IsInstanceValid(target) && IsInstanceValid(hold) && IsInstanceValid(target!.EffectController))
				target.EffectController!.RemoveEffect(hold!);
		}

        private bool IsPlayerInsideGrabZone(SamplePlayer player)
        {
            return player.IsHitByArea(AttackArea);
        }

		private void OnGrabbedPlayerExiting()
		{
			if (IsRunning) Cancel();
			else ReleasePlayer();
		}

		private void ReleasePlayer(bool escaped = false)
		{
			var player = _grabbedPlayer;
			var frozen = _grabState;
			_grabbedPlayer = null;
			_grabState = null;
			_isEvaluatingEscape = false;
			_escapeTimer = 0f;
			if (player == null) return;

			if (IsInstanceValid(player)) player.TreeExiting -= OnGrabbedPlayerExiting;
			OnEscapeSequenceFinished(player, escaped);
			if (IsInstanceValid(frozen) && frozen!.IsGrabbedBy(this))
				frozen.EndExternalHold();
		}

		protected override void OnAnimationHit()
		{
			if (Enemy?.CombatProfile != null)
			{
				if (IsEnemyHeld() && Touches(_holdContext!, _heldEnemy!, DamageArea))
					ResolveDeploymentContact(_holdContext!, _heldEnemy!, GetDamage(), DamageArea!.GlobalPosition, _dashDirection);
				return;
			}
			if (AttackArea != null) ApplyAttackAreaMaskOverride(AttackArea);
			DealDamage(DamageArea!);

			if (_grabbedPlayer == null || !IsEnemyAlive())
			{
				return;
			}

			// 伤害来源为敌人当前坐标，若敌人在攻击过程中被击退或位移，伤害仍以当前坐标为准。
			// IsEnemyAlive() 已确保 Enemy 不为 null，因此此时 Enemy 必定有效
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
				if (!CooldownStateName.IsEmpty && Enemy.StateMachine != null)
				{
					Enemy.StateMachine.ChangeState(CooldownStateName);
				}
			}

			_pendingCooldownExit = true;
		}

		private void FinishCooldownState()
		{
			if (Enemy?.StateMachine == null) return;

			// 只有仍处于冷却状态时才负责退出；若外部效果已把状态切走则不干预。
			// 特别地，若已进入新的 Attack，绝不强制切回 Walk（会打断无关攻击）。
			if (Enemy.StateMachine.CurrentState?.Name == CooldownStateName)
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
			if (HasActiveGrab) return;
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
			// Frozen / Hit / Dying 状态下不允许发起新攻击
			var stateName = Enemy.StateMachine?.CurrentState?.Name;
			if (stateName == "Frozen" || stateName == "CooldownFrozen"
				|| stateName == "Hit" || stateName == "Dying" || stateName == "Dead") return;
            if (IsRunning || IsOnCooldown) return;
			if (Enemy.AttackTimer > 0) return;
			if (HasActiveGrab) return;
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

			ClearFurnitureAhead();
			UpdateDashTravelProgress();

			if (_canAttemptGrab && (Enemy.CombatProfile != null
                ? Enemy.CombatTarget is GameActor target && AttackContext.Capture(Enemy) is { } context && Touches(context, target, AttackArea)
                : Enemy.PlayerTarget != null && IsPlayerInsideGrabZone(Enemy.PlayerTarget)))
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

		private void ClearFurnitureAhead()
		{
			if (!DestroyFurnitureDuringDash) return;
			EnemyDashPropClearer.ClearAhead(Enemy, _dashDirection, PropClearLength, PropClearHeight);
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
				_skipRecoveryGrab = true;
				ForceEnterRecoveryPhase();
				_canAttemptGrab = true;
				if (!TryExecuteGrab())
				{
					// 强制收尾时若未抓到玩家，保持在攻击流程内，交由 OnAttackCompleted 进入冷却。
					_pendingSkill3Finisher = true;
				}
				return;
			}

			ForceEnterRecoveryPhase();
        }

		private void UpdateDashTravelProgress()
		{
			if (Enemy == null) return;
			Vector2 currentPosition = Enemy.GlobalPosition;
			float moved = (_dashPreviousPosition - currentPosition).Length();
			if (moved > 0f)
			{
				_dashDistanceTraveled += moved;
				_dashPreviousPosition = currentPosition;
				if (!_canAttemptGrab && _dashDistanceTraveled >= MinDashDistanceBeforeGrab)
				{
					_canAttemptGrab = true;
				}
			}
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

		private bool IsEnemyAlive()
		{
			return Enemy != null && !Enemy.IsDeathSequenceActive && !Enemy.IsDead;
		}

		/// <summary>
		/// 敌人是否处于可行动状态（未死亡、未冻结、未受击）。
		/// 用于冲刺/抓取物理更新阶段的守卫判断。
		/// </summary>
		private bool IsEnemyActionable()
		{
			if (!IsEnemyAlive()) return false;
			var stateName = Enemy?.StateMachine?.CurrentState?.Name;
			return stateName != "Frozen"
				&& stateName != "CooldownFrozen"
				&& stateName != "Hit"
				&& stateName != "Dying"
				&& stateName != "Dead";
		}

		private void AbortActiveGrabDueToEnemyDeath()
		{
			if (IsRunning) Cancel(clearCooldown: true);
			else if (HasActiveGrab)
			{
				ReleaseEnemy();
				ReleasePlayer();
			}
		}

		protected override void OnAttackFinished()
		{
			base.OnAttackFinished();
			ReleaseEnemy();
			ReleasePlayer();
			_waitingForSnapshot = false;
			_snapshotTimer = 0f;
			_pendingSkill3Finisher = false;
			_animationHitReady = false;
			// 清冲刺状态与残留速度：dash 中被打断（眩晕/冰冻）会跳过 Recovery，
			// _isDashing 残留 true 会让 _PhysicsProcess 在后续攻击期间每帧写入 dash 速度
			_isDashing = false;
			if (Enemy != null)
				Enemy.Velocity = Vector2.Zero;
			_playerInsideDetection = false;
			_skipRecoveryGrab = false;
		}

		protected override void OnAttackCompleted()
		{
			base.OnAttackCompleted();
			if (IsEnemyAlive() && _postAttackCooldown <= 0f)
				StartPostCooldown();
		}
	}
}
