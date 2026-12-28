using Godot;
using System;
using System.Collections.Generic;
using Kuros.Core;
using Kuros.Core.Events;
using Kuros.Utils;
using Kuros.Systems.Stage;
using Kuros.Actors.Enemies.States;
using Kuros.Actors.Enemies.Attacks;
using Kuros.Actors.Enemies;

public partial class SampleEnemy : GameActor
{
	private bool _allowFlyOver = true;
	/// <summary>允许飞行中的玩家穿过本体。不会改变攻击区域或地面碰撞层。</summary>
	[Export] public bool AllowFlyOver
	{
		get => _allowFlyOver;
		set
		{
			_allowFlyOver = value;
			FlightPassage.SetAllowed(this, value);
		}
	}

	[ExportCategory("Behavior")]
	[Export] public EnemyBehaviorConfig? BehaviorConfig { get; set; }
	/// <summary>运行时生成的角色播放出场提示，召唤部件等可关闭。</summary>
	[Export] public bool PlaySpawnSound { get; set; } = true;

	[ExportCategory("Boss HUD")]
	/// <summary>是否为 Boss（end 关卡高血精英）：BossHUD 为其显示屏幕血条。</summary>
	[Export] public bool IsBoss { get; set; } = false;
	/// <summary>Boss 血条显示名（如"网管"）；为空则不显示名字；非 Boss 忽略。</summary>
	[Export] public string DisplayName { get; set; } = string.Empty;
	/// <summary>Boss 血条图标（png）；为空则不显示图标。</summary>
	[Export] public Texture2D? BossIcon { get; set; }

	[ExportCategory("Debug")]
	[Export] public bool EnableStateDebugOverlay = false;
	[Export] public Vector2 DebugOverlayOffset = new(-90f, -90f);
	[Export(PropertyHint.Range, "8,128,1")] public int DebugOverlayFontSize = 14;
	[Export] public Color DebugOverlayColor = new(1f, 0f, 0f, 1f);
	/// <summary>调试覆盖层的绘制 z 索引（**绝对**值，默认 10）：不跟敌人自身的 z_index 走。
	/// 覆盖层由独立子节点绘制（见 <see cref="EnemyStateDebugOverlay"/>），所以敌人再怎么调 z 都不影响可读性。</summary>
	[Export] public int DebugOverlayZIndex { get; set; } = 10;

	[ExportCategory("Detection")]
	[Export] public Area2D? DetectionArea { get; private set; }
	[Export(PropertyHint.Range, "200,1000,10")] public float AttackRangeCheckDistance = 500f;

	[ExportCategory("Attack")]
	[Export] public Area2D? AttackArea { get; private set; }

	[ExportCategory("Score")]
	[Export] public int ScoreValue = 10;
	[Export] public bool GrantsCompanionStar { get; set; }

	/// <summary>死亡时是否给玩家加分数。测试控制台（EnemySpawnConsole）生成的敌人置 false——清场/击杀不应获得分数。</summary>
	public bool GrantsScore { get; set; } = true;

	/// <summary>只有完成选敌、伤害和派生效果迁移的型号才允许作为独立部署使用。</summary>
	public virtual bool SupportsCombatProfile => false;
	public AttackProfile? CombatProfile { get; private set; }
	internal const string ReplicaBodyGroup = "enemy_replica_bodies";
	internal override bool CreditsPlayerKill => CombatProfile?.Beneficiary is SamplePlayer;
	public override bool AcceptsAttackContact => CombatProfile == null;

	/// <summary>致死击退结束、进入倒地状态时通知一次。扫描方只复制型号和位置，不持有尸体。</summary>
	public static event Action<SampleEnemy>? DefeatedForScan;
	private bool _scanClosed;

	internal void NotifyDefeatedForScan()
	{
		if (_scanClosed || _fallDeath || !IsDeathSequenceActive || CurrentHealth > 0
			|| !SupportsCombatProfile || CombatProfile != null || !IsInsideTree() || IsQueuedForDeletion()) return;
		_scanClosed = true;
		DefeatedForScan?.Invoke(this);
	}

