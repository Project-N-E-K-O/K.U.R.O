using Godot;
using Kuros.Actors.Enemies.States;
using Kuros.Core.Effects;
using Kuros.Actors.Enemies.Attacks;
using Kuros.Core;
using Kuros.Managers;
using Kuros.Scenes;

namespace Kuros.Actors.Enemies
{
	/// <summary>
	/// F1 机械桩炮台/机枪台（Enemy_F1_rogueAI_Cannon / _MachineGun 共用）：固定在机械桩（滑槽）上的固定炮位。
	///
	/// **朝向完全靠动画**：这套骨架的 `d_*` 是美术手绘的镜像孪生（朝向左），`turn`/`d_turn` 片子自己完成翻转，
	/// 所以引擎侧**绝不能写 `SpineSprite.scale.x`**（会双重镜像）——场景上的 `LockFacing = true` 是必要条件
	/// （它是"引擎不会去翻 scale"的唯一保证：`GameActor.FlipFacing` 会被它拦下）。本脚本因此只做五件事：
	///   1. 朝向提交时镜像"前向锚点"（开火判定形状 + 出膛特效 Marker 的 local X 符号）——
	///      否则转身后判定/出膛点还留在旧的一侧；
	///   2. 开火门：转身期间不起新招（主闸其实是那个前向矩形：转身中玩家按定义不在里面）；
	///   3. 钉在桩上：拒绝一切强制位移；
	///   4. 沿轨维持间距：玩家在攻击矩形外时也要自己靠过去，否则它会原地站着既不开火也不追；
	///   5. 常态免伤：伤害与效果一律拒绝、攻击期间按**弱点窗口**放行——窗口由 EnemyWeakpointWindow 组件
	///      按"正在跑的招"细分（两炮台一致；组件缺失回退"整个 Attack 状态可受击"）。
	///
	/// 移动由滑槽负责：场景里挂 <see cref="RailChaseMovement"/> 但长期 `ExternalDrive = true`
	/// （只保留它的每帧硬钳，不许它自己追人），位移只在 Attack 状态由
	/// <see cref="RailKeepDistanceBehavior"/> 与攻击状态提交。
	///
	/// 具体敌人（炮台 / 机枪台）只差**攻击特效**，各自建一个空子类挂到自己的场景根节点即可；
	/// 要让某个炮位豁免间距逻辑或改用别的锚点，覆写对应成员。
	/// </summary>
	[GlobalClass]
	public partial class EnemyF1RogueAITurret : SampleEnemy, IMobileRoomMember
	{
#if DEBUG
		internal override bool AllowsDebugSweep => false;
#endif
		[ExportCategory("Turret 炮位")]
		/// <summary>前向锚点：这些节点的 local X 符号会随朝向镜像（开火判定形状、非骨骼挂载的出膛 Marker）。
		/// 转身组件 / 沿轨保持距离组件 / 滑槽追击都按**类型**在子节点里找（改名、挪层级都不用同步路径）；
		/// 开局朝向由转身组件第一帧按玩家侧直接提交，不需要配。
		/// 注意不要往清单里放：SpineSprite（d_* 是手绘镜像，引擎再翻就是双重镜像）；
		/// 若出膛 Marker 挂在 SpineBoneNode2 下、由 <c>SpineBoneAnchor</c> 按骨骼矩阵自己镜像，也不要放进来。</summary>
		[Export] public Godot.Collections.Array<NodePath> ForwardAnchorPaths { get; set; } = new()
		{
			new("Sprite2D/AttackArea/CollisionShape2D"),
		};

		private readonly System.Collections.Generic.List<(Node2D Node, float OffsetX)> _forwardAnchors = new();
		private EnemyF1RogueAITurretFacingController? _facing;
		private RailKeepDistanceBehavior? _keepDistance;
		private RailChaseMovement? _railChase;
		private EnemyWeakpointWindow? _weakpoint;
		public bool IsAIShutdown { get; private set; }
		bool IMobileRoomMember.UsesPositionForRoom => CombatProfile == null;
		/// <summary>仅守翼场景注册为所属翼房的主罐守卫。普通炮位可与守卫同房。</summary>
		[Export] public bool GuardWing { get; set; }
		[Export(PropertyHint.Range, "100,12000,100")] public float ReturnSpeed { get; set; } = 5000f;
		[Export(PropertyHint.Range, "100,60000,100")] public float ReturnAcceleration { get; set; } = 32000f;
		[Export] public bool ReturnToFarEnd { get; set; }
		[Export(PropertyHint.Range, "0,4000,50")] public float GuardAdvance { get; set; } = 1550f;
		public OverloadRoom? HomeRoom { get; private set; }
		public bool IsDefendingWing { get; private set; }
		public bool IsReturning { get; private set; }
		internal bool HasLiveContact => !IsAIShutdown && !IsReturning && (HomeRoom == null || CanEngage());
		protected EnemyAttackController? Attacks { get; private set; }
		protected bool AtWingPost { get; private set; }
		internal virtual Node2D? PostAim => null;
		protected bool IsTurning => _facing?.IsTurning == true;

