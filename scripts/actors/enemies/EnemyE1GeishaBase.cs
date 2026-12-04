using System.Collections.Generic;
using Godot;
using Kuros.Core;
using Kuros.Core.Effects;
using Kuros.Core.Events;

namespace Kuros.Actors.Enemies;

public enum GeishaForm
{
	Human,
	Spider,
}

/// <summary>
/// Geisha 系双形态敌人（人 / 蜘蛛）的共用根逻辑；具体变体（A/B…）继承本类，
/// 差异走场景配置（骨架、动画、攻击节点、数值）。
/// - 人形态：idle / walk / hit / stun，不主动出招（CanStartAttack 门控）；
/// - 触发：玩家进入 TransformArea，或本体实际受到伤害（所有扣血效果最终都走 TakeDamage）；
/// - 过渡：进入 Transform 状态播 trans，锁移动/出招、超甲；结束后切换为蜘蛛形态
///   （同时切换 Shadow 缩放与 HitArea / 本体碰撞的蜘蛛形状）；
/// - 人形态致死伤害按正常死亡处理（death 共用），不触发变形；
/// - 变形期间预留：受伤倍率（高额减伤）与累计受击阈值 → 提前结束变形并进入 stun_trans。
/// </summary>
public partial class EnemyE1GeishaBase : SampleEnemy
{
	[ExportGroup("Transform")]
	/// <summary>变形触发范围（Area2D，mask 需包含玩家所在层）。留空 = 只能靠受击/攻击范围触发。</summary>
	[Export] public NodePath TransformAreaPath { get; set; } = new("Sprite2D/TransformArea");
	/// <summary>人形态下提前触发变形的"攻击相关范围"：玩家进入任意一个即变形，
	/// 无需进入 TransformArea（避免停在普攻判定范围内却既不能攻击也不能变形）。
	/// **只放真正的攻击判定范围**（默认普攻盒 AttackArea）；ControllerDetectionArea /
	/// AttackDetectionArea 这类检测/攻击触发大区不参与，避免千里之外就变形。</summary>
	[Export] public Godot.Collections.Array<NodePath> AggroAreaPaths { get; set; } = new()
	{
		new("Sprite2D/AttackArea"),
	};
	/// <summary>变形过渡状态节点名。</summary>
	[Export] public string TransformStateName { get; set; } = "Transform";
	/// <summary>变形期间的受伤倍率（高额减伤的接缝；1 = 不减免，0.2 = 只吃 20%）。</summary>
	[Export(PropertyHint.Range, "0,1,0.01")] public float TransformDamageMultiplier { get; set; } = 1f;
	/// <summary>变形期间累计受到多少伤害后提前结束并进入 Frozen（stun_trans）；0 = 关闭。</summary>
	[Export(PropertyHint.Range, "0,1000,1")] public int TransformStunDamageThreshold { get; set; }
	/// <summary>蜘蛛形态移动速度 = 人形基础速度 × 本倍率。</summary>
	[Export(PropertyHint.Range, "0.1,5,0.05")] public float SpiderSpeedMultiplier { get; set; } = 1.5f;

	[ExportGroup("Form Presence")]
	/// <summary>蜘蛛形态的 Shadow 缩放（人形沿用场景初始值，变形完成时切换）。</summary>
	[Export] public Vector2 SpiderShadowScale { get; set; } = new(14f, 4f);

	[ExportGroup("DashBack")]
	/// <summary>后撤判定区（蜘蛛形态、玩家处于该 Area2D 内、冷却就绪且处于 Idle/Walk 时触发）。
	/// 每帧轮询：玩家一直站在圈内时，冷却结束的那一帧也会立刻再次触发。</summary>
	[Export] public NodePath DashBackAreaPath { get; set; } = new("Sprite2D/DashBackArea");
	[Export] public string DashBackStateName { get; set; } = "DashBack";
	[Export(PropertyHint.Range, "0,20,0.1")] public float DashBackCooldownSeconds { get; set; } = 3f;

	/// <summary>当前形态。</summary>
	public GeishaForm CurrentForm { get; private set; } = GeishaForm.Human;
	/// <summary>是否正在播放人 → 蜘蛛的变形过渡。</summary>
	public bool IsTransforming { get; private set; }
	/// <summary>变形期间累计受击达到阈值（由 Transform 状态消费 → Frozen）。</summary>
	public bool TransformStunRequested { get; private set; }
	/// <summary>技能隐身期间：拒绝一切伤害/效果（由闪现突刺在蓄力结束~Active 前设置）。</summary>
	public bool IsStealthed { get; private set; }

