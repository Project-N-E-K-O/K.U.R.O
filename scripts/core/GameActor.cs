using Godot;
using System;
using System.Collections.Generic;
using Kuros.Systems.FSM;
using Kuros.Systems.Loot;
using Kuros.Core.Effects;
using Kuros.Utils;
using Kuros.Core.Stats;
using Kuros.Core.Events;

namespace Kuros.Core
{
	[GlobalClass]
	public partial class GameActor : CharacterBody2D
	{
		// 分开脚底层，让同点复用的玩家残影仍可互穿，同时挡住敌人投影。两层都不用于伤害或索敌。
		internal const uint EnemyReplicaBodyLayer = 1u << 24;
		internal const uint ReplicaBodyMask = (1u << 23) | EnemyReplicaBodyLayer;

		// 两类投影只接受自己的移动。零速时跳过引擎的重叠恢复，防止被持续顶着挪动。
		protected void MoveReplicaBody()
		{
			if (Velocity.IsZeroApprox()) return;
			// 瞬移或形态变化导致脚底已交叠时，只允许按自身速度向外或沿边脱离。
			var overlap = MoveAndCollide(Vector2.Zero, true, .001f, true);
			if (overlap?.GetCollider() is not GameActor intruder)
			{
				MoveAndSlide();
				return;
			}
			var normal = overlap.GetNormal();
			if (Velocity.Dot(normal) < 0) Velocity = Velocity.Slide(normal);
			if (Velocity.IsZeroApprox()) return;
			AddCollisionExceptionWith(intruder);
			try { MoveAndSlide(); }
			finally { RemoveCollisionExceptionWith(intruder); }
		}

		public event Action<int, int>? HealthChanged;
		/// <summary>
		/// 实际受到伤害后触发（已扣血）。参数为实际伤害值。
		/// </summary>
		public event Action<int>? DamageTaken;
		/// <summary>
		/// 完整伤害信息（实例级、无条件广播）：伤害值 + 伤害类型 + 攻击者（可为 null）。
		/// 供按目标订阅的伤害检测系统使用（如受伤打断的伤害类型过滤）——无 attacker 门控，环境伤害同样触发。
		/// </summary>
		public event Action<int, Events.DamageSource, GameActor?>? DamageTakenDetailed;
		/// <summary>出手者的命中通知。通过格挡与免疫后立即发出，不等待目标的合并扣血窗口。</summary>
		internal event Action<GameActor, Events.DamageSource>? AttackAccepted;
		/// <summary>
		/// 任意 GameActor 受到伤害时触发的全局静态事件。
		/// 参数：victim（受击方）, attacker（攻击方，可为 null）, damage（实际伤害）
		/// </summary>
		public static event Action<GameActor, GameActor?, int>? AnyDamageTaken;
		/// <summary>
		/// 任意 GameActor 死亡流程彻底结束后触发的全局静态事件（FinalizeDeath 已执行）。
		/// 参数为死亡者自身；触发时 actor 尚未释放（QueueFree 为延迟调用），订阅者可安全读取类型/描述。
		/// </summary>
		public static event Action<GameActor>? DeathFinalized;

		[ExportCategory("Stats")]
		[Export] public float Speed = 100.0f;
#if DEBUG
		internal float TestMoveMultiplier = 1f;
		internal float MovementBaseSpeed => Speed * TestMoveMultiplier;
#else
		internal float MovementBaseSpeed => Speed;
#endif
		[Export] public float AttackDamage = 1.0f;
		/// <summary>受到的伤害倍率（1 = 正常）。由外部效果设置。</summary>
		public float IncomingDamageMultiplier { get; set; } = 1f;
		/// <summary>全局攻速倍率（1 = 正常，2 = 双倍攻速）。由外部效果设置。</summary>
		public float AttackSpeedMultiplier { get; set; } = 1f;
		// [Export] public float AttackRange = 100.0f; // Removed: Deprecated, rely on AttackArea logic
		[Export] public float AttackCooldown = 0f;
		private int _maxHealth = 15;
		internal int NaturalMaxHealth => _maxHealth;
		[Export] public int MaxHealth
		{
#if DEBUG
			get => TestHealthLimit ?? _maxHealth;
#else
			get => _maxHealth;
#endif
			set => _maxHealth = value;
		}
#if DEBUG
		internal int? TestHealthLimit;
		internal bool TestInvincible;
		internal float TestPower = 1;
		private bool _quarterHit;

		internal bool TestQuarterHit(SamplePlayer player)
		{
			if (_quarterHit || IsDeathSequenceActive || IsDead) return false;
			_quarterHit = true;
			try
			{
				return TakeDamage(Math.Max(1, (int)Math.Ceiling(MaxHealth / 4.0)), player.GlobalPosition, player, bypassMergeWindow: true);
			}
			finally { _quarterHit = false; }
		}
#endif

		/// <summary>
		/// 基础最大血量（_Ready 时记录，不含 build 效果加成）——供 MaxHealth 类效果（如 NormalMaxHealthBoostEffect）
		/// 做叠加基数：效果只能基于基础值计算加成，场景切换/玩家重建时不会因快照恢复的"含加成值"而重复叠加。
		/// </summary>
		public int BaseMaxHealth { get; protected set; }
		/// <summary>AI 可读描述（供 GameStateProvider 快照喂给 LLM——敌人类型/特点说明）。
		/// 各角色 .tscn 根节点 Inspector 配置；经 characters.csv 导出/导入维护。</summary>
		[Export(PropertyHint.MultilineText)] public string AiDescription { get; set; } = string.Empty;
		[Export] public bool FaceLeftByDefault = false;
		/// <summary>
		/// 初始朝向。true=朝右，false=朝左。在 _Ready 时应用，不影响行为逻辑。
		/// </summary>
		[Export] public bool InitialFacingRight = true;
		/// <summary>
		/// 锁朝向：true = 运行期的翻转请求一律忽略（<see cref="FlipFacing"/> 变 no-op），
		/// 角色固定在 <see cref="InitialFacingRight"/> 指定的朝向上。
		/// 只拦运行期（移动/AI/攻击里的 FlipFacing）；_Ready 的初始朝向应用与 FaceLeftByDefault 的
		/// 符号补偿都照常生效——所以锁朝向**不会**把初始朝向或朝左美术吞掉。
		/// 适用：挂在滑槽/轨道上不该左右转的机械（rogueAI 本体、磁铁臂）。
		/// </summary>
		[Export] public bool LockFacing = false;
		
		
		[ExportCategory("Components")]
		[Export] public StateMachine StateMachine { get; private set; } = null!;
		[Export] public EffectController EffectController { get; private set; } = null!;
		[Export] public CharacterStatProfile? StatProfile { get; private set; }
		[Export] public SpineVisualGroup? VisualGroup { get; set; }

