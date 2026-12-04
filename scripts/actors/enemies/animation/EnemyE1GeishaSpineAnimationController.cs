using System;
using Godot;
using Kuros.Actors.Enemies;
using Kuros.Actors.Enemies.Attacks;

namespace Kuros.Actors.Enemies.Animation
{
	/// <summary>
	/// Geisha 系双形态动画控制器（A/B 共用）：按本体 CurrentForm 选片（part2 DownForm 同款思路）。
	/// 人形态：idle / walk / hit / stun；蜘蛛形态：1(idle_stun) / walk_trans / hit_trans / stun_trans。
	/// Transform 播一次 trans；DashBack 播一次 skill1；Attack 状态按"当前招 + 相位"选片：
	/// Attack→attack、Skill3→skill3、Skill2（Warmup→skill2 / 其余→skill2_2）。
	/// 同时订阅 SpineController 的 hit_received：仅把本次攻击实际在播片子的 hit 事件转发给
	/// TriggerAnimationHit（attack / skill2_2 / skill3 的帧事件伤害链）。
	/// </summary>
	public partial class EnemyE1GeishaSpineAnimationController : EnemySpineAnimationController
	{
		[ExportGroup("Human")]
		[Export] public string IdleAnimation = "idle";
		[Export] public string WalkAnimation = "walk";
		[Export] public string HitAnimation = "hit";
		[Export] public string StunAnimation = "stun";

		[ExportGroup("Spider")]
		[Export] public string SpiderIdleAnimation = "idle_trans";
		/// <summary>骨架里没有 SpiderIdleAnimation 时的回退片（默认 walk_trans），
		/// 避免每帧播放失败重试、蜘蛛待机丢动画。</summary>
		[Export] public string SpiderIdleFallbackAnimation = "walk_trans";
		[Export] public string SpiderWalkAnimation = "walk_trans";
		[Export] public string SpiderHitAnimation = "hit_trans";
		[Export] public string SpiderStunAnimation = "stun_trans";

		[ExportGroup("Shared / Combat")]
		/// <summary>人 → 蜘蛛过渡（只播一次，时长与 Transform 状态对齐）。</summary>
		[Export] public string TransformAnimation = "trans";
		[Export] public string AttackAnimation = "attack";
		[Export] public string Skill1Animation = "skill1";
		[Export] public string Skill2Animation = "skill2";
		[Export] public string Skill2ActiveAnimation = "skill2_2";
		[Export] public string Skill3Animation = "skill3";
		[Export] public string DieAnimation = "death";

		[ExportGroup("Hit Events")]
		/// <summary>攻击控制器路径（相对敌人根节点），用于解析当前在跑的招与相位。</summary>
		[Export] public NodePath AttackControllerPath { get; set; } = new("StateMachine/Attack/AttackController");

		private EnemyAttackController? _attackController;
		private Node? _spineControllerNode;
		private Callable _spineHitCallable;
		private bool _spineHitSubscribed;
		private readonly StringComparison _comparison = StringComparison.OrdinalIgnoreCase;

		public override void _Ready()
		{
			if (string.IsNullOrEmpty(DefaultLoopAnimation))
				DefaultLoopAnimation = IdleAnimation;
			base._Ready();
		}

		protected override void OnControllerReady()
		{
			base.OnControllerReady();
			ResolveAttackController();
			EnsureSpineHitSubscription();
		}

		public override void _ExitTree()
		{
			UnsubscribeSpineHit();
			base._ExitTree();
		}

		protected override float GetPreferredMixDuration() => AttackMixDuration;

		public override void _Process(double delta)
		{
			base._Process(delta);
			UpdateAnimation();
		}

		private bool SpiderForm => Enemy is EnemyE1GeishaBase { CurrentForm: GeishaForm.Spider };

		private string PickForm(string human, string spider) => SpiderForm ? spider : human;

		private void UpdateAnimation()
		{
			if (Enemy?.StateMachine?.CurrentState == null)
			{
				PlayIdle();
				return;
			}

			switch (Enemy.StateMachine.CurrentState.Name)
			{
				case "Transform":
					PlayOnceIfNeeded("Transform", TransformAnimation, AttackMixDuration);
					break;
				case "DashBack":
					PlayOnceIfNeeded("DashBack", Skill1Animation, AttackMixDuration);
					break;
				case "Walk":
					PlayLoopIfNeeded("Walk", PickForm(WalkAnimation, SpiderWalkAnimation), WalkMixDuration);
					break;
				case "Hit":
					DriveHitPhaseAnimation(PickForm(HitAnimation, SpiderHitAnimation), HitMixDuration);
					break;
				case "Frozen":
					PlayLoopIfNeeded("Frozen", PickForm(StunAnimation, SpiderStunAnimation), HitMixDuration);
					break;
				case "Dying":
					PlayOnceIfNeeded("Die", DieAnimation, DieMixDuration);
					break;
				case "Dead":
					PlayEmptyIfNeeded();
					break;
				case "Attack":
					HandleAttackAnimations();
					break;
				default:
					PlayIdle();
					break;
			}
		}

