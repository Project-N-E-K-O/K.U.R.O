using System.Collections.Generic;
using Godot;
using Kuros.Core;
using Kuros.Core.Events;

namespace Kuros.Fx
{
	/// <summary>
	/// 激光束（敌人通用）：视觉/计时继承 <see cref="LaserBeamVisualBase"/>（光束 Grow→Beam→Fade、
	/// 光点独立生命周期），本类负责：朝向初始化 + 自动瞄准（AutoAimAtPlayer）、
	/// 伤害/击退（TargetableFactions 阵营过滤）、首个遮挡目标截断。
	/// 投影只接收反馈，家具等实体仍可截断光束并挡住后方的目标。
	/// </summary>
	public partial class LaserBeamA : LaserBeamVisualBase, IFacingDirectional, IAttackContextReceiver
	{
		[ExportCategory("Damage")]
		[Export(PropertyHint.Flags, "Player,Enemy,WorldItem")]
		public TargetableFactions TargetableFactions = TargetableFactions.Player | TargetableFactions.WorldItem;
		[Export] public bool AllowSelfDamage { get; set; } = false;
		[Export(PropertyHint.Range, "0,500,1")] public int Damage = 0;

		[ExportCategory("Knockback")]
		[Export(PropertyHint.Range, "0,2000,1")] public float KnockbackDistance = 0f;
		[Export(PropertyHint.Range, "0.01,2,0.01")] public float KnockbackDuration = 0.18f;

		[ExportCategory("Targeting")]
		/// <summary>自动瞄准：射出前物理查询前方可攻击对象，光束向目标微倾斜。false = 保持 FacingRight 水平方向。</summary>
		[Export] public bool AutoAimAtPlayer = true;
		/// <summary>垂直倾斜上限（度）：水平基础方向固定，视觉与判定带在 ±此值内同步微调。</summary>
		[Export(PropertyHint.Range, "0,180,0.5")] public float MaxVerticalTiltDegrees = 5f;
		/// <summary>水平基础朝向：true = 向右（0°），false = 向左（180°）。由生成方（EnemyAttackTemplate）按敌人朝向设置。</summary>
		[Export] public bool FacingRight { get; set; } = true;

		/// <summary>由生成方传入实际发射者，用于阵营和自伤判定。</summary>
		public GameActor? Attacker { get; set; }
		public AttackContext? AttackContext { get; set; }

		public override void _Ready()
		{
			base._Ready();
			if (AttackContext == null && Attacker is SampleEnemy enemy)
				AttackContext = AttackContext.Capture(enemy);
			if (AttackContext is not { IsRestricted: true } context)
			{
				if (Attacker is SampleEnemy { CombatProfile: not null }) QueueFree();
				return;
			}
			Attacker = context.Attacker;
			bool self = AllowSelfDamage;
			context.ApplyPermissions(ref TargetableFactions, ref self, directed: true);
			AllowSelfDamage = self;
			if (_hitArea is { CollisionMask: not 0 } && context.ResolveTarget() is GameActor target)
				_hitArea.CollisionMask |= target.CollisionLayer | (target.CombatHitArea?.CollisionLayer ?? 0u);
		}

		/// <summary>已伤害目标（跨帧去重）：光束持续阶段每帧检测，每目标每光束最多一次伤害。</summary>
		private readonly HashSet<ulong> _damaged = new();

		/// <summary>单帧候选目标（阵营过滤后的真实接收者 + 沿光束轴的近边距离）。</summary>
		private readonly List<(Node Collider, Node Receiver, float NearEdge)> _targets = new();
		/// <summary>单帧截断距离 = 首个遮挡目标的近边；无遮挡 = 不截断。视觉与伤害共用同一判据。</summary>
		private float _stopDistance = float.MaxValue;
		/// <summary>接触线容差（像素）：近边差在此范围内的目标视为"同一排"，一并命中。</summary>
		private const float StopEdgeTolerance = 2f;

		/// <summary>
		/// 首帧方向初始化：按 FacingRight 设基础朝向；启用自动瞄准时对目标微倾斜。
		/// </summary>
		protected override void InitializeDirection()
		{
			// 根恒 0 旋转（旋转只作用于 Visual/判定带）：初始方向按 FacingRight
			float initAngle = FacingRight ? 0f : Mathf.Pi;
			if (_visual != null) _visual.Rotation = initAngle;
			else Rotation = initAngle; // 兼容无 Visual 节点的旧结构
			if (_hitArea != null) _hitArea.Rotation = initAngle;

			if (AutoAimAtPlayer && FindAimTarget() is Vector2 aimTarget)
				AimHorizontalWithVerticalTilt(aimTarget);
			// 友军使用世界空间目标，转过角度的父节点不能再次旋转判定带。
			if (AttackContext is { IsRestricted: true } && _hitArea != null)
			{
				float worldAngle = _hitArea.Rotation;
				_hitArea.GlobalRotation = worldAngle;
				if (_visual != null) _visual.GlobalRotation = worldAngle;
			}
		}