		/// <summary>子控制器在角色 Ready 之前就会订阅事件。直接读取场景引用，旧场景仍使用原来的直属骨架。</summary>
		public Node2D? ResolveSpineSprite()
		{
			if (VisualGroup != null)
			{
				if (!IsInstanceValid(VisualGroup) || !IsAncestorOf(VisualGroup)) return null;
				var spine = VisualGroup.ResolveSpineSprite();
				return spine != null && IsAncestorOf(spine) ? spine : null;
			}

			return GetNodeOrNull<Node2D>("SpineCharacter") ?? GetNodeOrNull<Node2D>("SpineSprite");
		}

		[ExportCategory("Loot")]
		[Export] public LootDropTable? LootTable { get; set; }

		[ExportCategory("VFX/Damage Flash")]
		[Export] public bool EnableDamageFlash { get; set; } = true;
		[Export] public bool FlashSpineVisual { get; set; } = true;
		[Export] public bool FlashSpriteVisual { get; set; } = true;
		[Export] public Color DamageFlashColor { get; set; } = new Color(1f, 0f, 0f, 1f);
		[Export(PropertyHint.Range, "0,1,0.01,or_greater")]
		public float DamageFlashDuration { get; set; } = 0.1f;

		[ExportCategory("Damage Merge")]
		/// <summary>伤害合并窗口（秒）：窗口内多段伤害累计一次结算（首段立即反馈闪白/Hit，后续段合并到期
		/// 统一扣血——闪白/受击动画不重复，避免区域伤害+流血首伤等窗口内多段连续两次反馈）。0 = 禁用合并。</summary>
		[Export(PropertyHint.Range, "0,0.5,0.01")] public float DamageMergeWindow { get; set; } = 0.15f;

		// Exposed state for States to use
		public int CurrentHealth { get; protected set; }
		public int CurrentShield { get; private set; }
		//public float FrozenStateRemainingTime { get; set; } = 0.0f;
		public float AttackTimer { get; set; } = 0.0f;
		public bool FacingRight { get; protected set; } = true;
		public event Func<DamageEventArgs, bool>? DamageIntercepted;
		// 格挡和减伤完成后才尝试消耗保命效果。成功时不创建伤害段，也不触发攻击命中。
		internal event Func<bool>? BeforeDamageAccepted;
		public AnimationPlayer? AnimPlayer => _animationPlayer;
		
		/// <summary>
		/// 保存Frozen状态被打断时的剩余时长，用于在Hit后恢复
		/// </summary>
		public float FrozenStateRemainingTime { get; set; } = 0f;
		
		protected Node2D? _spineCharacter;
		protected Sprite2D _sprite = null!;
		protected AnimationPlayer _animationPlayer = null!;
		private Color _spineDefaultModulate = Colors.White;
		private Color _spriteDefaultModulate = Colors.White;
		private ulong _spineFlashToken;
		private ulong _spriteFlashToken;
		
		// GDScript Helper to bypass C# wrapper issues with GDExtension
		private float _currentMoveSpeed;
		private Node _spineHelper = null!;

		private bool _deathStarted = false;
		private bool _deathFinalized = false;
		private bool _suppressDeathLoot;
		private bool _dyingDeferred = false;
		private Area2D? _cachedHitArea;
		private bool _hitAreaResolved;
		private ulong _lastDamageTakenAtMs = 0;

		// 伤害合并窗口状态：窗口内多段伤害累计，到期统一结算
		private int _pendingDamageTotal = 0;
		private List<DamagePart>? _pendingParts;
		private float _damageMergeTimer = 0f;

		// 接受时固定归属。投影回收后仍保留出手者 ID，不能把主人冒充为攻击者。
		internal virtual bool CreditsPlayerKill => this is SamplePlayer;

		public readonly record struct DamagePart(int Amount, Events.DamageSource Source, ulong AttackerId, bool PlayerCredit)
		{
			private readonly GameActor? _actor;
			internal DamagePart(int amount, Events.DamageSource source, GameActor? actor)
				: this(amount, source, IsInstanceValid(actor) ? actor!.GetInstanceId() : 0, actor?.CreditsPlayerKill == true)
				=> _actor = actor;
			public GameActor? Attacker => IsInstanceValid(_actor) ? _actor : null;
		}
		public event Action<DamagePart>? ContributionResolved;

		public bool IsDeathSequenceActive => _deathStarted && !_deathFinalized;
		public bool IsDead => _deathFinalized;
		/// <summary>死亡流程已开始（Dying 或 Dead）：伤害/治疗/特效作用应在此时立即停止，而非等死亡动画结束。</summary>
		public bool IsDeadOrDying => _deathStarted;
		public bool IsDowned { get; protected set; }
		/// <summary>
		/// 致死伤害已判定但受击反馈（Hit 状态）尚未走完——Dying 被推迟中（顶替 Hit 状态结束时的切换）。
		/// 此窗口内仅放行致死一击自身的击退（见 ApplyKnockback）；其余生死门语义不受影响。
		/// </summary>
		public bool IsDyingDeferred => _dyingDeferred;
		public bool IgnoreHitStateOnDamage { get; set; } = false;
		/// <summary>额外速度加成百分比（加法叠加，供超频/动能增幅等共享——各效果增量写入，移动状态统一消费）。</summary>
		public float SpeedBonusPercent { get; set; } = 0f;
		/// <summary>当前实际移动速度（由移动状态写入：Run/Walk/Dash 写各自速度，Idle 写 0）——供攻击模板查询做"移动速度驱动的位移"，与其他状态最小耦合。</summary>
		public float CurrentMoveSpeed { get => _currentMoveSpeed; set => _currentMoveSpeed = value; }

