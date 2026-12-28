using Godot;
using Kuros.Actors.Enemies;
using Kuros.Actors.Heroes.States;
using Kuros.Effects;
using Kuros.Core;
using Kuros.Scenes;

namespace Kuros.Actors.Enemies.Attacks
{
	/// <summary>
	/// Geisha 系闪现突刺（skill2 + skill2_2，A/B 共用）：Warmup 直接使用模板 WarmupDuration 作为 skill2 蓄力时长；
	/// 随后隐身（关碰撞、拒绝伤害）并让**攻击 Effects 中 OnWarmup 条目**生成的预警开始跟随玩家；
	/// 蓄力末尾 StealthFadeSeconds 内先做隐身淡出（modulate 渐到透明黑，正好在隐身帧消失），
	/// 现身时按 RevealFadeSeconds 淡入，
	/// 挂起 Warmup 持续 HoldSeconds（唯一的额外时间）；时间到锁定玩家当前位置、
	/// 按 BehindOffsetDistance 偏向玩家背后作为落点，预警停在落点，
	/// 进入 Active：瞬移到落点并面向玩家、现身、播 skill2_2，动画帧事件命中时在 Skill2HitArea 判定区造成伤害并眩晕 StunSeconds。
	/// 预警场景/视觉参数全部在 Effects 里配置（场景根需带 LandingIndicator 脚本），
	/// 本脚本只负责隐藏到蓄力结束、跟随玩家、锁定快照与销毁。
	/// </summary>
	public partial class EnemyE1GeishaFlashStrikeAttack : EnemyAttackTemplate
	{
		/// <summary>不做"玩家必须在近战盒内"的起手限制：蓄力后再瞬移突刺，起手时玩家可能很远。</summary>
		protected override void OnInitialized()
		{
			base.OnInitialized();
			SetPhysicsProcess(true);
		}
		/// <summary>隐身跟随玩家的持续时间；结束时锁定快照并进入 Active。
		/// 蓄力本身不再单独导出，直接用模板的 WarmupDuration。</summary>
		[Export(PropertyHint.Range, "0.1,10,0.05")] public float HoldSeconds { get; set; } = 2.0f;
		/// <summary>命中后玩家眩晕时长（写入 PlayerFrozenState）。</summary>
		[Export(PropertyHint.Range, "0.1,10,0.05")] public float StunSeconds { get; set; } = 2.0f;
		protected override float OnHitStunSeconds => Mathf.Max(StunSeconds, 0.1f);
		/// <summary>瞬移落点相对玩家背后方向的距离（世界像素）：方向取锁定快照时玩家的朝向。
		/// 0 = 落在玩家脚下（旧行为）。距离超出 Skill2HitArea 的实际覆盖范围会打不到玩家。</summary>
		[Export(PropertyHint.Range, "0,2000,1")] public float BehindOffsetDistance { get; set; } = 120f;

		[ExportGroup("Stealth")]
		[Export] public bool HideEnemyDuringHold { get; set; } = true;
		[Export] public bool DisableCollisionDuringHold { get; set; } = true;
		/// <summary>隐身淡出时长（秒）：在蓄力结束前本时长内 modulate 渐到透明黑 (0,0,0,0)，
		/// 恰好隐身帧消失。0 = 瞬时隐身。只影响视觉，隐身帧才开始拒绝伤害/关碰撞。</summary>
		[Export(PropertyHint.Range, "0,5,0.01")] public float StealthFadeSeconds { get; set; } = 0.5f;
		/// <summary>现身淡入时长（秒）：进 Active 时 modulate 从透明黑 (0,0,0,0) 渐变到不透明白 (1,1,1,1)。
		/// 0 = 瞬时现身。只影响视觉，碰撞/可受击在进 Active 时立即恢复。</summary>
		[Export(PropertyHint.Range, "0,5,0.01")] public float RevealFadeSeconds { get; set; } = 0.5f;
	

		private float _warmupElapsed;
		private bool _stealthStarted;
		private bool _stealthFadeStarted;
		private bool _fadingOut;
		private bool _warningFollows = true;
		private bool _snapshotLocked;
		private Vector2 _snapshot;
		private Node2D? _warning;
		private LandingIndicator? _landing;
		private bool _presenceHidden;
		private bool _collisionSaved;
		private uint _savedLayer;
		private uint _savedMask;
		private Tween? _fadeTween;
		private Color _presenceColor = Colors.White;

		private EnemyE1GeishaBase? Geisha => Enemy as EnemyE1GeishaBase;