	public void ConfigureCombat(AttackProfile profile)
	{
		ArgumentNullException.ThrowIfNull(profile);
		if (!SupportsCombatProfile || CombatProfile != null || IsInsideTree() || IsNodeReady()
			|| _stageScaled || IsQueuedForDeletion() || profile.IsCancelled
			|| !IsInstanceValid(profile.Beneficiary) || profile.Beneficiary.IsQueuedForDeletion())
			throw new InvalidOperationException("只有支持独立部署、尚未入树的新实例才能绑定一次有效战斗配置。");

		profile.Bind(this);
		CombatProfile = profile;
		GrantsScore = false;
		GrantsCompanionStar = false;
		if (IsInGroup("enemies")) RemoveFromGroup("enemies");
		// 两类友军都退出敌人身体层。落点检查早于入树，须在这里设置最终的脚底掩码。
		if (profile.SolidReplica)
		{
			CollisionLayer = EnemyReplicaBodyLayer;
			CollisionMask |= ReplicaBodyMask;
			AddToGroup(ReplicaBodyGroup);
		}
		else
		{
			CollisionLayer = 0;
			// 普通友军允许召唤者穿行，保留与玩家同层的 NPC 及其他实例的碰撞。
			AddCollisionExceptionWith(profile.Beneficiary);
		}
		// 普通敌人的双向避让会让近战友军绕开它要靠近的目标，也会改变原敌人的路径。
		// 仅退出本实例的动态避让，保留导航路径、地形与身体碰撞。
		foreach (var child in GetChildren())
			if (child is NavigationAgent2D agent) agent.AvoidanceEnabled = false;
	}

	// 状态与追踪组件统一通过此入口提交速度。普通敌人和控制台友军仍使用原版移动。
	internal void MoveEnemy()
	{
		if (CombatProfile?.SolidReplica == true) MoveReplicaBody();
		else MoveAndSlide();
	}

	/// <summary>终点自动清场只影响尚存活的实例；玩家已击杀/已进入死亡流程的收益保持原样。</summary>
	public override void DefeatForRoomCompletion(bool dropLoot = false, bool grantExperience = false)
	{
		if (CombatProfile != null) return;
		if (IsDeadOrDying || IsDead || IsQueuedForDeletion()) return;
		_scanClosed = true;
		GrantsScore &= grantExperience;
		BeginScriptedDeath(dropLoot);
	}

	// 调试清场同样可能走完整受击和死亡动画，仅关闭这次强制击杀的扫描资格。
	public override void KillForced()
	{
		if (!IsDeadOrDying) _scanClosed = true;
		base.KillForced();
		if (!IsDeadOrDying && !IsQueuedForDeletion()) _scanClosed = false;
	}

	/// <summary>是否具备移动能力：Speed≈0 视为站桩单位（如挑战里 Speed=0 的远程敌人），
	/// Walk/移动组件/攻击收尾都不应进入移动状态。</summary>
	public bool HasLocomotion => Speed > 0.01f;

	private SamplePlayer? _player;
	private bool _scoreGranted;
	private string _debugOverlayText = string.Empty;
	private EnemyStateDebugOverlay? _debugOverlay;
	private EnemyAttackController? _cachedAttackController;
	private readonly HashSet<EnemyAttackTemplate> _damageInterrupts = new();
	public float KeepDistanceCooldownRemaining;
		public float CloseInCooldownRemaining;

	// public SampleEnemy()
	// {
	// 	Speed = 150.0f;
	// 	AttackDamage = 10.0f;
	// 	AttackCooldown = 1.5f;
	// 	MaxHealth = 50;
	// }

	/// <summary>本敌人的**对外伤害系数**（楼层难度）。默认 1；由 <see cref="ApplyStageScaling"/> 按当前层数写入，
	/// 实际乘算发生在受击侧（<see cref="GameActor.TakeDamage"/>）——因为多数敌人的伤害写在攻击特效里，
	/// 不在自己身上，只有统一在受击侧缩放才能覆盖"发射特效型"敌人（printerMachine / guard3 等）。</summary>
	public float OutgoingDamageMultiplier { get; set; } = 1f;

	private bool _stageScaled;

	/// <summary>按楼层缩放本敌人的数值：血量上限 ×血量系数、对外伤害系数。仅调用一次。
	///
	/// 必须在 <c>base._Ready()</c> **之前**调用——基类在 _Ready 开头就把 MaxHealth 抄进
	/// BaseMaxHealth / CurrentHealth，晚了就只改上限不改当前血。
	///
	/// 不缩放 AttackDamage：那是近战/接触伤害的输入，而受击侧还会再乘一次系数，会双倍。
	/// 子类要让某个敌人豁免（例如固定强度的特殊敌人），override 成空即可。</summary>
	protected virtual void ApplyStageScaling()
	{
		if (_stageScaled) return;
		_stageScaled = true;

		var session = StageSession.Current;
		if (session == null) return;   // 独立场景（测试/工具）没有会话 → 一律 ×1

		MaxHealth = Mathf.RoundToInt(MaxHealth * session.EnemyHealthMultiplier);
		OutgoingDamageMultiplier = session.EnemyDamageMultiplier;
	}