		/// <summary>冲刺动量快照：最近一次冲刺 Burst 段的峰值速度（Dash 状态进入时写入，冲刺攻击起步继承用）。</summary>
		public float LastDashBurstSpeed { get; set; }
		/// <summary>最近一次冲刺帧的时间戳（毫秒，Dash 状态每帧刷新）：冲刺攻击宽限窗口判定用。</summary>
		public ulong LastDashFrameMs { get; set; }
		/// <summary>当前移动方向（归一化，由移动状态写入；静止为 Zero）——供攻击模板继承含 Y 轴的移动方向。</summary>
		public Vector2 CurrentMoveDirection { get; set; } = Vector2.Zero;
		/// <summary>后撤闪避免费窗口判定（B_003 等效果注入：前向闪避后窗口内 backdash 不消耗充能/热量）。</summary>
		public Func<bool>? IsDashBackWindowActive { get; set; }
		/// <summary>是否允许在 holding 状态持投掷武器（IsThrowable &amp;&amp; IsThrowWeapon）时闪避——由构筑效果注入。null = 不允许。</summary>
		public Func<bool>? IsDashFromThrowWeaponHoldingAllowed { get; set; }
		/// <summary>临时验证开关：允许持投掷武器（IsThrowWeapon）时闪避（构建效果卡完成后由效果注入替代）。</summary>
		[Export] public bool AllowDashFromThrowWeaponHolding = false;
		/// <summary>是否允许在 holding 状态持投掷家具（IsThrowable &amp;&amp; !IsThrowWeapon，一次性）时闪避——由构筑效果注入。null = 不允许。</summary>
		public Func<bool>? IsDashFromThrowFurnitureHoldingAllowed { get; set; }
		/// <summary>小伤害不打断：受到的伤害 ≤ MaxHealth × SmallDamageHitThresholdRatio 时不进入 Hit 状态（神经稳压）。</summary>
		public bool SuppressSmallDamageHit { get; set; } = false;
		/// <summary>小伤害判定阈值（最大生命比例，0.1 = 10%）。</summary>
		[Export(PropertyHint.Range, "0,0.5,0.01")] public float SmallDamageHitThresholdRatio { get; set; } = 0.1f;
		/// <summary>
		/// 当前角色持有的免疫标志集合，由 EnemyAttackTemplate 的 GrantedImmunities 字段在攻击期间写入/还原。
		/// 新增免疫类型只需在 <see cref="ImmunityFlags"/> 枚举中追加值，无需修改此类。
		/// </summary>
		public ImmunityFlags ActiveImmunities { get; set; } = ImmunityFlags.None;

		/// <summary>
		/// 统一击退入口（EFFECT_STANDARD.md 第四条）：ForcedMovement 免疫与生死门检查后写入速度。
		/// 所有命中击退必须走此方法，禁止直接赋值 Velocity。
		/// </summary>
		public virtual void ApplyKnockback(Vector2 direction, float speed)
		{
			// 生死门例外：致死一击的受击反馈（Hit 状态）尚未走完时放行本次击退——
			// 让死亡也走完整的"后仰 + 击退"表现；Hit 结束后 IsDyingDeferred 清空，门恢复关闭。
			if (IsDowned || IsDeadOrDying && !IsDyingDeferred) return;
			if (ActiveImmunities.HasFlag(ImmunityFlags.ForcedMovement)) return;
			if (!AllowsKnockback()) return;

			// 旧二参 API 保留（fx/爆炸/投掷物）：无时长语义——sentinel duration=0，
			// 由受击方 Hit 状态按自身 HitImpactDuration 解析（speed 借存于 Distance 槽位）。
			Velocity = direction * speed;
			_knockDirection = direction.Normalized();
			_knockDistanceOrSpeed = speed;
			_knockDuration = 0f;
			_knockWriteMsec = Time.GetTicksMsec();
			_hasKnockRequest = true;
		}

		/// <summary>
		/// 位移驱动击退（新三参 API，LEVEL_PROGRESSION 击飞模型）：
		/// 受击方 Hit 状态在 KnockbackDuration 内匀减速滑行 KnockbackDistance，时长不受受击方动画影响。
		/// </summary>
		public virtual void ApplyKnockbackDisplacement(Vector2 direction, float distance, float duration)
		{
			// 同 ApplyKnockback：致死反馈窗口内放行致死一击自身的击退
			if (IsDowned || IsDeadOrDying && !IsDyingDeferred) return;
			if (ActiveImmunities.HasFlag(ImmunityFlags.ForcedMovement)) return;
			if (!AllowsKnockback()) return;
			if (direction == Vector2.Zero || distance <= 0f) return;

			_knockDirection = direction.Normalized();
			_knockDistanceOrSpeed = distance;
			_knockDuration = Mathf.Max(0f, duration);
			_knockWriteMsec = Time.GetTicksMsec();
			_hasKnockRequest = true;
		}

		/// <summary>本次击退是否放行。子类可拦截——**玩家侧就靠它**：`MainCharacter` 覆写成
		/// "消费 `ConsumePendingHitKnockback()`"，即只有"刚结算的这次伤害允许被击退"时才推得动。
		/// 因此**调用点不需要也不应该自己判断无敌帧**（见 EFFECT_STANDARD.md 第四条）。
		/// 注意：这个钩子带副作用（读一次即消费），每次命中只会放行一次击退。</summary>
		protected virtual bool AllowsKnockback() => true;

		/// <summary>击退请求有效期（毫秒）：超过视为滞留陈旧（Frozen/超甲期间写入无人消费），消费时丢弃。
		/// 攻击链内"先写入后进 Hit"（同帧/紧邻）远小于该值，不受影响。</summary>
		private const ulong KnockbackRequestLifetimeMsec = 200;

		/// <summary>
		/// 消费击退请求（Hit 状态首物理帧调用一次）。
		/// duration≤0（旧 API）：换算为 duration=defaultDuration（受击方 HitImpactDuration）、
		/// distance = speed×duration/2（匀减速总位移 = v0×T/2）。
		/// 请求写入超过 KnockbackRequestLifetimeMsec（滞留陈旧：Frozen/超甲期间写入无人消费）
		/// 则丢弃并返回 false，防止被之后任意一次受击误用。
		/// 返回 false = 无请求或过期请求。
		/// </summary>
		public bool TryConsumeKnockbackRequest(out Vector2 direction, out float distance, out float duration,
			float defaultDuration)
		{
			direction = Vector2.Zero;
			distance = 0f;
			duration = 0f;
			if (!_hasKnockRequest) return false;
			_hasKnockRequest = false;

			// 滞留过期请求：写入很久无人消费（非本次攻击链写入）——丢弃
			if (Time.GetTicksMsec() - _knockWriteMsec > KnockbackRequestLifetimeMsec)
				return false;

			direction = _knockDirection;
			if (_knockDuration <= 0f)
			{
				float t = Mathf.Max(defaultDuration, 0.01f);
				duration = t;
				distance = _knockDistanceOrSpeed * t * 0.5f; // v0×T/2
			}
			else
			{
				duration = _knockDuration;
				distance = _knockDistanceOrSpeed;
			}
			return distance > 0f && duration > 0f;
		}