		public void AimHorizontalWithVerticalTilt(Vector2 globalTarget)
		{
			Vector2 toTarget = globalTarget - GlobalPosition;
			float baseAngle = FacingRight ? 0f : Mathf.Pi;
			bool front = FacingRight ? toTarget.X >= 0f : toTarget.X <= 0f;
			float tilt = 0f;
			if (front && toTarget != Vector2.Zero)
			{
				float maxR = Mathf.DegToRad(MaxVerticalTiltDegrees);
				float dySign = FacingRight ? 1f : -1f;
				tilt = Mathf.Atan2(toTarget.Y * dySign, Mathf.Abs(toTarget.X));
				tilt = Mathf.Clamp(tilt, -maxR, maxR);
			}
			// 旋转只作用于视觉层与判定带（根恒 0 旋转）：判定带跟随瞄准角度旋转，与视觉光束方向一致
			float angle = baseAngle + tilt;
			if (_visual != null) _visual.Rotation = angle;
			else Rotation = angle;
			if (_hitArea != null) _hitArea.Rotation = angle;
		}

		public void LookAtGlobal(Vector2 globalTarget)
		{
			Vector2 dir = (globalTarget - GlobalPosition).Normalized();
			if (dir == Vector2.Zero) return;
			if (_visual != null) _visual.Rotation = dir.Angle();
			else Rotation = dir.Angle();
		}

		/// <summary>
		/// 单帧收集：命中带内、通过阵营过滤的真实接收者 + 各自沿光束轴的近边距离，
		/// 并求出截断距离（最小近边）——本帧视觉截断与伤害筛选共用同一结果（所见即所伤）。
		/// 用当帧生长后的判定带同步查询，不等待 Area2D 的下一次物理帧重叠缓存。
		/// 判定带保持未截断长度，截断只作用于视觉与伤害筛选，避免丢失首个目标后反复伸缩。
		/// </summary>
		private void RefreshTargets()
		{
			_targets.Clear();
			_stopDistance = float.MaxValue;
			if (_hitArea == null || !_hitArea.Monitoring || _hitArea.CollisionMask == 0
				|| _hitShape?.Shape == null || _hitShape.Disabled || _currentLength <= 0f) return;
			if (Damage <= 0 && KnockbackDistance <= 0f) return;

			Vector2 beamDir = ResolveBeamDir();
			Vector2 origin = _hitArea.GlobalPosition;

			foreach (var collider in CurrentBandColliders(TargetableFactions))
				AddTarget(collider, origin, beamDir);
		}

		private void AddTarget(Node collider, Vector2 origin, Vector2 beamDir)
		{
			if (!GodotObject.IsInstanceValid(collider) || collider.IsQueuedForDeletion()) return;
			// 自伤保护也必须作用于遮挡；否则包含 Enemy 阵营的光束会被发射者自己截断。
			if (!AllowSelfDamage && DamageDispatcher.BelongsToActor(collider, Attacker)) return;
			if (DamageDispatcher.ResolveDamageReceiver(collider, TargetableFactions) is not Node receiver) return;
			if (!BeamContact.CanHit(AttackContext, Attacker, collider, receiver)) return;
			// 方向性目标（FireWallA 等屏障）拒收本方向时视为未命中 → 穿透：不伤害、也不构成遮挡
			// （与 DealDamage 同判据；投掷物侧同语义——放行方向继续飞）
			if (!DamageDispatcher.AcceptsAttackDirection(collider, beamDir, TargetableFactions, origin)) return;
			float nearEdge = Mathf.Max(0f, DistanceAlongAxisToNearEdge(collider, origin, beamDir));
			// 穿透类接收者可在遮挡物前收到反馈，自身不截断光束。
			if (receiver is not IPassThroughHitReceiver && nearEdge < _stopDistance) _stopDistance = nearEdge;
			_targets.Add((collider, receiver, nearEdge));
		}