		/// <summary>子类可按房间锚点指定当前炮位。未指定时仍走原来回罐、有限前压的规则。</summary>
		protected virtual Vector2? SelectWingPost(float dt) => null;
		protected virtual (float Speed, float Acceleration) PostDrive => (ReturnSpeed, ReturnAcceleration);
		private Vector2 _postVelocity;

		// 两轴各自制动。预留本帧行程，再用剩余距离限制刹车速度，避免到位时突然截停。
		private static float DriveAxis(float from, float to, float previous, float speed, float acceleration,
			float dt, out float next)
		{
			float delta = to - from;
			float dv = acceleration * dt;
			float braking = Mathf.Sqrt(dv * dv + 2 * acceleration * Mathf.Abs(delta)) - dv;
			float desired = Mathf.Sign(delta) * Mathf.Min(speed, braking);
			next = Mathf.MoveToward(previous, desired, dv);
			if (Mathf.Abs(delta) < .1f || (next * delta > 0 && Mathf.Abs(next * dt) >= Mathf.Abs(delta)))
			{
				next = 0;
				return to;
			}
			return from + next * dt;
		}

		private bool CanEngage()
		{
			if (CombatProfile != null) return true;
			if (IsAIShutdown || IsReturning || PlayerTarget is not { } target
				|| !AttackContext.SameRoom(this, target)) return false;
			if (HomeRoom == null) return true;
			var room = OverloadRoom.FindAt(target);
			return room != null && room.ContainsPoint(GlobalPosition) &&
				(room == HomeRoom ? IsDefendingWing : !room.IsWing);
		}

		public override bool IsPlayerWithinDetectionRange()
		{
			bool detected = base.IsPlayerWithinDetectionRange();
			return (detected || IsDefendingWing) && CanEngage();
		}

		// 入房先回防。指定炮位期间停用自动间距，纵轴仍由滑槽负责。
		private bool UpdateDefense(float dt)
		{
			var previous = _postVelocity;
			_postVelocity = Vector2.Zero;
			if (CombatProfile != null || PlayerTarget is not { } player || !IsInstanceValid(player)) return false;
			var room = HomeRoom == null ? null : OverloadRoom.FindAt(player);
			bool defending = room != null && room == HomeRoom;
			if (defending != IsDefendingWing)
			{
				previous = Vector2.Zero;
				IsDefendingWing = IsReturning = defending;
				_railChase?.ClearTemporaryLimits(this);
			}
			var postTarget = SelectWingPost(dt);
			AtWingPost = false;
			if (!CanEngage() && Attacks?.IsRunning == true) Attacks.Cancel(clearCooldown: true);
			if (HomeRoom == null) return false;
			if (!defending && room is { IsWing: false }) return false;
			if (!IsReturning && defending && !postTarget.HasValue) return false;
			StopSpacing();
			if ((!IsReturning && !postTarget.HasValue) || IsSpacingBlockedState() || _railMount is not { IsResolved: true } rail
				|| HomeRoom.JarAnchor is not { } anchor) return true;
			float post = Mathf.Clamp(anchor.GlobalPosition.X, rail.CarriageLo, rail.CarriageHi);
			float targetX = postTarget is { } point ? Mathf.Clamp(point.X, rail.CarriageLo, rail.CarriageHi)
				: ReturnToFarEnd ? rail.CarriageFar : post;
			var (speed, acceleration) = PostDrive;
			float x = DriveAxis(GlobalPosition.X, targetX, previous.X, speed, acceleration, dt, out _postVelocity.X);
			GlobalPosition = new Vector2(x, GlobalPosition.Y);
			if (postTarget is { } target)
			{
				float y = Mathf.Clamp(rail.GetCoordinate(target), rail.SlotStart, rail.SlotEnd);
				float step = DriveAxis(rail.CurrentRailCoordinate, y, previous.Y, speed, acceleration, dt, out _postVelocity.Y);
				rail.SetTargetInTime(step, dt);
				AtWingPost = Mathf.IsEqualApprox(x, targetX) && Mathf.IsEqualApprox(rail.CurrentRailCoordinate, y);
			}
			else rail.SetTarget(rail.GetCoordinate(anchor.GlobalPosition));
			if (IsReturning && (postTarget.HasValue ? AtWingPost : Mathf.IsEqualApprox(x, targetX)))
			{
				IsReturning = false;
				var bounds = HomeRoom.WorldBounds;
				_railChase?.SetTemporaryLimits(this, Mathf.Max(bounds.Position.X, post - GuardAdvance),
					Mathf.Min(bounds.End.X, post + GuardAdvance));
			}
			return true;
		}