		private Vector2 _knockDirection = Vector2.Zero;
		private float _knockDistanceOrSpeed = 0f;
		private float _knockDuration = 0f;
		private ulong _knockWriteMsec = 0;
		private bool _hasKnockRequest = false;

		// ── 受击后眩晕（PENDING STUN）────────────────────────────────────────────
		// 眩晕与受击不再互斥：施加方在"目标刚进受击"时改用挂起（RequestStunAfterHit），
		// 受击状态（含后仰 + 击退位移）完整走完后，由 Hit 状态出口消费并转入 Frozen——
		// 眩晕时长从 hit 结束时刻起算（hit 期间不消耗眩晕时间）。
		private float _stunAfterHitSeconds;
		private ulong _stunAfterHitAtMsec;

		/// <summary>挂起一次"受击结束后眩晕"：先播完整受击（含击退），Hit 结束时再进 Frozen。
		/// 请求带时间戳，超过 <see cref="StunAfterHitLifetimeMsec"/> 未被消费则作废（防陈旧请求被后续受击误用）。
		/// 多个来源重复请求取较大时长。</summary>
		public void RequestStunAfterHit(float seconds)
		{
			if (seconds <= 0f) return;
			_stunAfterHitSeconds = Mathf.Max(_stunAfterHitSeconds, seconds);
			_stunAfterHitAtMsec = Time.GetTicksMsec();
		}

		/// <summary>Hit 状态出口消费挂起眩晕：有有效请求 → true 并给出时长（消费即清空）。</summary>
		public bool TryConsumeStunAfterHit(out float seconds)
		{
			seconds = _stunAfterHitSeconds;
			_stunAfterHitSeconds = 0f;
			if (seconds <= 0f) return false;
			return Time.GetTicksMsec() - _stunAfterHitAtMsec <= StunAfterHitLifetimeMsec;
		}

		/// <summary>丢弃挂起眩晕（死亡时）。</summary>
		public void ClearStunAfterHit() => _stunAfterHitSeconds = 0f;

		/// <summary>挂起眩晕有效期（毫秒）：受击链从"伤害结算"到"Hit 状态自然走出"约 0.5~1s，
		/// 给足余量即可；超时的请求视为陈旧（例如目标死亡/被外部状态劫走），丢弃。</summary>
		private const ulong StunAfterHitLifetimeMsec = 3000;

		public float GetSecondsSinceLastDamageTaken()
		{
			if (_lastDamageTakenAtMs == 0)
			{
				return float.PositiveInfinity;
			}

			ulong now = Time.GetTicksMsec();
			return (now - _lastDamageTakenAtMs) / 1000f;
		}

		public override void _Ready()
		{
			// 记录基础最大血量（不含 build 效果加成）——供 MaxHealth 类效果做叠加基数
			BaseMaxHealth = MaxHealth;
			CurrentHealth = MaxHealth;
			CurrentShield = 0;

			// 临时验证：导出开关驱动持物闪避委托（build 效果卡完成后由效果注入替代）
			IsDashFromThrowWeaponHoldingAllowed = () => AllowDashFromThrowWeaponHolding;
			
			
			
			// Load Spine helper script
			var spineScript = GD.Load<GDScript>("res://scripts/utils/SpineWrapper.gd");
			if (spineScript != null)
			{
				_spineHelper = (Node)spineScript.New();
				AddChild(_spineHelper);
			}

			_spineCharacter = ResolveSpineSprite();
			if (_spineCharacter != null)
			{
				_spineDefaultModulate = _spineCharacter.Modulate;
			}
			
			_sprite = GetNodeOrNull<Sprite2D>("Sprite2D");
			if (_sprite != null)
			{
				_spriteDefaultModulate = _sprite.Modulate;
			}
			
			if (_spineCharacter != null)
			{
				_animationPlayer = _spineCharacter.GetNodeOrNull<AnimationPlayer>("AnimationPlayer");
			}
			
			// Initialize StateMachine if manually assigned or found
			if (StateMachine == null)
			{
				StateMachine = GetNodeOrNull<StateMachine>("StateMachine");
			}

			if (StateMachine != null)
			{
				StateMachine.Initialize(this);
			}

			EffectController ??= GetNodeOrNull<EffectController>("EffectController");
			if (EffectController == null)
			{
				EffectController = new EffectController
				{
					Name = "EffectController"
				};
				AddChild(EffectController);
			}

			ApplyStatProfile();
			NotifyHealthChanged();
			
			// 应用初始朝向（必须在所有子节点初始化之后）。走 ApplyFacing 而不是 FlipFacing：
			// LockFacing 只该拦运行期的翻转请求，不该把初始朝向也吞掉。
			ApplyFacing(InitialFacingRight);
		}

		public void SetShieldValue(int shield)
		{
			CurrentShield = Mathf.Max(0, shield);
		}

		public void AddShield(int shield)
		{
			if (shield <= 0)
			{
				return;
			}

			CurrentShield = Mathf.Max(0, CurrentShield + shield);
		}

		public void ClearShield()
		{
			CurrentShield = 0;
		}

		// ====================== 新增4：递归同步所有子渲染节点Z层级的工具方法 ======================
		private void ForceChildRenderNodesZIndex(Node parentNode, int targetZIndex)
		{
			foreach (Node child in parentNode.GetChildren())
			{
				// 只处理渲染节点（Sprite2D、SpineSprite、ColorRect等）
				if (child is CanvasItem renderNode)
				{
					renderNode.ZIndex = targetZIndex;
				}
				// 递归处理子节点的子节点（确保所有层级都覆盖）
				ForceChildRenderNodesZIndex(child, targetZIndex);
			}
		}
		// ==========================================================================================

		public override void _PhysicsProcess(double delta)
		{
			if (AttackTimer > 0) AttackTimer -= (float)delta;

			// 伤害合并窗口到期：统一结算累计伤害（每帧递减计时器，窗口结束只结算一次；
			// 首段即时结算也会启动窗口计时，故按计时器判断）
			if (_damageMergeTimer > 0f)
			{
				_damageMergeTimer -= (float)delta;
				if (_damageMergeTimer <= 0f)
				{
					FlushPendingDamage();
				}
			}

			// FSM handles logic, but we can keep global helpers here
			// If using FSM, ensure it is processed either here or by itself (Node process)
			// StateMachine._PhysicsProcess is called automatically by Godot if it's in the tree
		}

