using Godot;
using System;
using Kuros.Core;
using Kuros.Actors.Enemies;
using Kuros.Items.Attributes;
using Kuros.Utils;

namespace Kuros.Actors.Heroes
{
	/// <summary>
	/// 主角色控制器，用于控制带有 SpineSprite 动画的 CharacterBody2D 角色
	/// 与 StateMachine 协同工作，集成 WeaponSkillController 功能
	/// 继承自 SamplePlayer 以确保敌人能够正确检测和攻击
	/// </summary>
	public partial class MainCharacter : SamplePlayer
	{
	[ExportCategory("Animation")]
	[Export] public string IdleAnimationName { get; set; } = "idle";
	[Export] public string WalkAnimationName { get; set; } = "walk";
	[Export] public string RunAnimationName { get; set; } = "run";
	[Export] public string DashAnimationName { get; set; } = "dash";
	[Export] public string DashBackAnimationName { get; set; } = "backdash";
	[Export] public string AttackAnimationName { get; set; } = "attack";
	[Export] public string IdleHoldingAnimationName { get; set; } = "idle_holding_item";
	[Export] public string RunHoldingAnimationName { get; set; } = "run_holding_item";
	[Export] public float WalkAnimationSpeed { get; set; } = 1.5f;
	[Export] public float RunAnimationSpeed { get; set; } = 2.0f;
	[Export] public float RunSpeedMultiplier { get; set; } = 2.0f; // 跑步速度倍数
	[Export] public float AnimationMixDuration { get; set; } = 0.1f; // 动画混合时长

	[ExportCategory("Combat")]
	[Export] public new Area2D AttackArea { get; private set; } = null!;

	[ExportCategory("Input")]
	[Export] public string MoveLeftAction { get; set; } = "move_left";
	[Export] public string MoveRightAction { get; set; } = "move_right";
	[Export] public string MoveForwardAction { get; set; } = "move_forward";
	[Export] public string MoveBackAction { get; set; } = "move_back";
	[Export] public string AttackAction { get; set; } = "attack";
	[Export] public string RunAction { get; set; } = "run";

	[ExportCategory("Combat/Invincible Frames")]
	[Export] public bool EnableHitInvincibility { get; set; } = true;
	[Export(PropertyHint.Range, "0,5,0.01,or_greater")] public float HitInvincibilityDuration { get; set; } = 1.0f;
	[Export] public bool EnableInvincibleFlash { get; set; } = true;
	[Export(PropertyHint.Range, "0,1,0.01")] public float InvincibleFlashMinAlpha { get; set; } = 0.35f;
	[Export(PropertyHint.Range, "0,60,0.1,or_greater")] public float InvincibleFlashSpeed { get; set; } = 18.0f;

	private CanvasItem? _backAttachment;
	private string _currentAnimation = string.Empty;
	/// <summary>当前正在播放的 Spine 动画名（供外部判断是否已在该动画，避免重复重播）。</summary>
	public string CurrentAnimationName => _currentAnimation;
	/// <summary>当前 Spine 动画的播放时间（秒）——供切换动画时保持时间轴位置（hit 帧不因切换丢失）。</summary>
	public float CurrentAnimationTime
	{
		get
		{
			if (!IsInstanceValid(_spineCharacter)) return 0f;
			var result = _spineCharacter.Call("get_track_time");
			return result.AsSingle();
		}
	}
	private float _hitInvincibilityRemaining = 0.0f;
	private float _invincibleFlashElapsed = 0.0f;
	private float? _beforeFlashAlpha;
	private bool _pendingHitKnockback;

	public bool IsHitInvincible => _hitInvincibilityRemaining > 0.0f;