		/// <summary>永久关闭本炮位 AI，保留 Idle 动画和实体，不产生死亡/击杀结算。</summary>
		public void ShutdownAI()
		{
			if (CombatProfile != null || IsAIShutdown || IsDeadOrDying || IsDead) return;
			IsAIShutdown = true;
			ResolveNodesForShutdown(this);
			GetNodeOrNull<EnemyJarAssistStunState>("StateMachine/JarAssistStun")?.StopForShutdown();
			StateMachine?.ChangeState("Idle");
			var controller = StateMachine?.GetNodeOrNull<EnemyAttackController>("Attack/AttackController");
			controller?.Cancel(clearCooldown: true);
			controller?.SetPhysicsProcess(false);
			GetNodeOrNull<EnemyEmpowerController>("EmpowerController")?.Clear();
			_facing?.StopForShutdown();
			StopSpacing();
		}

		// 起手可能晚于炮台本帧的间距更新。立即停用自动间距，避免它在帧末写回旧速度。
		internal void StopSpacing()
		{
			if (_keepDistance != null) _keepDistance.Active = false;
			Velocity = Vector2.Zero;
			FreezeRailSlide();
		}

		private static void ResolveNodesForShutdown(Node node)
		{
			foreach (Node child in node.GetChildren())
			{
				if (child is Kuros.Actors.Enemies.Attacks.JarAssistAttack assist) assist.CancelAssist();
				ResolveNodesForShutdown(child);
			}
		}

		public override void _Ready()
		{
			base._Ready();

			ResolveNodes();

			// 记录前向锚点的初始 X，并按当前朝向镜像一次
			foreach (var path in ForwardAnchorPaths)
			{
				var node = path.IsEmpty ? null : GetNodeOrNull<Node2D>(path);
				if (node == null)
				{
					GD.PushWarning($"{Name}: 前向锚点 {path} 未找到，转身后不会镜像");
					continue;
				}
				_forwardAnchors.Add((node, node.Position.X));
			}
			MirrorForwardAnchors(FacingRight);
			Attacks = StateMachine?.GetNodeOrNull<EnemyAttackController>("Attack/AttackController");
			if (GuardWing && CombatProfile == null) HomeRoom = OverloadRoom.BindGuard(this);
			if (HomeRoom?.JarBroken == true) ShutdownAI();
		}

		public override void _ExitTree()
		{
			if (_facing != null && GodotObject.IsInstanceValid(_facing))
				_facing.FacingCommitted -= OnFacingCommitted;
			base._ExitTree();
		}

		public override void _PhysicsProcess(double delta)
		{
			base._PhysicsProcess(delta);
			if (IsAIShutdown)
			{
				StopSpacing();
				return;
			}

			// 刷新基类的玩家引用：它只在"检测范围查询"里更新，而炮位把 RailChaseMovement 的追击关掉了
			// （ExternalDrive=true，只留硬钳）→ 没有别的系统会去查 → 不在这里查一次，攻击控制器/
			// 限位类逻辑会永远看不到玩家（PlayerTarget 恒 null）。
			IsPlayerWithinDetectionRange();
			if (UpdateDefense((float)delta)) return;

			// 沿轨维持间距：**不只是 Attack 期间**——玩家在攻击矩形外时也要自己靠过去。
			// 受击/冻结/眩晕/死亡期间不接管（与机械侧"被击不驱动移动"同一约定）；
			// 子类可指定"某些攻击期间站桩"（ShouldSuppressSpacingForAttack）——抑制期间两轴都停：
			// keep-distance 关掉（机械轴不再走），并把滑槽冻结在当前位（否则滑槽会继续滑向最后目标）。
			if (_keepDistance != null && GodotObject.IsInstanceValid(_keepDistance))
			{
				bool suppressByAttack = ShouldSuppressSpacingForAttack();
				_keepDistance.Active = !IsSpacingBlockedState() && !suppressByAttack;
				if (suppressByAttack) FreezeRailSlide();
			}
		}