		/// <summary>
		/// 目标的视觉锚点（世界坐标）优先级：
		/// 1. VisualEffectPosition/Marker2D（可拖拽的视觉挂点先例:玩家 main_character）
		/// 2. VisualEffectArea 的 CollisionShape2D（高个子敌人如 b1_fat 的视觉中心）
		/// 3. HitArea 中心
		/// 4. 目标原点
		/// 供生成在目标身上的视觉使用（dot 特效/护盾/治疗等）——避免特效出现在脚底。
		/// </summary>
		public Vector2 GetVisualAnchorWorld()
		{
			// 1) 显式视觉挂点 VisualEffectMarker2D(存在即最优先;部署在 VisualEffectPosition 容器下,排序键不参与)
			//   按"名字+类型"取,避免与场景内其它 Marker2D 混淆
			var positionNode = GetNodeOrNull<Node2D>("VisualEffectPosition")
				?? FindChild("VisualEffectPosition", recursive: true, owned: false) as Node2D;
			if (positionNode != null)
			{
				var anchorMarker = positionNode.GetNodeOrNull<Marker2D>("VisualEffectMarker2D");
				if (anchorMarker != null)
					return anchorMarker.GlobalPosition;
			}

			// 2) VisualEffectArea 的碰撞形状中心
			var visualArea = GetNodeOrNull<Area2D>("VisualEffectArea")
				?? GetNodeOrNull<Area2D>("Sprite2D/VisualEffectArea")
				?? FindChild("VisualEffectArea", recursive: true, owned: false) as Area2D;
			var visualShape = visualArea?.GetNodeOrNull<CollisionShape2D>("CollisionShape2D");
			if (visualShape != null)
				return visualShape.GlobalPosition;

			// 3) HitArea 中心
			var hitArea = ResolvePreferredHitArea();
			var hitShape = hitArea?.GetNodeOrNull<CollisionShape2D>("CollisionShape2D");
			if (hitShape != null)
				return hitShape.GlobalPosition;

			// 4) 目标原点
			return GlobalPosition;
		}

		// 穿过无实体角色时不消耗攻击。与暂时无敌、伤害免疫及拦截分开判断。
		public virtual bool AcceptsAttackContact => true;
		internal Area2D? CombatHitArea => ResolvePreferredHitArea();

		protected virtual Area2D? ResolvePreferredHitArea()
		{
			if (_cachedHitArea != null && GodotObject.IsInstanceValid(_cachedHitArea) && _cachedHitArea.IsInsideTree())
			{
				return _cachedHitArea;
			}

			if (_hitAreaResolved)
			{
				return null;
			}

			_cachedHitArea = GetNodeOrNull<Area2D>("HitArea")
				?? GetNodeOrNull<Area2D>("Sprite2D/HitArea")
				?? FindChild("HitArea", recursive: true, owned: false) as Area2D;

			_hitAreaResolved = true;
			return _cachedHitArea;
		}

		public virtual bool IsHitByArea(Area2D? attackerArea)
		{
			if (attackerArea == null || !attackerArea.IsInsideTree())
			{
				return false;
			}

			var hitArea = ResolvePreferredHitArea();
			if (hitArea != null && GodotObject.IsInstanceValid(hitArea) && hitArea.IsInsideTree())
			{
				return attackerArea.OverlapsArea(hitArea);
			}

			return attackerArea.OverlapsBody(this);
		}

		/// <summary>
		/// 受到伤害。返回 true 表示伤害被接受（本次调用会导致扣血，无论立即结算还是进入合并窗口稍后结算）；
		/// false 表示被免疫/拦截/无效（不会扣血）。调用方可用返回值判断击退等副作用是否应生效。
		/// bypassMergeWindow = true 时跳过伤害合并窗口立即结算（用于暴击追加等与基础伤害同源、
		/// 需要同帧结算以便飘字合并显示的伤害）。
		/// </summary>
		/// <summary>
		/// 环境强制击杀（测试控制台清场用）：优先走正常伤害死亡流程（伤害飘字 + 死亡动画）。
		/// 伤害被免疫拒绝时回退直接销毁。免疫解除策略由子类重写（如 netAdmin 需先眩晕）。
		/// </summary>
		public virtual void KillForced()
		{
			if (!DeliverKillDamage() && GodotObject.IsInstanceValid(this))
				QueueFree();
		}

		/// <summary>尝试用巨额伤害击杀；被免疫/拦截返回 false。</summary>
		protected bool DeliverKillDamage()
			=> TakeDamage(9999, GlobalPosition, null);

		/// <summary>进入地形控制前结清旧伤害，防止合并窗口在隐藏期间突然结算。</summary>
		public void PrepareForTerrainFall()
		{
			FlushPendingDamage();
			_hasKnockRequest = false;
			Velocity = Vector2.Zero;
		}

		/// <summary>固定地形惩罚：保留通知与死亡，不走普通伤害修正、合并或 Hit。</summary>
		protected void ApplyEnvironmentalFallDamage(int damage)
		{
			if (damage <= 0 || IsDead || IsDeathSequenceActive) return;
			_lastDamageTakenAtMs = Time.GetTicksMsec();
			ApplyPendingDamage(damage, new DamagePart(damage, Events.DamageSource.EnvironmentalFall, null), suppressHit: true);
		}

		// 免疫和格挡判定通过后立即通知，不等待合并窗口结算。
		protected virtual void OnDamageAccepted() { }

		// 同时供投手已经退场的独立攻击使用，保持取整与溢出保护一致。
		internal static int ScaleOutgoingDamage(int damage, float multiplier)
			=> multiplier == 1f ? damage : (int)Math.Min(int.MaxValue, Math.Round(damage * (double)multiplier));