	public override void _Ready()
	{
		// GameActor 在启动状态机前已解析主骨架，初始 Idle 与后续攻击使用同一实例。
		base._Ready();
		AddToGroup("player");

		// 尝试查找 AttackArea
		if (AttackArea == null)
		{
			AttackArea = GetNodeOrNull<Area2D>("AttackArea");
		}
		if (_spineCharacter?.Get("back_attachment").AsGodotObject() is CanvasItem attachment
			&& _spineCharacter.IsAncestorOf(attachment))
			_backAttachment = attachment;

		// 检查并验证组件初始化
		ValidateComponents();

		// 检查状态机是否正确初始化
		if (StateMachine == null)
		{
			GD.PushError($"[{Name}] StateMachine 未找到！请确保场景中有 StateMachine 子节点。");
		}
		else if (StateMachine.CurrentState == null)
		{
			GD.PushWarning($"[{Name}] StateMachine 当前状态为 null，请确保 InitialState 已设置。");
		}
		else
		{
			GD.Print($"[{Name}] StateMachine 初始化成功，当前状态: {StateMachine.CurrentState.Name}");
		}

		// 状态机会在进入 Idle 状态时播放待机动画
		// 这里不需要手动播放，让状态机管理
		UpdateBackAttachmentVisibility();
	}

	/// <summary>
	/// 验证组件是否正确初始化
	/// </summary>
	private void ValidateComponents()
	{
		// 检查 InventoryComponent
		if (InventoryComponent == null)
		{
			//GD.PushWarning($"[{Name}] InventoryComponent 未找到！请确保场景中有 'Inventory' 子节点（PlayerInventoryComponent）。");
		}
		else
		{
			//GD.Print($"[{Name}] InventoryComponent 初始化成功: {InventoryComponent.Name}");
		}

		// 检查 WeaponSkillController
		if (WeaponSkillController == null)
		{
			//GD.PushWarning($"[{Name}] WeaponSkillController 未找到！");
		}
		else
		{
			//GD.Print($"[{Name}] WeaponSkillController 初始化成功: {WeaponSkillController.Name}");
		}

		// 检查 PlayerItemInteractionComponent
		var itemInteraction = GetNodeOrNull<PlayerItemInteractionComponent>("ItemInteraction");
		if (itemInteraction == null)
		{
			//GD.PushWarning($"[{Name}] PlayerItemInteractionComponent 未找到！请确保场景中有 'ItemInteraction' 子节点。");
		}
		else
		{
			//GD.Print($"[{Name}] PlayerItemInteractionComponent 初始化成功: {itemInteraction.Name}");
		}
	}


	// 注意：需要保留 _UnhandledInput 来调用基类方法，让状态机处理输入
	// StateMachine 会自动调用 _PhysicsProcess 和 _UnhandledInput
	public override void _UnhandledInput(InputEvent @event)
	{
		// 调用基类方法，让 SamplePlayer 处理快捷栏切换等输入
		// 然后 SamplePlayer 会调用 base._UnhandledInput，让状态机处理攻击等输入
		base._UnhandledInput(@event);
	}

	public override void _Process(double delta)
	{
		base._Process(delta);
		UpdateHitInvincibility(delta);
		UpdateBackAttachmentVisibility();
	}

	private void UpdateBackAttachmentVisibility(string? stateOrAnimationName = null)
	{
		if (!IsInstanceValid(_backAttachment)) return;

		string currentName = string.IsNullOrWhiteSpace(stateOrAnimationName)
			? StateMachine?.CurrentState?.Name ?? string.Empty
			: stateOrAnimationName;

		bool shouldShow = ShouldShowBackAttachment(currentName);
		if (_backAttachment.Visible == shouldShow)
		{
			return;
		}

		_backAttachment.Visible = shouldShow;
	}