		public override void _PhysicsProcess(double delta)
		{
			base._PhysicsProcess(delta);
			if (Enemy == null || CurrentPhase != EnemyAttackTemplate.AttackPhase.Warmup) return;

			_warmupElapsed += (float)delta * ActionRate;

			// 蓄力时长直接用模板 WarmupDuration：隐身在它走完时开始。
			float charge = Mathf.Max(WarmupDuration, 0.01f);

			// 隐身淡出：在 charge - StealthFadeSeconds 开始，渐到透明黑，正好在隐身帧消失。
			if (!_stealthFadeStarted && HideEnemyDuringHold && StealthFadeSeconds > 0f
				&& _warmupElapsed >= Mathf.Max(charge - StealthFadeSeconds, 0f))
			{
				_stealthFadeStarted = true;
				StartStealthFadeOut();
			}

			if (!_stealthStarted && _warmupElapsed >= charge)
				StartStealth();

			if (!_stealthStarted) return;

			FollowPlayerWithWarning();
			if (!_snapshotLocked &&
				_warmupElapsed >= charge + Mathf.Max(HoldSeconds, 0.01f))
			{
				LockSnapshot();
				ForceEnterActivePhase();
			}
		}

		protected override void OnWarmupStarted()
		{
			_presenceColor = Enemy.Modulate;
			// 先清空引用，再让基类按 OnWarmup 生成 Effects——新预警会在 OnAttackEffectSpawned 里被捕获。
			_warmupElapsed = 0f;
			_stealthStarted = false;
			_stealthFadeStarted = false;
			_warningFollows = true;
			_snapshotLocked = false;
			_snapshot = Vector2.Zero;
			_warning = null;
			_landing = null;
			base.OnWarmupStarted();
		}

		/// <summary>捕获 Effects 中 OnWarmup 生成的预警（场景根带 LandingIndicator）：先隐藏，等蓄力结束再开始。</summary>
		protected override void OnAttackEffectSpawned(Node2D effect, AttackEffectEntry? entry)
		{
			base.OnAttackEffectSpawned(effect, entry);
			if (_warning != null) return;
			if (entry == null || entry.SpawnTiming != EffectSpawnTiming.OnWarmup) return;

			var landing = effect as LandingIndicator ?? effect.GetNodeOrNull<LandingIndicator>(".");
			if (landing == null) return;

			_warning = effect;
			_landing = landing;
			effect.Visible = false;
		}

		/// <summary>Warmup 由本攻击自己计时（蓄力 + 隐身跟随），不让基类按 WarmupDuration 自动进 Active。</summary>
		protected override bool ShouldHoldWarmupPhase() => true;

		protected override void OnActivePhase()
		{
			base.OnActivePhase();

			if (!_snapshotLocked) LockSnapshot();
			if (Enemy != null)
			{
				Enemy.GlobalPosition = _snapshot;
				Enemy.Velocity = Vector2.Zero;
				// 出现在玩家背后时转向面向玩家，避免背对出招
				if (IsInstanceValid(Enemy.CombatTarget))
					Enemy.FlipFacing(Enemy.AimPosition.X >= Enemy.GlobalPosition.X);
				Enemy.ForceUpdateTransform();
			}
			RestorePresence(fadeIn: true);
		}

		protected override void OnAnimationHit()
		{
			base.OnAnimationHit();
			if (Enemy.CombatProfile == null) TryStunPlayer();
		}

		protected override void OnAttackFinished()
		{
			RestorePresence();
			FreeWarning();
			base.OnAttackFinished();
		}

		public override void _ExitTree()
		{
			RestorePresence();
			FreeWarning();
			base._ExitTree();
		}

		private void StartStealth()
		{
			_stealthStarted = true;

			if (Enemy != null && HideEnemyDuringHold)
			{
				KillFadeTween();
				Enemy.Visible = false;
				_presenceHidden = true;
			}
			Geisha?.SetStealthed(true);

			if (DisableCollisionDuringHold && Enemy != null && !_collisionSaved)
			{
				_savedLayer = Enemy.CollisionLayer;
				_savedMask = Enemy.CollisionMask;
				_collisionSaved = true;
				Enemy.SetDeferred(CollisionObject2D.PropertyName.CollisionLayer, 0u);
				Enemy.SetDeferred(CollisionObject2D.PropertyName.CollisionMask, 0u);
			}

			StartWarning();
		}

		/// <summary>蓄力结束后让 Effects 里的预警现身、定位到玩家脚下并开始缩圈。</summary>
		private void StartWarning()
		{
			if (_warning == null || !IsInstanceValid(_warning)) return;
			if (!IsInstanceValid(Enemy.CombatTarget)) return;

			_warning.Visible = true;
			_warning.GlobalPosition = Enemy.AimPosition;

			if (_landing != null && IsInstanceValid(_landing))
			{
				_landing.WarningDuration = Mathf.Max(HoldSeconds, 0.1f);
				_landing.Start();
			}
		}

		private void FollowPlayerWithWarning()
		{
			if (!_warningFollows || _warning == null || !IsInstanceValid(_warning)) return;
			if (!IsInstanceValid(Enemy.CombatTarget)) return;
			_warning.GlobalPosition = Enemy.AimPosition;
		}