		public virtual bool TakeDamage(int damage, Vector2? attackOrigin = null, GameActor? attacker = null, Events.DamageSource damageSource = Events.DamageSource.DirectAttack, bool bypassMergeWindow = false)
		{
			if (!CanBeAffected(null)) return false;
			if (IsDowned || IsDeathSequenceActive || IsDead) return false;

			if (ActiveImmunities.HasFlag(ImmunityFlags.ThrowableDamage)
				&& (damageSource == Events.DamageSource.ThrowableDirectAttack || damageSource == Events.DamageSource.ThrowImpact))
				return false;
			if (ActiveImmunities.HasFlag(ImmunityFlags.NonThrowableDamage)
				&& damageSource != Events.DamageSource.ThrowableDirectAttack
				&& damageSource != Events.DamageSource.ThrowImpact)
				return false;
			if (damage <= 0) return false;

			// 楼层难度：敌人打出的伤害按攻击者的系数放大。
			// 放在这里而不是各攻击特效里——多数敌人的伤害写在**特效**上（BoomDmgEffect / 弹幕 / DoT…），
			// 攻击者只知道系数（SampleEnemy.OutgoingDamageMultiplier），受击侧是唯一必经点。
			// 防溢出：ComputerAAnnihilationEffect 之类会用 int.MaxValue 打伤害，直接整数乘会翻负。
			if (attacker is SampleEnemy enemyAttacker)
			{
				float multiplier = enemyAttacker.OutgoingDamageMultiplier;
				if (enemyAttacker.CombatProfile is { DamageMultiplier: not 1f } profile && this != attacker
					&& DamageDispatcher.GetFaction(this) == TargetableFactions.Enemy && profile.Allows(this))
					multiplier *= profile.DamageMultiplier;
				damage = ScaleOutgoingDamage(damage, multiplier);
			}

#if DEBUG
			if (TestInvincible) return false;
			if (!_quarterHit && this is SampleEnemy && attacker is SamplePlayer owner && owner.TestPower != 1)
				damage = (int)Math.Clamp(Math.Round(damage * (double)owner.TestPower), 1, int.MaxValue);
			bool scaleIncoming = !_quarterHit;
#else
			const bool scaleIncoming = true;
#endif
			if (scaleIncoming && IncomingDamageMultiplier != 1f)
				damage = Mathf.Max(1, Mathf.RoundToInt(damage * IncomingDamageMultiplier));

			if (DamageIntercepted != null)
			{
				var args = new DamageEventArgs(this, damage, attackOrigin) { MeleeAttacker = damageSource == Events.DamageSource.MeleeContact ? attacker : null };
				foreach (Func<DamageEventArgs, bool> handler in DamageIntercepted.GetInvocationList())
				{
					handler(args);
					if (args.IsBlocked)
					{
						GameLogger.Info(nameof(GameActor), $"{Name} blocked incoming damage.");
						return false;
					}
				}

				damage = args.Damage;
				if (damage <= 0)
				{
					return false;
				}
			}

			if (damage > 0 && BeforeDamageAccepted != null)
				foreach (Func<bool> avoid in BeforeDamageAccepted.GetInvocationList())
					if (avoid()) return false;

			if (damageSource == Events.DamageSource.MeleeContact) damageSource = Events.DamageSource.DirectAttack;
			// 保持实时更新"最近受击时刻"，AI 的受击判断（GetSecondsSinceLastDamageTaken）不因合并延迟而失真
			_lastDamageTakenAtMs = Time.GetTicksMsec();

			// 只合并血量与表现。每段的实际来源、出手者与受益资格独立保留。
			if (damage > 0)
			{
				OnDamageAccepted();
				attacker?.AttackAccepted?.Invoke(this, damageSource);
			}
			var part = new DamagePart(damage, damageSource, attacker);
			if (DamageMergeWindow > 0f && !bypassMergeWindow)
			{
				if (_damageMergeTimer > 0f)
				{
					_pendingDamageTotal = (int)Math.Min(int.MaxValue, (long)_pendingDamageTotal + damage);
					(_pendingParts ??= new()).Add(part);
					if (_pendingDamageTotal >= CurrentHealth) FlushPendingDamage();
					return true;
				}
				_damageMergeTimer = DamageMergeWindow;
			}
			ApplyPendingDamage(damage, part);
			return true;
		}

		private void ClearDamageWindow()
		{
			_pendingParts = null;
			_pendingDamageTotal = 0;
			_damageMergeTimer = 0f;
		}

		private void FlushPendingDamage()
		{
			if (_pendingParts is not { Count: > 0 } parts) return;
			int total = _pendingDamageTotal;
			// 回调之前分离这一批，嵌套触发的攻击不能改写当前记录。
			ClearDamageWindow();
			ApplyPendingDamage(total, parts[^1], parts);
		}

		protected virtual int ResolveLethalDamage() => 0;

		/// <summary>首段立即反馈，合并结算不重复闪白与受击动画。累计致死由越过零血的最后一段归属。</summary>
		private void ApplyPendingDamage(int damage, DamagePart last, List<DamagePart>? parts = null, bool suppressHit = false)
		{
			if (IsDowned) return;
			bool isMergedSettlement = parts != null;
			CurrentHealth -= damage;
			CurrentHealth = Mathf.Max(CurrentHealth, 0);
			// 经过免伤与伤害合并后，在血量通知和死亡状态之前裁决。
			if (CurrentHealth == 0) CurrentHealth = Mathf.Clamp(ResolveLethalDamage(), 0, MaxHealth);
			if (IsDowned)
			{
				ClearDamageWindow();
				_hasKnockRequest = false;
				ClearStunAfterHit();
			}
			NotifyHealthChanged();
			DamageTaken?.Invoke(damage);
			if (parts == null) NotifyPart(last);
			else foreach (var part in parts) NotifyPart(part);
			AnyDamageTaken?.Invoke(this, last.Attacker, damage);

			if (!isMergedSettlement)
				FlashDamageEffect();

			// 受击反馈先行：致死伤害同样进入 Hit，由 Hit 状态播完后仰动画与击退位移，而不是被死亡跳过
            // 普通 Hit 会取消当前招式，必须先按命中时的阶段裁决打断。打断成功时由招式接管受击。
            bool interrupted = false;
            if (CurrentHealth > 0 && !IsDowned && !suppressHit)
            {
                if (parts == null) interrupted = last.Attacker is { } actor && TryInterruptAttack(actor, last.Source);
                else foreach (var part in parts)
                    if (part.Attacker is { } source && TryInterruptAttack(source, part.Source)) { interrupted = true; break; }
            }
            if (!interrupted && !IsDowned && !isMergedSettlement && !suppressHit)
                TryEnterHitState(damage);

			if (CurrentHealth <= 0 && !IsDowned)
			{
				// 受击反馈尚未走完（已进入/正处于 Hit）→ Dying 推迟到 Hit 结束时由 TryEnterDeferredDeath 接手；
				// 死亡标记仍在 Die() 内立即置位，IsDeadOrDying 的全部语义（免伤/停手/清场判定）与原先一致
				DefeatedByPlayer = last.PlayerCredit;
				ClearDamageWindow();
				_dyingDeferred = StateMachine?.CurrentState?.Name == "Hit" && StateMachine.HasState("Dying");
				Die();
			}

			if (parts == null) PublishPart(last);
			else foreach (var part in parts) PublishPart(part);
		}

		private void NotifyPart(DamagePart part)
		{
			DamageTakenDetailed?.Invoke(part.Amount, part.Source, part.Attacker);
			ContributionResolved?.Invoke(part);
		}