	private bool ShouldShowBackAttachment(string? stateOrAnimationName)
	{
		if (string.IsNullOrWhiteSpace(stateOrAnimationName))
		{
			return false;
		}

		return stateOrAnimationName.Equals("Idle", StringComparison.OrdinalIgnoreCase)
			|| stateOrAnimationName.Equals("Walk", StringComparison.OrdinalIgnoreCase)
			|| stateOrAnimationName.Equals("Run", StringComparison.OrdinalIgnoreCase)
			|| stateOrAnimationName.Equals("Stun", StringComparison.OrdinalIgnoreCase)
			|| stateOrAnimationName.Equals("Hit", StringComparison.OrdinalIgnoreCase)
			|| stateOrAnimationName.Equals("Frozen", StringComparison.OrdinalIgnoreCase)
			|| stateOrAnimationName.Equals(IdleAnimationName, StringComparison.OrdinalIgnoreCase)
			|| stateOrAnimationName.Equals(WalkAnimationName, StringComparison.OrdinalIgnoreCase)
			|| stateOrAnimationName.Equals(RunAnimationName, StringComparison.OrdinalIgnoreCase)
			|| stateOrAnimationName.Equals("IdleHolding", StringComparison.OrdinalIgnoreCase)
			|| stateOrAnimationName.Equals("RunHolding", StringComparison.OrdinalIgnoreCase)
			|| stateOrAnimationName.Equals("Throw", StringComparison.OrdinalIgnoreCase)
			|| stateOrAnimationName.Equals("Dash", StringComparison.OrdinalIgnoreCase);
	}

		/// <summary>
		/// 播放 Spine 动画（供状态机调用）
		/// 这个方法会被状态机状态调用，替代 AnimationPlayer
		/// </summary>
		/// <param name="animName">动画名称</param>
		/// <param name="loop">是否循环</param>
		/// <param name="timeScale">时间缩放（播放速度）</param>
		public void PlaySpineAnimation(string animName, bool loop = true, float timeScale = 1.0f)
		{
			// 如果 SpineController 未初始化，跳过
			if (!IsInstanceValid(_spineCharacter))
			{
				GD.PushWarning($"[{Name}] SpineController 未初始化，无法播放动画: {animName}");
				return;
			}

			// 对于非循环动画（如攻击），即使名称相同也强制播放
			// 对于循环动画，如果已经在播放则跳过（避免重复播放）
			if (loop && _currentAnimation == animName)
			{
				return;
			}

			_currentAnimation = animName;
			UpdateBackAttachmentVisibility(animName);

			_spineCharacter.Call("play", animName, loop, AnimationMixDuration, timeScale);
		}

		/// <summary>
		/// 从指定时间点播放 Spine 动画（跳帧）。
		/// </summary>
		/// <param name="animName">动画名称</param>
		/// <param name="startTime">起始时间（秒），从该时间点继续播放</param>
		/// <param name="loop">是否循环</param>
		/// <param name="timeScale">时间缩放</param>
		public void PlaySpineAnimationFrom(string animName, float startTime, bool loop = false, float timeScale = 1.0f)
		{
			if (!IsInstanceValid(_spineCharacter))
			{
				GD.PushWarning($"[{Name}] SpineController 未初始化，无法播放动画: {animName}");
				return;
			}

			_currentAnimation = animName;
			UpdateBackAttachmentVisibility(animName);

			_spineCharacter.Call("play_from", animName, startTime, loop, AnimationMixDuration, timeScale);
		}

		public Node? GetSpineControllerNode()
		{
			return _spineCharacter;
		}

		/// <summary>
		/// 动态修改当前 Spine 动画的播放速度，无需重启动画。
		/// </summary>
		public void SetSpineAnimationSpeed(float timeScale)
		{
			if (_spineCharacter == null || !IsInstanceValid(_spineCharacter))
				return;

			if (_spineCharacter.HasMethod("change_time_scale"))
			{
				_spineCharacter.Call("change_time_scale", timeScale);
			}
		}

