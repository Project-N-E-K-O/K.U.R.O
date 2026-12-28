using Godot;
using Kuros.Actors.Enemies.Attacks;
using Kuros.Actors.Enemies.States;
using Kuros.Core.Effects;
using System.Linq;

namespace Kuros.Actors.Enemies
{
	/// <summary>
	/// 守翼时按战斗房的炮位配置回防。进核心或独立部署时继续使用原来的轨道间距。
	/// </summary>
	[GlobalClass]
	public partial class EnemyF1RogueAICannon : EnemyF1RogueAITurret
	{
		public override bool SupportsCombatProfile => true;
		internal CannonGuardAttackController? GuardAttacks => Attacks as CannonGuardAttackController;
		internal CannonSalvoTargets? WingTargets { get; private set; }
		internal override Node2D? PostAim => AtWingPost ? WingTargets?.BeltEdge : null;
		internal bool OnBeltRoute { get; private set; }
		internal bool InterceptPending { get; private set; }
		internal bool SalvoReady => OnBeltRoute && FacingPost && AtWingPost;
		internal bool InterceptReady => InterceptPending && FacingPost && AtWingPost;
		private bool FacingPost => !IsTurning && WingTargets != null && FacingRight == WingTargets.TowardRight;
		private bool _insideWing;
		private bool _openingUsed;
		private float _interceptCooldown;
		private EnemyJarAssistStunState? _stun;
		/// <summary>只有装在水平滑轨上的敌方炮台能前压。保留原贴身起手盒供其他实例使用。</summary>
		[Export] public CollisionShape2D? MeleeApproachShape { get; set; }
		internal SlideRailMount? MeleeRail { get; private set; }
		[Export(PropertyHint.Range, "100,5000,50")] public float SalvoReturnSpeed { get; set; } = 1300f;
		[Export(PropertyHint.Range, "100,20000,100")] public float SalvoAcceleration { get; set; } = 3600f;
		protected override (float Speed, float Acceleration) PostDrive =>
			!IsReturning && OnBeltRoute ? (SalvoReturnSpeed, SalvoAcceleration) : base.PostDrive;

		public override void _Ready()
		{
			base._Ready();
			if (CombatProfile == null && SlideRailMount.FindFor(this) is { CarriageAxis: SlideRailMount.RailAxis.X } rail)
			{
				MeleeRail = rail;
				if (MeleeApproachShape != null) MeleeApproachShape.Disabled = false;
			}
			if (HomeRoom == null) return;
			var layouts = HomeRoom.GetParent().GetChildren().OfType<CannonSalvoTargets>().ToArray();
			if (layouts.Length == 1) WingTargets = layouts[0];
			_stun = StateMachine?.GetNodeOrNull<EnemyJarAssistStunState>("JarAssistStun");
		}

		internal void BeginWingSalvo()
		{
			if (_openingUsed || !SalvoReady || WingTargets?.AssistJar is not { } marker || Attacks == null) return;
			_openingUsed = true;
			foreach (var child in Attacks.GetChildren())
				if (child is JarAssistAttack assist)
				{
					assist.TryAssistAt(marker);
					break;
				}
		}

		internal void ConsumeIntercept()
		{
			if (!InterceptPending) return;
			InterceptPending = false;
			_interceptCooldown = WingTargets?.InterceptCooldown ?? 0;
		}

		protected override Vector2? SelectWingPost(float dt)
		{
			_interceptCooldown = Mathf.Max(0, _interceptCooldown - dt);
			if (!IsDefendingWing || PlayerTarget is not { } player
				|| !IsInstanceValid(WingTargets)
				|| WingTargets is not { SalvoPost: { } salvo, InterceptPost: { } intercept, BeltEdge: not null } layout)
			{
				_insideWing = OnBeltRoute = InterceptPending = false;
				return null;
			}

			bool onBelt = layout.OnRoute(player.GlobalPosition, _insideWing && !OnBeltRoute);
			if (!onBelt && (!_insideWing || OnBeltRoute))
				InterceptPending = _interceptCooldown <= 0;
			_insideWing = true;
			OnBeltRoute = onBelt;
			// 眩晕中成功越线就兑现突破奖励，不在恢复后补发拦截。
			if (onBelt || _stun?.IsActive == true) InterceptPending = false;

			if (ShouldSuppressSpacingForAttack()) return null;
			if (InterceptPending)
			{
				float y = player.GlobalPosition.Y;
				if (Mathf.Abs(y - GlobalPosition.Y) <= layout.InterceptTolerance) y = GlobalPosition.Y;
				return new Vector2(intercept.GlobalPosition.X, y);
			}
			// 玩家退回带上后，利用招间冷却平滑归位，避免先追向玩家再突然反向回拉。
			if (onBelt && (IsReturning || IsAttackRunning("HeavyCannon") || IsAttackRunning("HeavyCannonPro")
				|| Attacks is { IsRunning: false }))
				return salvo.GlobalPosition;
			return null;
		}

		/// <summary>Hit 纯伤害由弱点状态窗口控制，未配置时全程开放；状态效果遵循原判定。</summary>
		public override bool CanBeAffected(ActorEffect? effect)
		{
			if (effect == null && StateMachine?.CurrentState?.Name == "Hit") return IsHitWeakpointOpen();
			return base.CanBeAffected(effect);
		}

		protected override bool ShouldSuppressSpacingForAttack()
			=> IsAttackRunning("MeleeAttack") || IsAttackRunning("MeleeAttackPro")
				|| IsAttackRunning("CannonFan") || IsAttackRunning("CannonFlood");
	}
}