	public override void _Ready()
	{
		if (CombatProfile == null) ApplyStageScaling();
		base._Ready();
		if (GetCollisionMaskValue(3)) CollisionMask |= ReplicaBodyMask;
		FlightPassage.SetAllowed(this, AllowFlyOver);
		if (CombatProfile == null && !IsInGroup("enemies"))
		{
			AddToGroup("enemies");
		}

		// Try to find areas if not assigned (they are nested under Sprite2D in the scene)
		if (AttackArea == null)
		{
			AttackArea = GetNodeOrNull<Area2D>("Sprite2D/AttackArea");
			if (AttackArea == null) GD.PrintErr("AttackArea not found at Sprite2D/AttackArea");
		}
		if (DetectionArea == null)
		{
			DetectionArea = GetNodeOrNull<Area2D>("Sprite2D/ControllerDetectionArea");
			if (DetectionArea == null) GD.PrintErr("DetectionArea not found at Sprite2D/ControllerDetectionArea");
		}
		RefreshPlayerReference();
		EnsureDebugOverlay();
		UpdateDebugOverlayText();
		_debugOverlay?.QueueRedraw();
	}

	public override void _Process(double delta)
	{
		base._Process(delta);
		if (KeepDistanceCooldownRemaining > 0f)
				KeepDistanceCooldownRemaining -= (float)delta;
			if (CloseInCooldownRemaining > 0f)
				CloseInCooldownRemaining -= (float)delta;
			if (!EnableStateDebugOverlay) return;

		UpdateDebugOverlayText();
		_debugOverlay?.QueueRedraw();
	}

	/// <summary>覆盖层文本（由 <see cref="EnemyStateDebugOverlay"/> 读取绘制）。</summary>
	public string DebugOverlayText => _debugOverlayText;
#if DEBUG
	// 部件可自行退出清场操作，避免间接跳过本体免伤阶段。
	internal virtual bool AllowsDebugSweep => !IsBoss && !GrantsCompanionStar;
	internal virtual bool AllowsDebugQuarter => IsBoss || GrantsCompanionStar;

	internal void ShowTestState(bool show)
	{
		EnableStateDebugOverlay = show;
		EnsureDebugOverlay();
		if (_debugOverlay != null) _debugOverlay.Visible = show;
	}
#endif

	/// <summary>创建调试覆盖层节点：独立 z（ZAsRelative = false）——覆盖层不能被敌人自己的 z_index 决定可见性。</summary>
	private void EnsureDebugOverlay()
	{
		if (!EnableStateDebugOverlay || _debugOverlay != null) return;

		_debugOverlay = new EnemyStateDebugOverlay
		{
			Name = "StateDebugOverlay",
			ZAsRelative = false,
			ZIndex = DebugOverlayZIndex,
			Enemy = this,
		};
		AddChild(_debugOverlay);
	}

	public SamplePlayer? PlayerTarget => _player;

	// 仅改变行动目标。玩家的伤害、积分和房间所有权保持独立。
	[Export] public bool AllowDistraction { get; set; }
	private object? _attentionOwner;
	private Node2D? _attentionTarget;
	private Area2D? _attentionArea;
	public bool CanBeDistracted => CombatProfile == null && AllowDistraction && !IsBoss && !GrantsCompanionStar;
	public bool Distracted => CanBeDistracted && IsInstanceValid(_attentionTarget)
		&& _attentionTarget!.IsInsideTree() && !_attentionTarget.IsQueuedForDeletion()
		&& IsInstanceValid(_attentionArea) && _attentionArea!.IsInsideTree() && !_attentionArea.IsQueuedForDeletion();
	public Node2D? CombatTarget => CombatProfile is { } profile
		? profile.ResolveTarget(this)
		: Distracted ? _attentionTarget : _player;
	public Vector2 AimPosition => CombatTarget?.GlobalPosition ?? GlobalPosition;
	public bool TargetOverlaps(Area2D area)
	{
		if (CombatProfile != null)
		{
			// 原检测区的掩码可能仅覆盖玩家身体。直接比较已授权目标的世界形状，
			// 无需扩大监测层，也不会把另一个进入同一区域的实例当作当前目标。
			if (CombatTarget is not GameActor target || !IsInstanceValid(area) || !area.IsInsideTree()
				|| area.IsQueuedForDeletion() || area.GetWorld2D() != target.GetWorld2D()) return false;
			if (ShapesOverlap(area, target)) return true;
			return target.CombatHitArea is { } hitArea && IsInstanceValid(hitArea) && hitArea.IsInsideTree()
				&& target.IsAncestorOf(hitArea) && !hitArea.IsQueuedForDeletion() && ShapesOverlap(area, hitArea);
		}
		return Distracted
			? area.OverlapsArea(_attentionArea!) || ShapesOverlap(area, _attentionArea!)
			: _player != null && (area.OverlapsBody(_player) || _player.IsHitByArea(area));
	}