		/// <summary>
		/// 执行攻击检测（集成 WeaponSkillController）
		/// 这个方法会被 PlayerAttackTemplate 或状态机调用
		/// </summary>
		public new void PerformAttackCheck()
		{
			if (ResolveAttackAreaForHitDetection() == null)
			{
				// GD.PushWarning($"[{Name}] AttackArea 未设置，无法执行攻击检测");
				return;
			}

			float baseDamage = AttackDamage;
			if (InventoryComponent != null)
			{
				baseDamage += InventoryComponent.GetSelectedAttributeValue(ItemAttributeIds.AttackPower, 0f);
			}
			// 基础伤害倍率（构筑效果如"空载增幅"写入;作用于总基础伤害,技能倍率之前）
			baseDamage *= BasicAttackMultiplier;

			if (WeaponSkillController != null)
			{
				baseDamage = WeaponSkillController.ModifyAttackDamage(baseDamage);
			}

			// int loggedDamage = Mathf.Max(0, Mathf.RoundToInt(baseDamage));
			int hitCount = ApplyDamageWithArea(baseDamage, null);

			// if (hitCount == 0)
			// {
			// 	GameLogger.Info(nameof(MainCharacter), "未击中任何敌人");
			// }
		}

	public override void ApplyKnockback(Vector2 direction, float speed)
	{
		if (!IsFalling) base.ApplyKnockback(direction, speed);
	}

	public override void ApplyKnockbackDisplacement(Vector2 direction, float distance, float duration)
	{
		if (!IsFalling) base.ApplyKnockbackDisplacement(direction, distance, duration);
	}

	public override bool CanBeAffected(Kuros.Core.Effects.ActorEffect? effect)
		=> !IsFalling && base.CanBeAffected(effect);

	/// <summary>仅 Fall 状态能结算，不触发普通受击反应。</summary>
	public void ApplyFallDamage(float ratio)
	{
		if (!IsFalling || ratio <= 0) return;
		ApplyEnvironmentalFallDamage(Mathf.Max(1, Mathf.CeilToInt(MaxHealth * Mathf.Clamp(ratio, 0, 1))));
		UpdateStatsUI();
	}

	public override bool TakeDamage(int damage, Vector2? attackOrigin = null, GameActor? attacker = null, Kuros.Core.Events.DamageSource damageSource = Kuros.Core.Events.DamageSource.DirectAttack, bool bypassMergeWindow = false)
	{
		if (damage > 0 && IsHitInvincible && !IsDeathSequenceActive && !IsDead)
		{
			// 无敌帧期间完全忽略受击：不掉血、不击退、不进入受击反应。
			// 注意：不清零 Velocity，避免抹掉触发无敌的那次击退所赋予的速度。
			_pendingHitKnockback = false;
			GameLogger.Info(nameof(MainCharacter), $"{Name} is invincible and ignored incoming damage/knockback.");
			return false;
		}

		// 用基类返回值判断伤害是否被接受（合并窗口下扣血延迟到窗口到期结算，
		// 不能用 CurrentHealth 前后比较——恒为相等会吞掉击退标记）
		bool dealt = base.TakeDamage(damage, attackOrigin, attacker, damageSource, bypassMergeWindow);
		// IgnoreHitStateOnDamage（如齿轮关节 buff）时连击退一起抑制：
		// 敌人击退依赖 ConsumePendingHitKnockback，保留标记会导致不打断攻击却仍被击退
		_pendingHitKnockback = dealt && !IsDowned && !IgnoreHitStateOnDamage;
		// 状态机会处理受伤状态切换，不需要额外逻辑
		return dealt;
	}

	public bool ConsumePendingHitKnockback()
	{
		if (!_pendingHitKnockback)
		{
			return false;
		}

		_pendingHitKnockback = false;
		return true;
	}

	/// <summary>这一下命中是否允许被击退（**只读、不消费**）：给"要不要顺带做外部位移"的攻击方读
	/// （如 BoomDmgEffect 的冰冻位移分支）。真正施加击退时由 <see cref="AllowsKnockback"/> 消费。</summary>
	public bool HasPendingHitKnockback => _pendingHitKnockback;