		/// <summary>攻击期间是否抑制"沿轨保持间距 + 滑槽升降"（子类覆写：如机枪台近战招要求站桩）。
		/// 默认不抑制——扫射等"边打边退"的设计不受影响。</summary>
		protected virtual bool ShouldSuppressSpacingForAttack() => false;

		private SlideRailMount? _railMount;
		private bool _railMountWarned;

		/// <summary>把滑槽冻结在当前坐标（抑制期间每帧调用）：keep-distance 停发目标后，
		/// 若不冻结，滑槽会按自己的速度继续滑向最后目标——表现为"该阶段滑轨还在升降"。</summary>
		private void FreezeRailSlide()
		{
			if (CombatProfile != null) return;
			_railMount ??= SlideRailMount.FindFor(this);
			if (_railMount == null || !GodotObject.IsInstanceValid(_railMount))
			{
				if (!_railMountWarned)
				{
					_railMountWarned = true;
					GD.PushWarning($"{Name}: 未挂在滑槽（SlideRailMount）下，攻击期间无法冻结滑槽");
				}
				return;
			}

			if (!_railMount.IsResolved) _railMount.ResolveNow();
			_railMount.SetTarget(_railMount.CurrentRailCoordinate);
		}

		/// <summary>罐子协助成功：有强化组件时激活；未接入的炮位维持原行为。</summary>
		public virtual void OnJarAssistCompleted()
		{
			if (IsAIShutdown || IsDeadOrDying) return;
			GetNodeOrNull<EnemyEmpowerController>("EmpowerController")?.Activate();
		}

		/// <summary>罐子协助失败：进入指定总时长的 JarAssistStun（起步、循环、恢复）。</summary>
		public void EnterJarAssistStun(float seconds)
		{
			if (IsAIShutdown || IsDeadOrDying) return;

			var stun = StateMachine?.GetNodeOrNull<EnemyJarAssistStunState>("JarAssistStun");
			if (stun == null)
			{
				GD.PushWarning($"{Name}: StateMachine 下缺少 JarAssistStun 状态，无法进入罐子眩晕");
				return;
			}

			stun.Duration = Mathf.Max(0.1f, seconds);
			var empower = GetNodeOrNull<EnemyEmpowerController>("EmpowerController");
			if (empower?.ClearOnJarAssistStun == true) empower.Clear();
			StateMachine!.ChangeState("JarAssistStun");
		}

		/// <summary>转身期间不起新招（纵深防御；真正的主闸是"玩家不在前向矩形里"）。</summary>
		public override bool CanStartAttack()
			=> CanEngage() && !IsTurning && base.CanStartAttack();

		/// <summary>钉在机械桩上：击退/吸附等一切强制位移都推不动它。</summary>
		public override void ApplyKnockbackDisplacement(Vector2 direction, float distance, float duration)
		{
			// 有意空实现（炮位固定）
		}

		/// <summary>常态免伤（同 rogueAI / 磁铁臂 / netAdmin 的"常态免伤族"，见 EFFECT_STANDARD 第八节）：
		/// 伤害与效果一律拒绝——**攻击期间按"弱点窗口"放行**：窗口由 <see cref="EnemyWeakpointWindow"/> 组件
		/// 按"正在跑的招"细分（攻击名 → (起, 止) 秒，从该招起手计；未列出的招整个攻击期间开放；
		/// 招间空档 / 被打断后关闭）。组件未挂时回退"整个 Attack 状态可受击"（防呆，缺失会警告一次）。
		/// 被放行/被拒的副作用与其他同族一致：自动选目标（追踪弹幕/浮游炮/光束截断）会跳过免疫中的它；
		/// 想让它挨打时不被硬直，给攻击配 GrantImmunities 霸体即可，那是招式的既有开关）。</summary>
		public override bool CanBeAffected(ActorEffect? effect)
		{
			if (CombatProfile != null || IsAIShutdown) return false;
			// 罐子眩晕期间是明确的输出窗口：允许纯伤害进入判定（效果仍按原弱点规则）。
			if (effect == null && StateMachine?.CurrentState?.Name == "JarAssistStun")
				return true;
			if (effect == null && StateMachine?.CurrentState?.Name == "Hit"
				&& StateMachine.GetNodeOrNull<EnemyJarAssistStunState>("JarAssistStun")?.IsActive == true)
				return IsHitWeakpointOpen();

			return _weakpoint != null && GodotObject.IsInstanceValid(_weakpoint)
				? _weakpoint.IsOpen
				: (StateMachine?.CurrentState?.Name ?? string.Empty) == "Attack";
		}