	internal bool TargetBodyOverlaps(Area2D area) => CombatProfile != null || Distracted
		? TargetOverlaps(area) : _player != null && area.OverlapsBody(_player);

	// 选招检测区通常只检测玩家身体层。同伴没有实体碰撞，按受击区的实际形状判断。
	internal bool TouchingDistraction => Distracted && ShapesOverlap(this, _attentionArea!);

	private static bool ShapesOverlap(CollisionObject2D a, CollisionObject2D b)
	{
		foreach (uint left in a.GetShapeOwners())
		foreach (uint right in b.GetShapeOwners())
		{
			if (a.IsShapeOwnerDisabled(left) || b.IsShapeOwnerDisabled(right)) continue;
			var x = a.GlobalTransform * a.ShapeOwnerGetTransform(left);
			var y = b.GlobalTransform * b.ShapeOwnerGetTransform(right);
			for (int i = 0; i < a.ShapeOwnerGetShapeCount(left); i++)
			for (int j = 0; j < b.ShapeOwnerGetShapeCount(right); j++)
				if (a.ShapeOwnerGetShape(left, i).Collide(x, b.ShapeOwnerGetShape(right, j), y)) return true;
		}
		return false;
	}

	internal bool TryDistract(object owner, Node2D target, Area2D area)
	{
		RefreshPlayerReference();
		if (!CanBeDistracted || Distracted || IsDeadOrDying || _player == null || !target.IsAncestorOf(area)) return false;
		_attentionOwner = owner;
		_attentionTarget = target;
		_attentionArea = area;
		return true;
	}

	internal void ReleaseDistraction(object owner)
	{
		if (!ReferenceEquals(owner, _attentionOwner)) return;
		_attentionOwner = null;
		_attentionTarget = null;
		_attentionArea = null;
	}

	/// <summary>
	/// 检查玩家是否在检测范围内。使用 DetectionArea 碰撞检测。
	/// 子类可重写以整体关闭追踪（返回 false 即"看不见玩家"：追击、选招、攻击状态的进出都会随之停摆）。
	/// </summary>
	public virtual bool IsPlayerWithinDetectionRange()
	{
		if (CombatProfile != null) return DetectionArea != null && TargetOverlaps(DetectionArea);
		RefreshPlayerReference();
		if (_player == null || DetectionArea == null) return false;
		return Distracted || DetectionArea.OverlapsBody(_player);
	}

	/// <summary>
	/// 检查玩家是否在攻击范围内。使用 AttackArea 碰撞检测。
	/// </summary>
	public bool IsPlayerInAttackRange()
	{
		if (CombatProfile != null) return AttackArea != null && TargetOverlaps(AttackArea);
		RefreshPlayerReference();
		if (_player == null || AttackArea == null) return false;
		return Distracted ? TargetOverlaps(AttackArea) : _player.IsHitByArea(AttackArea);
	}

	public bool IsPlayerWithinStoppingRange()
	{
		if (CombatProfile == null) RefreshPlayerReference();
		if (CombatTarget == null || AttackArea == null) return false;

		float stopDist = 48f;
		var shapeNode = AttackArea.GetNodeOrNull<CollisionShape2D>("CollisionShape2D");
		if (shapeNode?.Shape != null)
		{
			var rect = shapeNode.Shape.GetRect();
			stopDist = Mathf.Max(rect.Size.X, rect.Size.Y);
		}

		return GlobalPosition.DistanceSquaredTo(AimPosition) <= stopDist * stopDist;
	}