		private void PublishPart(DamagePart part)
		{
			if (part.Attacker is { } attacker)
				Events.DamageEventBus.Publish(attacker, this, part.Amount, part.Source);
		}

		protected virtual bool TryInterruptAttack(GameActor attacker, Events.DamageSource source) => false;

		/// <summary>
		/// 进入受击状态（受击动画 + 击退请求消费入口）。致死伤害同样调用——受击表现完整播放，
		/// 死亡由 <see cref="TryEnterDeferredDeath"/> 在 Hit 结束时接手。
		/// </summary>
		private void TryEnterHitState(int damage)
		{
			// Force state change to Hit unless this actor is in super-armor phase.
			bool smallHitSuppressed = SuppressSmallDamageHit
				&& damage <= Mathf.RoundToInt(MaxHealth * SmallDamageHitThresholdRatio);
			if (IgnoreHitStateOnDamage || smallHitSuppressed || StateMachine == null) return;

			if (StateMachine.CurrentState?.Name == "Hit")
			{
				// Reentry cap: allow N full hit-breaks (keep hit feel), then suppress
				// so target recovers; suppressed knockback hits re-apply on K consume (exempt)
				if (StateMachine.CurrentState is IHitReentrySuppressible suppressible
					&& !suppressible.OnReentryAttempted())
				{
					suppressible.NotifyReentrySuppressed();
				}
				else
				{
					StateMachine.ReenterState("Hit");
				}
			}
			else
			{
				StateMachine.ChangeState("Hit");
			}
		}

		public sealed class DamageEventArgs
		{
			public GameActor Target { get; }
			public int Damage { get; set; }
			public Vector2? AttackOrigin { get; }
			public Vector2 AttackDirection { get; }
			public bool IsBlocked { get; set; }
			public GameActor? MeleeAttacker { get; internal init; }

			internal DamageEventArgs(GameActor target, int damage, Vector2? attackOrigin)
			{
				Target = target;
				Damage = damage;
				AttackOrigin = attackOrigin;
				if (attackOrigin.HasValue)
				{
					var delta = target.GlobalPosition - attackOrigin.Value;
					AttackDirection = delta.LengthSquared() > Mathf.Epsilon
						? delta.Normalized()
						: Vector2.Zero;
				}
				else
				{
					AttackDirection = Vector2.Zero;
				}
			}

			public Vector2 Forward => Target.FacingRight ? Vector2.Right : Vector2.Left;
		}

		/// <summary>
		/// 恢复或设置血量（用于加载存档等场景）
		/// </summary>
		public void RestoreHealth(int health, int maxHealth = -1)
		{
			// 死亡后治疗无效（与 TakeDamage 的死亡保护对称）：防止 Dying/Dead 期间
			// P2 治疗等到达时把血量拉回 >0，出现"死了但血条回满"的错误表现
			if (IsDowned || IsDeathSequenceActive || IsDead) return;

			if (maxHealth > 0)
			{
				MaxHealth = maxHealth;
			}
			CurrentHealth = Mathf.Clamp(health, 0, MaxHealth);
			NotifyHealthChanged();
			GameLogger.Info(nameof(GameActor), $"{Name} health restored to {CurrentHealth}/{MaxHealth}");
		}

		/// <summary>
		/// 广播伤害事件到全局监听者。用于非 GameActor 对象（如 Gate）被击中时触发相机抖动、特效等。
		/// </summary>
		/// <param name="victim">受击者（可为 null）</param>
		/// <param name="attacker">攻击者（通常是玩家）</param>
		/// <param name="damage">伤害值</param>
		public static void BroadcastDamage(GameActor? victim, GameActor? attacker, int damage)
		{
			AnyDamageTaken?.Invoke(victim, attacker, damage);
		}

		protected internal bool DefeatedByPlayer { get; private set; }

		protected virtual void Die()
		{
			if (_deathStarted) return;

			IsDowned = false;
			_deathStarted = true;
			ClearStunAfterHit();   // 死亡后挂起眩晕不再生效（Hit 出口的死亡分支会先走）

			// 致死伤害的受击反馈（Hit 状态）未走完：不立即切 Dying，等 Hit 结束时由
			// TryEnterDeferredDeath 接手（Hit 期间 FSM 只放行 Dying/Dead，状态不会被其他状态抢走）
			if (_dyingDeferred) return;

			EnterDyingState();
		}

		/// <summary>关卡脚本终结存活单位：绕过伤害免疫/合并，立即停手并保留正常死亡动画及结算。</summary>
		public virtual void DefeatForRoomCompletion(bool dropLoot = false, bool grantExperience = false)
			=> BeginScriptedDeath(dropLoot);

		protected void BeginScriptedDeath(bool dropLoot)
		{
			if (_deathStarted || _deathFinalized || IsQueuedForDeletion()) return;
			_suppressDeathLoot = !dropLoot;
			ClearDamageWindow();
			_dyingDeferred = false;
			_hasKnockRequest = false;
			Velocity = Vector2.Zero;
			CurrentHealth = 0;
			NotifyHealthChanged();
			Die();
		}

		/// <summary>敌人地形坠落终结：绕过伤害免疫、Hit/Dying 和伤害飘字，保留统一死亡结算及事件。</summary>
		protected void FinalizeEnvironmentalFallDeath()
		{
			if (_deathStarted || _deathFinalized) return;
			_deathStarted = true;
			_dyingDeferred = false;
			CurrentHealth = 0;
			ClearStunAfterHit();
			NotifyHealthChanged();
			FinalizeDeath();
		}

		/// <summary>进入死亡流程：有 Dying 状态则切入（死亡动画），否则直接结算。</summary>
		private void EnterDyingState()
		{
			if (StateMachine != null && StateMachine.HasState("Dying"))
			{
				StateMachine.ChangeState("Dying");
			}
			else
			{
				FinalizeDeath();
			}
		}

		/// <summary>
		/// 受击状态结束时调用：致死伤害的受击反馈已完整走完（后仰 + 击退），转入死亡流程并返回 true；
		/// 返回 false 表示没有推迟中的死亡，调用方按原逻辑切换后续状态。
		/// </summary>
		public bool TryEnterDeferredDeath()
		{
			if (!_dyingDeferred) return false;

			_dyingDeferred = false;
			EnterDyingState();
			return true;
		}

		public void FinalizeDeath()
		{
			if (_deathFinalized) return;

			_deathFinalized = true;
			OnDeathFinalized();
			DeathFinalized?.Invoke(this);
		}

		protected virtual void OnDeathFinalized()
		{
			HandleLootDrops();
			EffectController?.ClearAll();
			QueueFree();
		}