	private Area2D? _transformArea;
	private readonly List<Area2D> _aggroAreas = new();
	private Area2D? _dashBackArea;
	private int _transformDamageTaken;
	private float _humanSpeed;
	private float _dashBackCooldown;
	private Sprite2D? _shadow;
	private CollisionShape2D? _humanBodyShape;
	private CollisionShape2D? _spiderBodyShape;
	private CollisionShape2D? _humanHitShape;
	private CollisionShape2D? _spiderHitShape;

	public void SetStealthed(bool stealthed) => IsStealthed = stealthed;

	public override bool CanBeAffected(ActorEffect? effect)
		=> !IsStealthed && base.CanBeAffected(effect);

	public override void _Ready()
	{
		base._Ready();
		_humanSpeed = Speed;

		if (!TransformAreaPath.IsEmpty)
		{
			_transformArea = GetNodeOrNull<Area2D>(TransformAreaPath);
			if (_transformArea == null)
				GD.PushWarning($"[{nameof(EnemyE1GeishaBase)}] {Name}: 未找到 TransformArea（{TransformAreaPath}），只会在受击/攻击范围触发时变形");
		}

		foreach (var path in AggroAreaPaths)
		{
			if (path == null || path.IsEmpty) continue;
			var area = GetNodeOrNull<Area2D>(path);
			if (area != null) _aggroAreas.Add(area);
			else GD.PushWarning($"[{nameof(EnemyE1GeishaBase)}] {Name}: 未找到攻击范围 {path}，该范围不会触发变形");
		}

		if (!DashBackAreaPath.IsEmpty)
		{
			_dashBackArea = GetNodeOrNull<Area2D>(DashBackAreaPath);
			if (_dashBackArea == null)
				GD.PushWarning($"[{nameof(EnemyE1GeishaBase)}] {Name}: 未找到 DashBackArea（{DashBackAreaPath}），后撤不会触发");
		}

		// 人形形状沿用默认名，蜘蛛形状单独命名；切换在 EnterSpiderForm。
		_shadow = GetNodeOrNull<Sprite2D>("Shadow");
		_humanBodyShape = GetNodeOrNull<CollisionShape2D>("CollisionShape2D");
		_spiderBodyShape = GetNodeOrNull<CollisionShape2D>("SpiderBodyShape");
		_humanHitShape = GetNodeOrNull<CollisionShape2D>("Sprite2D/HitArea/CollisionShape2D");
		_spiderHitShape = GetNodeOrNull<CollisionShape2D>("Sprite2D/HitArea/SpiderHitShape");
		if (_spiderBodyShape == null || _spiderHitShape == null)
			GD.PushWarning($"[{nameof(EnemyE1GeishaBase)}] {Name}: 缺少蜘蛛形态形状（SpiderBodyShape / Sprite2D/HitArea/SpiderHitShape），变形后判定保持人形尺寸");
	}

	public override void _PhysicsProcess(double delta)
	{
		base._PhysicsProcess(delta);
		if (IsDeadOrDying || IsDead) return;

		if (_dashBackCooldown > 0f)
			_dashBackCooldown -= (float)delta;

		if (CurrentForm == GeishaForm.Human)
		{
			if (IsTransforming) return;
			// 刷新 PlayerTarget（远处/空闲时其他系统可能还没查过玩家）
			IsPlayerWithinDetectionRange();
			var player = PlayerTarget;
			if (player == null || !IsInstanceValid(player)) return;
			if (IsPlayerInTransformOrAggroRange(player))
				RequestTransform();
			return;
		}

		if (!IsTransforming)
			TryDashBack();
	}

	/// <summary>人形态变形触发：玩家在 TransformArea 内，或落在任意"普攻判定范围"（AggroAreaPaths）内。
	/// 攻击范围判定同时兼容体命中（OverlapsBody）与受击盒（IsHitByArea）。</summary>
	private bool IsPlayerInTransformOrAggroRange(SamplePlayer player)
	{
		if (_transformArea != null && IsInstanceValid(_transformArea) && _transformArea.OverlapsBody(player))
			return true;

		foreach (var area in _aggroAreas)
		{
			if (area == null || !IsInstanceValid(area)) continue;
			if (area.OverlapsBody(player) || player.IsHitByArea(area))
				return true;
		}
		return false;
	}