	/// <summary>
	/// 检查玩家是否正在攻击（处于 Attack 状态）。
	/// </summary>
	public bool IsPlayerAttacking()
	{
		if (CombatProfile != null)
			return CombatTarget is GameActor target && target.StateMachine?.CurrentState?.Name == "Attack";
		RefreshPlayerReference();
		return _player?.StateMachine?.CurrentState?.Name == "Attack";
	}

	/// <summary>
	/// 检查本敌人是否在玩家的攻击范围内（基于固定距离检测，不依赖玩家AttackArea碰撞体）。
	/// </summary>
	public bool IsEnemyInPlayerAttackRange()
	{
		if (CombatProfile != null)
			return CombatTarget is { } target && GlobalPosition.DistanceTo(target.GlobalPosition) <= AttackRangeCheckDistance;
		RefreshPlayerReference();
		if (_player == null) return false;

		float distanceToPlayer = GlobalPosition.DistanceTo(_player.GlobalPosition);
		return distanceToPlayer <= AttackRangeCheckDistance;
	}

	/// <summary>自身受击判定区（玩家攻击命中通道同一节点；懒解析缓存）。</summary>
	private Area2D? _selfHitArea;

	public Area2D? GetSelfHitArea()
	{
		if (_selfHitArea != null && GodotObject.IsInstanceValid(_selfHitArea))
			return _selfHitArea;

		_selfHitArea = GetNodeOrNull<Area2D>("Sprite2D/HitArea")
			?? GetNodeOrNull<Area2D>("Sprite2D/HitAreaMover/HitArea");
		_selfHitArea ??= FindChild("HitArea", recursive: true, owned: false) as Area2D;
		return _selfHitArea;
	}

	/// <summary>
	/// 本敌人体是否位于玩家当前攻击判定区（解析自当前武器的 AttackArea）几何内——
	/// 与玩家命中判定同一通道（OverlapsArea）,矩形/胶囊/圆/旋转均由物理引擎处理,
	/// 不受固定距离(AttackRangeCheckDistance)误差影响。玩家无法解析攻击区时返回 false。
	/// </summary>
	public bool IsInsidePlayerAttackArea()
	{
		if (CombatProfile != null)
			return CombatTarget is SampleEnemy { AttackArea: { } attack } && IsInstanceValid(attack)
				&& attack.IsInsideTree() && ShapesOverlap(attack, GetSelfHitArea() as CollisionObject2D ?? this);
		RefreshPlayerReference();
		if (_player == null) return false;

		var attackArea = _player.ResolveAttackAreaForHitDetection();
		var myHitArea = GetSelfHitArea();
		if (attackArea == null || myHitArea == null) return false;

		return attackArea.OverlapsArea(myHitArea);
	}

	/// <summary>贴脸重叠时锁定的目标边(GetApproachTarget 用):重叠期保持同侧,防玩家微动引发逐帧换边/翻转抖动。
	/// 离开重叠区(|dx|≥1)时按相对位置重算并刷新锁。</summary>
	private float _approachSideSign;

	public Vector2 GetApproachTarget()
	{
		if (CombatProfile == null) RefreshPlayerReference();
		var target = CombatTarget;
		if (target == null) return GlobalPosition;

		float dx = GlobalPosition.X - target.GlobalPosition.X;
		float sideSign;
		if (Mathf.Abs(dx) >= 1f)
		{
			sideSign = dx > 0 ? 1f : -1f;
			_approachSideSign = sideSign; // 非重叠:直接由相对位置决定并刷新锁定边
		}
		else
		{
			// 水平重叠:沿用上次锁定边(首次无锁定时按当前朝向侧)
			if (_approachSideSign == 0f)
				_approachSideSign = FacingRight ? 1f : -1f;
			sideSign = _approachSideSign;
		}

		float offset = CombatProfile != null && target is GameActor actor
			? GetTargetEdgeDistance(actor, sideSign) : GetHitAreaHalfWidth();
		return target.GlobalPosition + new Vector2(offset * sideSign, 0);
	}