		protected virtual void HandleLootDrops()
		{
			if (_suppressDeathLoot || LootTable == null)
			{
				return;
			}

			LootDropSystem.SpawnLootForActor(this, LootTable);
		}

		/// <summary>
/// 是否可被指定效果影响。默认 true，子类（如 netAdmin）可覆写实现条件免疫。
/// effect 为 null 时表示普通伤害（非效果触发）。
/// </summary>
public virtual bool CanBeAffected(ActorEffect? effect) => !IsDowned;

public void ApplyEffect(ActorEffect effect)
		{
			if (!CanBeAffected(effect)) return;
			EffectController?.AddEffect(effect);
		}

		public void RemoveEffect(string effectId)
		{
			var effect = EffectController?.GetEffect(effectId);
			if (effect != null)
			{
				EffectController?.RemoveEffect(effect);
			}
		}

		private void ApplyStatProfile()
		{
			if (StatProfile == null)
			{
				return;
			}

			foreach (var modifier in StatProfile.GetModifiers())
			{
				if (modifier == null || string.IsNullOrWhiteSpace(modifier.StatId)) continue;
				ApplyStatModifier(modifier);
			}

			if (EffectController == null)
			{
				return;
			}

			foreach (var effectScene in StatProfile.GetAttachedEffectScenes())
			{
				if (effectScene == null) continue;
				EffectController.AddEffectFromScene(effectScene);
			}
		}

		protected virtual void ApplyStatModifier(StatModifier modifier)
		{
			switch (modifier.StatId.ToLowerInvariant())
			{
				case "max_health":
					MaxHealth = (int)MathF.Round(ApplyStatOperation(MaxHealth, modifier));
					if (!IsDowned) CurrentHealth = MaxHealth;
					NotifyHealthChanged();
					break;
				case "attack_damage":
					AttackDamage = ApplyStatOperation(AttackDamage, modifier);
					break;
				case "speed":
					Speed = ApplyStatOperation(Speed, modifier);
					break;
			}
		}

		private static float ApplyStatOperation(float baseValue, StatModifier modifier)
		{
			return modifier.Operation switch
			{
				StatOperation.Add => baseValue + modifier.Value,
				StatOperation.Multiply => baseValue * modifier.Value,
				_ => baseValue
			};
		}

		protected virtual void FlashDamageEffect()
		{
			if (!EnableDamageFlash)
			{
				return;
			}

			float duration = Mathf.Max(0f, DamageFlashDuration);

			// Use GDScript helper for Spine
			if (FlashSpineVisual && _spineHelper != null)
			{
				_spineHelper.Call("flash_damage", this, DamageFlashColor, _spineDefaultModulate, duration);
			}
			// Fallback or legacy handling if wrapper exists
			else if (FlashSpineVisual && _spineCharacter != null)
			{
				var visualNode = _spineCharacter;
				Color baseColor = _spineDefaultModulate;
				visualNode.Modulate = DamageFlashColor;
				ulong flashToken = ++_spineFlashToken;

				var tween = CreateTween();
				tween.TweenInterval(duration);
				tween.TweenCallback(Callable.From(() =>
				{
					if (!GodotObject.IsInstanceValid(visualNode)) return;
					if (flashToken != _spineFlashToken) return;
					visualNode.Modulate = baseColor;
				}));
			}

			if (FlashSpriteVisual && _sprite != null)
			{
				Color baseColor = _spriteDefaultModulate;
				_sprite.Modulate = DamageFlashColor;
				ulong flashToken = ++_spriteFlashToken;

				var tween = CreateTween();
				tween.TweenInterval(duration);
				Node2D targetNode = _sprite;
				tween.TweenCallback(Callable.From(() =>
				{
					if (!GodotObject.IsInstanceValid(targetNode)) return;
					if (flashToken != _spriteFlashToken) return;
					targetNode.Modulate = baseColor;
				}));
			}
		}

		/// <summary>对外请求翻转：锁朝向（<see cref="LockFacing"/>）时直接忽略。
		/// 真正应用朝向的是 <see cref="ApplyFacing"/>——初始朝向不走这道闸，
		/// 否则"锁朝向 + InitialFacingRight=false"会把初始朝向一起吞掉。</summary>
		public virtual void FlipFacing(bool faceRight)
		{
			if (LockFacing) return;
			ApplyFacing(faceRight);
		}

		private void ApplyFacing(bool faceRight)
		{
			if (FacingRight == faceRight) return;

			FacingRight = faceRight;
			
			float sign = faceRight ? 1.0f : -1.0f;
			if (FaceLeftByDefault) sign *= -1.0f;
			
			// Use GDScript helper to flip
			if (_spineHelper != null)
			{
				_spineHelper.Call("flip_facing", this, faceRight, FaceLeftByDefault);
			}
			// Legacy handling
			else if (_spineCharacter != null)
			{
				var scale = _spineCharacter.Scale;
				float absX = Mathf.Abs(scale.X);
				_spineCharacter.Scale = new Vector2(absX * sign, scale.Y);
			}

			if (_sprite != null)
			{
				var scale = _sprite.Scale;
				float absX = Mathf.Abs(scale.X);
				_sprite.Scale = new Vector2(absX * sign, scale.Y);
			}
		}
		
		public void ClampPositionToScreen(float margin = 50f, float bottomOffset = 150f)
		{
			//限制角色移动，代码已弃用 OvO
			// var screenSize = GetViewportRect().Size;
			 // GlobalPosition = new Vector2(
			 // Mathf.Clamp(GlobalPosition.X, margin, screenSize.X - margin),
			 // Mathf.Clamp(GlobalPosition.Y, margin, screenSize.Y - bottomOffset) 
			// );
		}

		protected void NotifyHealthChanged()
		{
			HealthChanged?.Invoke(CurrentHealth, MaxHealth);
		}

		/// <summary>
		/// 禁用身体与攻击等子节点的 CollisionShape2D；独立地面探针保留，用于尸体承托与坠落。
		/// </summary>
		public void DisableCollisionShape()
		{
			DisableCollisionShapeInNode(this);
		}

		private void DisableCollisionShapeInNode(Node node)
		{
			foreach (Node child in node.GetChildren())
			{
				if (child is Kuros.Environments.GroundContactSensor) continue;
				if (child is CollisionShape2D shape)
				{	
					//shape.Disabled = true;
					shape.SetDeferred(CollisionShape2D.PropertyName.Disabled, true);
				}

				// 递归处理所有子节点
				DisableCollisionShapeInNode(child);
			}
		}
	}
}