		/// <summary>Hit 伤害统一由弱点组件判断，缺少组件时保持原有全程可受伤。</summary>
		protected bool IsHitWeakpointOpen()
			=> _weakpoint != null && GodotObject.IsInstanceValid(_weakpoint) ? _weakpoint.IsHitOpen : true;

		// ── 内部 ──────────────────────────────────────────────────────────

		/// <summary>组件都按**类型**在直接子节点里找：改名/换层级都不用同步路径配置（各只有一个实例，无歧义）。</summary>
		private void ResolveNodes()
		{
			_facing = FindChildByType<EnemyF1RogueAITurretFacingController>();
			if (_facing != null)
				_facing.FacingCommitted += OnFacingCommitted;
			else
				GD.PushWarning($"{Name}: 子节点里没有转身组件（EnemyF1RogueAITurretFacingController），本炮位不会转身");

			_keepDistance = FindChildByType<RailKeepDistanceBehavior>();

			// 滑槽的追击让位：只保留它的每帧硬钳（本炮位的位移自己提交）
			_railChase = FindChildByType<RailChaseMovement>();
			if (_railChase != null)
				_railChase.ExternalDrive = true;   // 不许它自己追人

			// 弱点窗口：常态免伤的可受击窗口按"正在跑的招"细分（表在组件上；缺失回退整个 Attack 状态）
			_weakpoint = FindChildByType<EnemyWeakpointWindow>();
			if (_weakpoint == null)
				GD.PushWarning($"{Name}: 子节点里没有弱点窗口组件（EnemyWeakpointWindow），常态免伤回退为“整个 Attack 状态可受击”");
		}

		private T? FindChildByType<T>() where T : Node
		{
			foreach (var child in GetChildren())
				if (child is T typed) return typed;
			return null;
		}

		/// <summary>转身组件提交朝向时：**由宿主写朝向**（`FacingRight` 的 setter 是 protected，平级组件写不了），
		/// 并镜像前向锚点。</summary>
		private void OnFacingCommitted(bool facingRight)
		{
			FacingRight = facingRight;
			MirrorForwardAnchors(facingRight);
		}

		/// <summary>把"前向锚点"的 local X 按朝向镜像（保留各自初始的绝对值）。
		/// 不镜像 SpineSprite：那套骨架的 d_* 是手绘镜像，引擎再翻就是双重镜像。</summary>
		private void MirrorForwardAnchors(bool facingRight)
		{
			foreach (var (node, offsetX) in _forwardAnchors)
			{
				if (node == null || !GodotObject.IsInstanceValid(node)) continue;

				var position = node.Position;
				position.X = facingRight ? Mathf.Abs(offsetX) : -Mathf.Abs(offsetX);
				node.Position = position;
			}

			// 低频状态变更（只在朝向提交时发生）→ 无条件打点，与 magnet/boss 的状态日志同一风格
			GD.Print($"{Name}: 前向锚点已镜像（朝向 = {(facingRight ? "右" : "左")}，{_forwardAnchors.Count} 个）");
		}

		/// <summary>这些状态下不接管机械轴移动：受击/冻结/眩晕/死亡（与机械侧"被击不驱动移动"同一约定）。
		/// 其余状态（Idle/Walk/Attack…）都要维持间距。</summary>
		private bool IsSpacingBlockedState()
		{
			string current = StateMachine?.CurrentState?.Name ?? string.Empty;
			return current is "Hit" or "Frozen" or "CooldownFrozen" or "JarAssistStun" or "Dying" or "Dead";
		}
	}
}