	// 友军会靠近不同体型的敌人。取靠近出手者那一侧的世界边界，包含父级缩放、翻转及偏移。
	private static float GetTargetEdgeDistance(GameActor target, float sideSign)
	{
		var collider = (CollisionObject2D?)target.CombatHitArea ?? target;
		float distance = 0;
		foreach (uint owner in collider.GetShapeOwners())
		{
			if (collider.IsShapeOwnerDisabled(owner)) continue;
			var transform = collider.GlobalTransform * collider.ShapeOwnerGetTransform(owner);
			for (int i = 0; i < collider.ShapeOwnerGetShapeCount(owner); i++)
			{
				var bounds = transform * collider.ShapeOwnerGetShape(owner, i).GetRect();
				float edge = sideSign > 0 ? bounds.End.X : bounds.Position.X;
				distance = Mathf.Max(distance, (edge - target.GlobalPosition.X) * sideSign);
			}
		}
		return distance;
	}

	private float GetHitAreaHalfWidth()
	{
		var hitArea = Distracted ? _attentionArea : _player?.HitArea;
		if (hitArea == null) return 300f;
		var shapeNode = hitArea.GetNodeOrNull<CollisionShape2D>("CollisionShape2D");
		if (shapeNode?.Shape == null) return 300f;
		return shapeNode.Shape switch
		{
			CircleShape2D circle => circle.Radius * Mathf.Abs(shapeNode.Scale.X),
			RectangleShape2D rect => rect.Size.X * 0.5f * Mathf.Abs(shapeNode.Scale.X),
			_ => 300f
		};
	}


	public Vector2 GetDirectionToPlayer()
	{
		if (CombatProfile == null) RefreshPlayerReference();
		Vector2 direction = (AimPosition - GlobalPosition);
		return direction == Vector2.Zero ? Vector2.Zero : direction.Normalized();
	}

	/// <summary>
	/// 判断敌人是否可以进入 Attack 状态。
	/// 优先委托给 AttackController.CanStart()，不存在时回退到 IsPlayerInAttackRange()。
	/// 子类可重写此方法实现自定义条件。
	/// </summary>
	public virtual bool CanStartAttack()
	{
		// 优先委托给 AttackController（它通过 EnemyAttackTemplate._cooldownTimer 管理自己的 CD）
		if (_cachedAttackController == null || !IsInstanceValid(_cachedAttackController))
		{
			var attackState = StateMachine?.GetNodeOrNull("Attack");
			_cachedAttackController = attackState?.GetNodeOrNull<EnemyAttackController>("AttackController");
		}

		if (_cachedAttackController != null && IsInstanceValid(_cachedAttackController))
			return _cachedAttackController.CanStart();

		// 回退：无 AttackController 时使用 AttackTimer 和近战范围检测
		if (AttackTimer > 0) return false;
		return IsPlayerInAttackRange();
	}

	// 只跟踪本实例正在运行且开启受伤打断的模板，兼容独立攻击和控制器下的子攻击。
	internal void RegisterDamageInterrupt(EnemyAttackTemplate attack) => _damageInterrupts.Add(attack);
	internal void UnregisterDamageInterrupt(EnemyAttackTemplate attack) => _damageInterrupts.Remove(attack);

	/// <summary>查询当前招式是否允许该来源的伤害打断。是否造成伤害由实际命中结算决定。</summary>
	public bool CanInterruptWith(DamageSource source) => FindInterruptibleAttack(source) != null;

	private EnemyAttackTemplate? FindInterruptibleAttack(DamageSource source)
	{
		foreach (var attack in _damageInterrupts)
			if (IsInstanceValid(attack) && !attack.IsQueuedForDeletion() && attack.CanInterruptWith(this, source))
				return attack;
		return null;
	}

	protected override bool TryInterruptAttack(GameActor attacker, DamageSource source)
	{
		var attack = FindInterruptibleAttack(source);
		if (attack == null) return false;
		attack.InterruptByDamage(attacker);
		return true;
	}

	/// <summary>该敌人当前是否正在执行指定攻击（攻击控制器当前子攻击匹配；无控制器返回 false）。</summary>
	public bool IsAttackRunning(string attackName)
	{
		if (_cachedAttackController == null || !IsInstanceValid(_cachedAttackController))
		{
			var attackState = StateMachine?.GetNodeOrNull("Attack");
			_cachedAttackController = attackState?.GetNodeOrNull<EnemyAttackController>("AttackController");
		}

		return _cachedAttackController != null
			&& IsInstanceValid(_cachedAttackController)
			&& _cachedAttackController.IsAttackRunning(attackName);
	}

	public void PerformAttack(TargetableFactions targetableFactions = TargetableFactions.Player | TargetableFactions.WorldItem)
	{
		PerformAttack(AttackArea, targetableFactions);
	}