	/// <summary>击退放行钩子（EFFECT_STANDARD.md 第四条）：玩家只有"刚结算的这次伤害允许被击退"时
	/// 才推得动。无敌帧 / 护盾完全格挡 / IgnoreHitStateOnDamage 都是 false。
	/// 攻击方一律直接调 <c>ApplyKnockbackDisplacement</c>，不要再自己判断无敌帧。</summary>
	protected override bool AllowsKnockback() => ConsumePendingHitKnockback();

	public void StartHitInvincibility(float durationOverride = -1.0f)
	{
		if (!EnableHitInvincibility || IsDeathSequenceActive || IsDead)
		{
			return;
		}

		float duration = durationOverride >= 0.0f ? durationOverride : HitInvincibilityDuration;
		_hitInvincibilityRemaining = Mathf.Max(0.0f, duration);
		_invincibleFlashElapsed = 0.0f;

		if (!EnableInvincibleFlash || _hitInvincibilityRemaining <= 0.0f)
		{
			RestoreInvincibleFlash();
			return;
		}

		ApplyInvincibleFlashAlpha(InvincibleFlashMinAlpha);
	}

	public void ClearHitInvincibility()
	{
		_hitInvincibilityRemaining = 0.0f;
		_invincibleFlashElapsed = 0.0f;
		_pendingHitKnockback = false;
		RestoreInvincibleFlash();
	}

	private void UpdateHitInvincibility(double delta)
	{
		if (_hitInvincibilityRemaining <= 0.0f)
		{
			return;
		}

		_hitInvincibilityRemaining = Mathf.Max(0.0f, _hitInvincibilityRemaining - (float)delta);

		if (EnableInvincibleFlash)
		{
			_invincibleFlashElapsed += (float)delta * InvincibleFlashSpeed;
			float pulse = (Mathf.Sin(_invincibleFlashElapsed) + 1.0f) * 0.5f;
			float alpha = Mathf.Lerp(InvincibleFlashMinAlpha, 1.0f, pulse);
			ApplyInvincibleFlashAlpha(alpha);
		}

		if (_hitInvincibilityRemaining <= 0.0f)
		{
			RestoreInvincibleFlash();
		}
	}

	private void ApplyInvincibleFlashAlpha(float alpha)
	{
		// 只调合成结果的透明度，避免 Spine 各部件相互透出，也不覆盖主骨架的受击闪白。
		if (!IsInstanceValid(VisualGroup) || !IsAncestorOf(VisualGroup)) return;
		var color = VisualGroup.SelfModulate;
		_beforeFlashAlpha ??= color.A;
		color.A = _beforeFlashAlpha.Value * Mathf.Clamp(alpha, 0.0f, 1.0f);
		VisualGroup.SelfModulate = color;
	}

	private void RestoreInvincibleFlash()
	{
		if (_beforeFlashAlpha is not float alpha) return;
		_beforeFlashAlpha = null;
		if (!IsInstanceValid(VisualGroup) || !IsAncestorOf(VisualGroup)) return;
		var color = VisualGroup.SelfModulate;
		color.A = alpha;
		VisualGroup.SelfModulate = color;
	}

	/// <summary>开关投掷指示器（ThrowCoreEffect 调用）。</summary>
	public void EnableThrowIndicator(bool enable)
	{
		var indicator = GetThrowIndicatorNode();
		if (indicator != null && IsInstanceValid(indicator))
			((CanvasItem)indicator).Visible = enable;
	}

	/// <summary>获取投掷指示器节点。</summary>
	public Node? GetThrowIndicatorNode()
	{
		return GetNodeOrNull("ThrowTrajectoryPreview");
	}

	protected override void OnDeathFinalized()
		{
			ClearHitInvincibility();
			EffectController?.ClearAll();
			GameLogger.Warn(nameof(MainCharacter), "角色死亡！");
			// 可以在这里添加游戏结束逻辑
			// GetTree().ReloadCurrentScene();
		}
	}
}