		private void HandleAttackAnimations()
		{
			var attack = ResolveRunningAttack();
			if (attack == null)
			{
				PlayIdle();
				return;
			}

			switch (attack.AttackName)
			{
				case "Attack":
					PlayOnceIfNeeded("Attack:Attack", AttackAnimation, AttackMixDuration);
					break;
				case "Skill3":
					PlayOnceIfNeeded("Attack:Skill3", Skill3Animation, AttackMixDuration);
					break;
				case "Skill2":
					if (attack.CurrentPhase == EnemyAttackTemplate.AttackPhase.Warmup)
						PlayOnceIfNeeded("Attack:Skill2:Warmup", Skill2Animation, AttackMixDuration);
					else
						PlayOnceIfNeeded("Attack:Skill2:Active", Skill2ActiveAnimation, AttackMixDuration);
					break;
				default:
					PlayIdle();
					break;
			}
		}

		private bool? _spiderIdleClipSupported;

		private void PlayIdle()
		{
			if (!SpiderForm)
			{
				PlayLoopIfNeeded("Idle", IdleAnimation, IdleMixDuration);
				return;
			}

			// 骨架还没导出 idle_trans 时回退（如 walk_trans），导出后无需改场景自动生效。
			_spiderIdleClipSupported ??= SpineHasAnimation(SpiderIdleAnimation);
			if (_spiderIdleClipSupported == false && !string.IsNullOrEmpty(SpiderIdleFallbackAnimation))
			{
				PlayLoopIfNeeded("IdleSpiderFallback", SpiderIdleFallbackAnimation, IdleMixDuration);
				return;
			}
			PlayLoopIfNeeded("IdleSpider", SpiderIdleAnimation, IdleMixDuration);
		}

		private EnemyAttackController? ResolveAttackController()
		{
			if (_attackController != null && IsInstanceValid(_attackController))
				return _attackController;
			if (AttackControllerPath.IsEmpty || Enemy == null)
				return null;
			_attackController = Enemy.GetNodeOrNull<EnemyAttackController>(AttackControllerPath);
			return _attackController;
		}

		private EnemyAttackTemplate? ResolveRunningAttack()
		{
			var controller = ResolveAttackController();
			if (controller == null) return null;
			foreach (var child in controller.GetChildren())
				if (child is EnemyAttackTemplate template && template.IsRunning)
					return template;
			return null;
		}

		/// <summary>本次攻击应该从哪支片收 hit 事件：attack / skill2_2（Active 之后）/ skill3；其它返回空。</summary>
		private string ResolveExpectedHitAnimation(EnemyAttackTemplate attack)
		{
			return attack.AttackName switch
			{
				"Attack" => AttackAnimation,
				"Skill3" => Skill3Animation,
				"Skill2" when attack.CurrentPhase != EnemyAttackTemplate.AttackPhase.Warmup => Skill2ActiveAnimation,
				_ => string.Empty,
			};
		}

		/// <summary>订阅主 SpineSprite（SpineController.gd）的 hit_received；找不到信号时静默跳过。</summary>
		private void EnsureSpineHitSubscription()
		{
			if (_spineHitSubscribed || SpineSpritePath.IsEmpty) return;

			_spineControllerNode = GetNodeOrNull(SpineSpritePath) ?? Enemy?.GetNodeOrNull(SpineSpritePath);
			if (_spineControllerNode == null || !_spineControllerNode.HasSignal("hit_received"))
			{
				_spineControllerNode = null;
				return;
			}

			_spineHitCallable = Callable.From<int, string>(OnSpineHitReceived);
			_spineControllerNode.Connect("hit_received", _spineHitCallable);
			_spineHitSubscribed = true;
		}

		private void UnsubscribeSpineHit()
		{
			if (!_spineHitSubscribed || _spineControllerNode == null)
			{
				_spineHitSubscribed = false;
				_spineControllerNode = null;
				return;
			}

			if (GodotObject.IsInstanceValid(_spineControllerNode)
				&& _spineControllerNode.IsConnected("hit_received", _spineHitCallable))
				_spineControllerNode.Disconnect("hit_received", _spineHitCallable);

			_spineHitSubscribed = false;
			_spineControllerNode = null;
		}

		private void OnSpineHitReceived(int hitStep, string animationName)
		{
			if (Enemy?.StateMachine?.CurrentState?.Name != "Attack") return;

			var attack = ResolveRunningAttack();
			if (attack == null) return;

			string expected = ResolveExpectedHitAnimation(attack);
			if (string.IsNullOrEmpty(expected)) return;
			if (!string.Equals(animationName, expected, _comparison)) return;

			attack.TriggerAnimationHit();
		}
	}
}