		private void LockSnapshot()
		{
			if (_snapshotLocked) return;
			var target = Enemy.CombatTarget;
			if (IsInstanceValid(target))
			{
				bool facingRight = target switch
				{
					Kuros.Fx.IFacingDirectional facing => facing.FacingRight,
					GameActor actor => actor.FacingRight,
					_ => Enemy.FacingRight
				};
				Vector2 behind = facingRight ? Vector2.Left : Vector2.Right;
				_snapshot = target!.GlobalPosition + behind * BehindOffsetDistance;
				if (Enemy.CombatProfile != null && (!RoomScope2D.TryResolveMember(Enemy, out var room)
					|| room != null && !room.Contains(_snapshot)))
					_snapshot = target.GlobalPosition;
			}
			else
			{
				_snapshot = Enemy?.GlobalPosition ?? Vector2.Zero;
			}
			if (Enemy != null)
				_snapshot = GeishaReplicaLanding.Resolve(Enemy, _snapshot,
					_collisionSaved ? _savedMask : Enemy.CollisionMask, alongPath: false);
			_snapshotLocked = true;
			_warningFollows = false;

			// 预警停在实际落点（玩家背后），而不是玩家脚下
			if (_warning != null && IsInstanceValid(_warning))
				_warning.GlobalPosition = _snapshot;
		}

		private void TryStunPlayer()
		{
			if (Player == null || !IsInstanceValid(Player)) return;
			if (DamageArea == null || !Player.IsHitByArea(DamageArea)) return;

			var frozen = Player.StateMachine?.GetNodeOrNull<PlayerFrozenState>("Frozen");
			if (frozen == null) return;
			frozen.FrozenDuration = OnHitStunSeconds;
			Player.StateMachine?.ChangeState("Frozen");
		}

		private void RestorePresence(bool fadeIn = false)
		{
			if (Enemy != null && IsInstanceValid(Enemy))
			{
				if (_presenceHidden)
				{
					Enemy.Visible = true;
					if (fadeIn && RevealFadeSeconds > 0f)
						StartRevealFade();
					else
						SnapRevealPresence();
				}
				else if (_fadingOut)
				{
					// 淡出还没完成就被打断/取消：恢复成完全不透明，避免隐身没开始人却淡没了
					SnapRevealPresence();
				}
				if (_collisionSaved)
				{
					// 同一物理步内，后一具背刺必须查到已经落地的前一具。
					if (fadeIn && Enemy.CombatProfile?.SolidReplica == true)
					{
						Enemy.CollisionLayer = _savedLayer;
						Enemy.CollisionMask = _savedMask;
					}
					else
					{
						Enemy.SetDeferred(CollisionObject2D.PropertyName.CollisionLayer, _savedLayer);
						Enemy.SetDeferred(CollisionObject2D.PropertyName.CollisionMask, _savedMask);
					}
					_collisionSaved = false;
				}
			}
			_presenceHidden = false;
			_fadingOut = false;
			Geisha?.SetStealthed(false);
		}

		/// <summary>隐身淡出：modulate 从当前值渐变到透明黑 (0,0,0,0)，在隐身帧前完成。只影响视觉。</summary>
		private void StartStealthFadeOut()
		{
			if (Enemy == null || !IsInstanceValid(Enemy)) return;
			KillFadeTween();
			_fadingOut = true;
			_fadeTween = Enemy.CreateTween().SetSpeedScale(ActionRate);
			_fadeTween.TweenProperty(Enemy, "modulate", new Color(0f, 0f, 0f, 0f), Mathf.Max(StealthFadeSeconds, 0.01f));
		}

		/// <summary>现身淡入时恢复本次隐身前的颜色，保留友军标识。</summary>
		private void StartRevealFade()
		{
			if (Enemy == null || !IsInstanceValid(Enemy)) return;
			KillFadeTween();
			_fadingOut = false;
			Enemy.Modulate = new Color(0f, 0f, 0f, 0f);
			_fadeTween = Enemy.CreateTween().SetSpeedScale(ActionRate);
			_fadeTween.TweenProperty(Enemy, "modulate", _presenceColor, Mathf.Max(RevealFadeSeconds, 0.01f));
		}

		/// <summary>打断或退出时停止淡出并恢复原色，避免停在半透明或隐形。</summary>
		private void SnapRevealPresence()
		{
			KillFadeTween();
			_fadingOut = false;
			if (Enemy != null && IsInstanceValid(Enemy)) Enemy.Modulate = _presenceColor;
		}

		private void KillFadeTween()
		{
			if (_fadeTween != null && GodotObject.IsInstanceValid(_fadeTween)) _fadeTween.Kill();
			_fadeTween = null;
		}

		private void FreeWarning()
		{
			if (_warning != null && IsInstanceValid(_warning) && !_warning.IsQueuedForDeletion())
				_warning.QueueFree();
			_warning = null;
			_landing = null;
		}
	}
}