		/// <summary>伤害结算：仅命中截断距离内的目标（首个目标及其同排）——其后的目标被遮挡，不穿透。</summary>
		private void ApplyDamage()
		{
			if (_hitArea == null) return;
			if (Damage <= 0 && KnockbackDistance <= 0f) return;

			float stop = Mathf.Min(_stopDistance, MaxLength);
			Vector2 beamDir = ResolveBeamDir();
			foreach (var (collider, receiver, nearEdge) in _targets)
			{
				if (IsQueuedForDeletion() || EnemyAttackLifetime.IsCancelled(this)) break;
				if (nearEdge > stop + StopEdgeTolerance) continue;
				TryDamageReceiver(collider, receiver, beamDir);
			}
		}

		/// <summary>光束世界轴向：与判定带一致的单位向量，倾斜时也按真实轴向计算截断距离。</summary>
		private Vector2 ResolveBeamDir()
		{
			float beamAngle = _hitArea?.GlobalRotation ?? (FacingRight ? 0f : Mathf.Pi);
			return new Vector2(Mathf.Cos(beamAngle), Mathf.Sin(beamAngle));
		}

		/// <summary>视觉截断：光束只画到截断距离（首个目标近边）——判定带保持全长，仅视觉层缩短。</summary>
		protected override void UpdateBeam()
		{
			base.UpdateBeam();
			// 生长阶段就计算遮挡；先更新本帧形状，再查询，最后截断本帧视觉。
			// 淡出沿用最后一次截断，避免伤害窗口关闭后光束突然穿出目标。
			if (_beamPhaseElapsed >= 0f && (_beamPhaseElapsed < GrowDuration || IsDamageWindowOpen))
			{
				try { RefreshTargets(); }
				catch (System.Exception ex) { LogTargetError("RefreshTargets", ex); }
			}
			TruncateBeamVisual(_stopDistance);
		}

		public override void _Process(double delta)
		{
			if (IsQueuedForDeletion() || EnemyAttackLifetime.IsCancelled(this)
				|| AttackContext is { IsRestricted: true } context && (context.IsCancelled || !context.Contains(this)))
			{
				QueueFree();
				return;
			}
			// 先推进时钟并同步本帧的视觉/遮挡，再按本帧阶段结算，避免跨阶段晚一帧。
			base._Process(delta);

			if (!IsQueuedForDeletion() && IsDamageWindowOpen)
			{
				try { ApplyDamage(); }
				catch (System.Exception ex) { LogTargetError("ApplyDamage", ex); }
			}
		}

		/// <summary>目标检索/结算异常只记录一次（含堆栈），之后静默防刷屏。</summary>
		private bool _targetErrorLogged;
		private void LogTargetError(string phase, System.Exception ex)
		{
			if (_targetErrorLogged) return;
			_targetErrorLogged = true;
			GD.PushError($"[LaserBeamA {GetInstanceId()}] {phase} 抛异常（此后静默）: {ex}");
		}

		private void TryDamageReceiver(Node collider, Node receiver, Vector2 beamDir)
		{
			if (!BeamContact.CanHit(AttackContext, Attacker, collider, receiver)) return;
			// 跨帧去重：每目标每光束最多一次伤害
			ulong id = receiver.GetInstanceId();
			if (_damaged.Contains(id)) return;

			var origin = _hitArea?.GlobalPosition ?? GlobalPosition;
			ulong before = (receiver as IAttackBlockReporter)?.BlockSequence ?? 0;
			bool dealt = AttackContext is { IsRestricted: true } context
				? receiver is GameActor enemy && context.TryDamage(enemy, Damage, origin)
				: DamageDispatcher.DealDamage(collider, Damage, origin, Attacker,
					DamageSource.DirectAttack, TargetableFactions, AllowSelfDamage, null, beamDir,
					impact: new(beamDir, KnockbackDistance, KnockbackDuration), requireAcceptedDamage: true);
			if (receiver is IPassThroughHitReceiver || BeamContact.Consumed(AttackContext, receiver, before, dealt))
				_damaged.Add(id);
			if (!dealt) return;

			// 击退只对 GameActor（WorldItem 无速度概念）
			if (receiver is GameActor actor && BeamContact.InRoom(AttackContext, Attacker, actor)
				&& AttackContext?.Allows(actor) != false)
			{
				if (KnockbackDistance > 0f)
					actor.ApplyKnockbackDisplacement(beamDir, KnockbackDistance, KnockbackDuration);
			}
		}

		/// <summary>
		/// 只瞄准本次攻击在发射房间内的目标。目标缺失时保持水平。
		/// 目标在光束背后（FacingRight 反侧）时由 AimHorizontalWithVerticalTilt 的 front 检查保持水平。
		/// </summary>
		private Vector2? FindAimTarget()
		{
			var target = AttackContext?.ResolveTarget();
			return target != null && BeamContact.InRoom(AttackContext, Attacker, target)
				? AttackContext.AimCenter(target) : null;
		}
	}
}