	/// <summary>蜘蛛形态：玩家处于 DashBackArea 内、冷却就绪且处于 Idle/Walk → 进入 DashBack。
	/// 每帧轮询而不是只认进入事件：CD 归零时若玩家仍在圈内会立刻再次判定；
	/// CD 结束时机若正处在攻击/受击等状态，则等回到 Idle/Walk 后再触发（只要玩家还在圈内）。</summary>
	private void TryDashBack()
	{
		if (_dashBackArea == null || _dashBackCooldown > 0f) return;

		IsPlayerWithinDetectionRange();
		var player = PlayerTarget;
		if (player == null || !IsInstanceValid(player) || !_dashBackArea.OverlapsBody(player)) return;

		string state = StateMachine?.CurrentState?.Name ?? string.Empty;
		if (state is not ("Idle" or "Walk")) return;
		if (StateMachine?.HasState(DashBackStateName) != true || !StateMachine.ChangeState(DashBackStateName)) return;
		_dashBackCooldown = Mathf.Max(DashBackCooldownSeconds, 0f);
	}

	public override bool TakeDamage(int damage, Vector2? attackOrigin = null, GameActor? attacker = null,
		DamageSource damageSource = DamageSource.DirectAttack, bool bypassMergeWindow = false)
	{
		// 变形期间的高额减伤（预留逻辑，默认 1 = 不减免）
		if (IsTransforming && TransformDamageMultiplier < 1f)
			damage = Mathf.Max(1, Mathf.RoundToInt(damage * Mathf.Max(TransformDamageMultiplier, 0f)));

		bool dealt = base.TakeDamage(damage, attackOrigin, attacker, damageSource, bypassMergeWindow);
		if (!dealt || IsDeadOrDying || IsDead) return dealt;   // 致死伤害：按正常死亡处理

		if (IsTransforming)
		{
			// 变形期间受到一定伤害 → 提前结束变形并转 stun_trans（预留逻辑）
			_transformDamageTaken += damage;
			if (TransformStunDamageThreshold > 0 && _transformDamageTaken >= TransformStunDamageThreshold)
				TransformStunRequested = true;
			return dealt;
		}

		if (CurrentForm == GeishaForm.Human)
			RequestTransform();
		return dealt;
	}

	/// <summary>人形态不参与攻击选招；蜘蛛形态（且不在变形中）恢复正常攻击判断。</summary>
	public override bool CanStartAttack()
		=> CurrentForm == GeishaForm.Spider && !IsTransforming && base.CanStartAttack();

	/// <summary>请求人 → 蜘蛛变形（幂等）。缺少/拒绝 Transform 状态时直接完成形态切换，避免卡死。</summary>
	public void RequestTransform()
	{
		if (CurrentForm != GeishaForm.Human || IsTransforming || IsDeadOrDying || IsDead) return;

		IsTransforming = true;
		TransformStunRequested = false;
		_transformDamageTaken = 0;

		var machine = StateMachine;
		if (machine == null || !machine.HasState(TransformStateName) || !machine.ChangeState(TransformStateName))
			EnterSpiderForm();
	}

	/// <summary>由 Transform 状态在过渡结束时调用；幂等。</summary>
	public void EnterSpiderForm()
	{
		IsTransforming = false;
		_transformDamageTaken = 0;
		if (CurrentForm == GeishaForm.Spider) return;
		CurrentForm = GeishaForm.Spider;
		Speed = _humanSpeed * Mathf.Max(SpiderSpeedMultiplier, 0.1f);
		ApplySpiderPresence();
	}

	/// <summary>变形完成时切换 Shadow 尺寸与两套碰撞形状。
	/// 形状切换发生在物理帧内，必须 SetDeferred 避免 "flushing queries" 报错。</summary>
	private void ApplySpiderPresence()
	{
		if (_shadow != null && IsInstanceValid(_shadow) && SpiderShadowScale.X > 0f && SpiderShadowScale.Y > 0f)
			_shadow.Scale = SpiderShadowScale;

		SetShapeEnabled(_humanBodyShape, false);
		SetShapeEnabled(_spiderBodyShape, true);
		SetShapeEnabled(_humanHitShape, false);
		SetShapeEnabled(_spiderHitShape, true);
	}

	private static void SetShapeEnabled(CollisionShape2D? shape, bool enabled)
	{
		if (shape == null || !IsInstanceValid(shape)) return;
		if (shape.Disabled != !enabled)
			shape.SetDeferred(CollisionShape2D.PropertyName.Disabled, !enabled);
	}
}