	/// <summary>在指定区域结算攻击伤害（区域由攻击模板按 DamageAreaPath / AttackAreaPath 解析后传入）。
	/// area 为空时不结算——不静默回退根节点 AttackArea，避免"所见非所伤"。</summary>
	public void PerformAttack(Area2D? area, TargetableFactions targetableFactions = TargetableFactions.Player | TargetableFactions.WorldItem,
		float passThroughStunSeconds = 0f, System.Func<Area2D, PassThroughImpact?>? passThroughImpact = null)
	{
		//AttackTimer = AttackCooldown;
		GameLogger.Info(nameof(SampleEnemy), "Enemy PerformAttack");
		if (CombatProfile != null)
		{
			if (area == null || AttackContext.Capture(this) is not { } context) return;
			foreach (var target in context.TargetsInArea(area))
				context.TryDamage(target, AttackDamage, area.GlobalPosition, Kuros.Core.Events.DamageSource.MeleeContact);
			return;
		}

		RefreshPlayerReference();
		if (area == null) return;
		DamageDispatcher.DealDamageFromArea(area, AttackDamage, this, targetableFactions,
			passThroughStunSeconds: passThroughStunSeconds, passThroughImpact: passThroughImpact);

	}

	// 部署由技能管理存续，不按敌人生命值结算。仍允许自身的转身冻结等角色效果。
	public override bool CanBeAffected(Kuros.Core.Effects.ActorEffect? effect)
		=> (CombatProfile == null || effect != null) && base.CanBeAffected(effect);

	public override bool TakeDamage(int damage, Vector2? attackOrigin = null, GameActor? attacker = null, Kuros.Core.Events.DamageSource damageSource = Kuros.Core.Events.DamageSource.DirectAttack, bool bypassMergeWindow = false)
	{
		if (CombatProfile != null) return false;
		bool dealt = base.TakeDamage(damage, attackOrigin, attacker, damageSource, bypassMergeWindow);
		// If we want to play hit animation manually since base FSM logic might not cover enemy without state machine
		if (_animationPlayer != null)
		{
			 _animationPlayer.Play("animations/hit");
		}
		return dealt;
	}

	protected override void Die()
	{
		if (!IsDeadOrDying && GrantsCompanionStar && GrantsScore && DefeatedByPlayer)
			Kuros.Managers.SaveManager.Instance?.ActiveRun?.RecordEliteDefeat();
		GameLogger.Info(nameof(SampleEnemy), "Enemy died!");
		base.Die();
	}

	private bool _fallDeath;
	private Vector2? _fallLootPosition;

	/// <summary>死亡已经开始的尸体仅重定向掉落位置，保留既有死亡结算与去重。</summary>
	public void ConfigureCorpseFallLoot(Vector2? lootPosition)
	{
		_fallDeath = true;
		_fallLootPosition = lootPosition;
	}

	/// <summary>由 EnemyFallController 在接管后调用；无安全掉落点时不在深坑内生成掉落物。</summary>
	public void FinalizeFallDeath(Vector2? lootPosition)
	{
		if (IsDeadOrDying || IsDead) return;
		if (CombatProfile != null)
		{
			QueueFree();
			return;
		}
		_fallDeath = true;
		_fallLootPosition = lootPosition;
		FinalizeEnvironmentalFallDeath();
	}

	protected override void HandleLootDrops()
	{
		if (CombatProfile != null) return;
		if (!_fallDeath) { base.HandleLootDrops(); return; }
		if (!_fallLootPosition.HasValue) return;
		Vector2 position = GlobalPosition;
		try
		{
			GlobalPosition = _fallLootPosition.Value;
			base.HandleLootDrops();
		}
		finally { GlobalPosition = position; }
	}

		protected override void OnDeathFinalized()
		{
			RefreshPlayerReference();
			if (GrantsScore && !_scoreGranted && _player != null)
			{
				_player.AddScore(ScoreValue);
				_scoreGranted = true;
			}

			base.OnDeathFinalized();
		}
	private void RefreshPlayerReference()
	{
		if (CombatProfile is { } profile)
		{
			_player = IsInstanceValid(profile.Beneficiary) ? profile.Beneficiary as SamplePlayer : null;
			return;
		}
		if (_player != null && IsInstanceValid(_player)) return;
		_player = GetTree().GetFirstNodeInGroup("player") as SamplePlayer;
		if (_player == null)
		{
			_player = GetTree().Root.FindChild("Player", true, false) as SamplePlayer;
		}
	}

	protected virtual float GetFrozenRemainingTime()
	{
		if (StateMachine?.CurrentState is EnemyFrozenState frozenState)
			return frozenState.GetRemainingTime();
		return 0f;
	}

	private void UpdateDebugOverlayText()
	{
		string stateName = StateMachine?.CurrentState?.Name ?? "None";
		var lines = new System.Collections.Generic.List<string>();

		// 行1：状态 + HP
		string statusLine = $"{Name} | State: {stateName} | HP: {CurrentHealth}/{MaxHealth}";
		if (stateName == "Frozen")
		{
			float remainingTime = GetFrozenRemainingTime();
			if (remainingTime > 0f)
				statusLine += $" | Frozen: {remainingTime:F2}s";
		}
		lines.Add(statusLine);

		if (_cachedAttackController == null || !IsInstanceValid(_cachedAttackController))
		{
			var attackState = StateMachine?.GetNodeOrNull("Attack");
			_cachedAttackController = attackState?.GetNodeOrNull<EnemyAttackController>("AttackController");
		}
		if (_cachedAttackController != null && IsInstanceValid(_cachedAttackController))
		{
			// 行2：当前攻击 + 冷却
			string attackInfo = "";
			if (stateName == "Attack")
			{
				string currentAttackName = GetCurrentAttackName();
				if (!string.IsNullOrEmpty(currentAttackName))
					attackInfo = $" | Attack: {currentAttackName}";
			}
			var (cdRemaining, cdDuration, cdName) = _cachedAttackController.GetShortestCooldownInfo();
			string cooldownInfo = "";
			if (cdRemaining > 0f)
			{
				string nameHint = string.IsNullOrEmpty(cdName) ? "" : $"({cdName})";
				cooldownInfo = $" | SkillCD: {cdRemaining:F2}s/{cdDuration:F1}s {nameHint}";
			}
			lines.Add($"Attack:{attackInfo}{cooldownInfo}");
			lines.Add($"InterAttackDelay: {_cachedAttackController.MinInterAttackDelay:F2}s "
				+ $"remaining={_cachedAttackController.InterAttackDelayRemaining:F2}s");

			// 行3：排队攻击等待超时（queued 攻击名 / 已计时间 / 是否可启动）
			if (_cachedAttackController.QueuedAttackTimeout > 0f && !string.IsNullOrEmpty(_cachedAttackController.QueuedAttackName))
			{
				lines.Add($"Queued: {_cachedAttackController.QueuedAttackName} "
					+ $"wait={_cachedAttackController.QueuedElapsed:F1}s/timeout={_cachedAttackController.QueuedAttackTimeout:F1}s "
					+ $"canStart={_cachedAttackController.QueuedCanStart}");
			}

			// 行4：各攻击当前权重
			var weights = _cachedAttackController.GetAttackWeights();
			if (weights.Count > 0)
			{
				var parts = new System.Collections.Generic.List<string>();
				foreach (var kvp in weights)
					parts.Add($"{kvp.Key}={kvp.Value:F0}");
				lines.Add($"Weights: {string.Join(" ", parts)}");
			}
		}

		_debugOverlayText = string.Join("\n", lines);
	}

	private string GetCurrentAttackName()
	{
		// 尝试从缓存获取 AttackController
		if (_cachedAttackController != null && IsInstanceValid(_cachedAttackController))
		{
			// 通过反射获取 CurrentAttackName 属性
			var property = _cachedAttackController.GetType().GetProperty("CurrentAttackName");
			if (property != null)
			{
				var value = property.GetValue(_cachedAttackController);
				return value?.ToString() ?? string.Empty;
			}
		}

		// 尝试从 StateMachine/Attack/AttackController 获取
		if (StateMachine == null) return string.Empty;

		var attackState = StateMachine.GetNodeOrNull("Attack");
		if (attackState == null) return string.Empty;

		_cachedAttackController = attackState.GetNodeOrNull<EnemyAttackController>("AttackController");
		if (_cachedAttackController != null)
		{
			// 通过反射获取 CurrentAttackName 属性
			var property = _cachedAttackController.GetType().GetProperty("CurrentAttackName");
			if (property != null)
			{
				var value = property.GetValue(_cachedAttackController);
				return value?.ToString() ?? string.Empty;
			}
		}

		return string.Empty;
	}
}
