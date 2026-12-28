using Godot;
using Kuros.Scenes;

namespace Kuros.Actors.Enemies.States
{
	/// <summary>
	/// Geisha 系蜘蛛形态后撤（skill1，A/B 共用）：由根脚本在玩家进入 DashBackArea 且冷却就绪时切入。
	/// 不是玩家 Dash 那种连续高速移动，而是三段式：
	///   1. 起跳段 BurstDuration：原地不动；
	///   2. 在 DashBackArea 的圆形范围内随机选点，直接瞬移（导航校验，找不到合法点则原地不动）；
	///   3. 收招段 RecoveryDuration：沿瞬移方向做一段逐渐衰减的漂移。
	/// 位移全部由本状态提交；移动组件在 DashBack 期间完全让位。
	/// </summary>
	public partial class EnemyE1GeishaDashBackState : EnemyState
	{
		[ExportCategory("Burst / Blink")]
		/// <summary>起跳段时长（秒）：此段原地不动。</summary>
		[Export(PropertyHint.Range, "0.01,1,0.01")] public float BurstDuration { get; set; } = 0.15f;
		/// <summary>瞬移范围来源 Area2D（默认取其实体圆形的世界半径）。</summary>
		[Export] public NodePath DashBackAreaPath { get; set; } = new("Sprite2D/DashBackArea");
		/// <summary>&gt;0 时覆盖瞬移半径（世界像素）；&lt;=0 复用 DashBackArea 圆形的世界半径。</summary>
		[Export(PropertyHint.Range, "0,3000,5")] public float TeleportRadiusOverride { get; set; }
		/// <summary>是否拒绝"比当前位置更靠近玩家"的随机点（软性远离）。</summary>
		[Export] public bool AvoidPlayer { get; set; } = true;
		/// <summary>&gt;0 时要求落点与玩家至少保持这个距离；0 = 只要求不比当前位置更靠近。</summary>
		[Export(PropertyHint.Range, "0,2000,5")] public float MinPlayerDistance { get; set; }
		/// <summary>随机点尝试次数（导航校验失败/不满足远离条件时重抽）。</summary>
		[Export(PropertyHint.Range, "1,32,1")] public int SampleAttempts { get; set; } = 16;

		[ExportCategory("Recovery Drift")]
		/// <summary>收招段时长（秒）。</summary>
		[Export(PropertyHint.Range, "0.01,2,0.01")] public float RecoveryDuration { get; set; } = 0.35f;
		/// <summary>收招漂移的初始速度（px/s），在收招段内线性衰减到 0。</summary>
		[Export(PropertyHint.Range, "0,1000,5")] public float RecoveryDriftSpeed { get; set; } = 250f;

		private float _elapsed;
		private float _totalDuration;
		private bool _blinked;
		private Vector2 _origin;
		private Vector2 _blinkDirection = Vector2.Right;
		private Area2D? _area;
		private const float NavigationTolerance = 1f;

		public override void Enter()
		{
			Enemy.Velocity = Vector2.Zero;
			_elapsed = 0f;
			_blinked = false;
			_origin = Enemy.GlobalPosition;
			_area = Enemy.GetNodeOrNull<Area2D>(DashBackAreaPath);
			_totalDuration = Mathf.Max(BurstDuration, 0.01f) + Mathf.Max(RecoveryDuration, 0.01f);

			// 瞬移失败（导航不可用/全被拒绝）时的漂移兜底方向：远离玩家
			_blinkDirection = AwayFromPlayerDirection();
		}

		public override bool CanExitTo(string nextStateName)
			=> _elapsed >= _totalDuration || nextStateName is "Dying" or "Dead";

		public override void PhysicsUpdate(double delta)
		{
			_elapsed += (float)delta;
			if (Enemy.CombatProfile != null && Enemy.CombatTarget == null) _elapsed = _totalDuration;
			if (_elapsed >= _totalDuration)
			{
				Enemy.Velocity = Vector2.Zero;
				ChangeState("Idle");
				return;
			}

			if (!_blinked && _elapsed >= BurstDuration)
			{
				Blink();
				_blinked = true;
			}

			if (!_blinked)
			{
				// 起跳段：原地不动
				Enemy.Velocity = Vector2.Zero;
				return;
			}

			// 收招段：沿瞬移方向漂移，速度线性衰减到 0
			float t = Mathf.Clamp((_elapsed - BurstDuration) / Mathf.Max(RecoveryDuration, 0.01f), 0f, 1f);
			float speed = Mathf.Lerp(RecoveryDriftSpeed, 0f, t);
			Enemy.Velocity = _blinkDirection * speed;
			// 随机落点可以紧邻房间边缘，收招漂移也要守住房间边界。
			if (Enemy.CombatProfile != null && (!RoomScope2D.TryResolveMember(Enemy, out var room)
				|| room != null && !room.Contains(Enemy.GlobalPosition + Enemy.Velocity * (float)delta)))
			{
				Enemy.Velocity = Vector2.Zero;
				return;
			}
			Enemy.MoveEnemy();
			Enemy.ClampPositionToScreen();
		}

		public override void Exit() => Enemy.Velocity = Vector2.Zero;

		private void Blink()
		{
			Vector2 destination = PickDestination();
			Vector2 delta = destination - _origin;
			if (delta.LengthSquared() > 0.0001f)
				_blinkDirection = delta.Normalized();

			Enemy.GlobalPosition = destination;
			Enemy.Velocity = Vector2.Zero;
			Enemy.ForceUpdateTransform();
		}

		/// <summary>在 DashBackArea 的世界圆形内随机取点；导航不可用时退回原始候选，全部失败则原地不动。</summary>
		private Vector2 PickDestination()
		{
			float radius = ResolveTeleportRadius();
			if (radius <= 0.01f)
				return _origin;

			Vector2 current = Enemy.GlobalPosition;
			bool hasPlayer = IsInstanceValid(Enemy.CombatTarget);
			Vector2 playerPosition = hasPlayer ? Enemy.AimPosition : current;
			float currentDistance = hasPlayer ? current.DistanceTo(playerPosition) : 0f;
			float minDistance = MinPlayerDistance > 0f ? MinPlayerDistance : currentDistance;

			var agent = Enemy.GetNodeOrNull<NavigationAgent2D>("NavigationAgent2D");
			bool navReady = agent != null && IsNavigationReady(agent);
			RoomScope2D? room = null;
			if (Enemy.CombatProfile != null && !RoomScope2D.TryResolveMember(Enemy, out room)) return _origin;

			for (int i = 0; i < Mathf.Max(SampleAttempts, 1); i++)
			{
				float angle = GD.Randf() * Mathf.Tau;
				float distance = radius * Mathf.Sqrt(GD.Randf());   // 圆内按面积均匀
				Vector2 candidate = current + Vector2.FromAngle(angle) * distance;
				if (room != null && !room.Contains(candidate)) continue;

				if (AvoidPlayer && hasPlayer && candidate.DistanceTo(playerPosition) < minDistance)
					continue;

				if (Enemy.CombatProfile?.SolidReplica == true && !GeishaReplicaLanding.Clear(Enemy, candidate, Enemy.CollisionMask))
					continue;
				if (!navReady || IsOnNavigation(agent!, current, candidate))
					return candidate;
			}

			return _origin;
		}

		private float ResolveTeleportRadius()
		{
			if (TeleportRadiusOverride > 0f)
				return TeleportRadiusOverride;

			_area ??= Enemy.GetNodeOrNull<Area2D>(DashBackAreaPath);
			var shapeNode = _area?.GetNodeOrNull<CollisionShape2D>("CollisionShape2D");
			if (shapeNode?.Shape is CircleShape2D circle)
				return circle.Radius * Mathf.Abs(shapeNode.GlobalScale.X);
			return 0f;
		}

		private static bool IsNavigationReady(NavigationAgent2D agent)
		{
			var map = agent.GetNavigationMap();
			return map.IsValid && NavigationServer2D.MapGetIterationId(map) != 0 && agent.NavigationLayers != 0;
		}

		private static bool IsOnNavigation(NavigationAgent2D agent, Vector2 from, Vector2 candidate)
		{
			var map = agent.GetNavigationMap();
			var owner = NavigationServer2D.MapGetClosestPointOwner(map, candidate);
			if (!owner.IsValid
				|| (NavigationServer2D.RegionGetNavigationLayers(owner) & agent.NavigationLayers) == 0)
				return false;
			if (NavigationServer2D.MapGetClosestPoint(map, candidate)
				.DistanceSquaredTo(candidate) > NavigationTolerance * NavigationTolerance)
				return false;

			var path = NavigationServer2D.MapGetPath(map, from, candidate, true, agent.NavigationLayers);
			return path.Length > 0
				&& path[^1].DistanceSquaredTo(candidate) <= NavigationTolerance * NavigationTolerance;
		}

		private Vector2 AwayFromPlayerDirection()
		{
			if (IsInstanceValid(Enemy.CombatTarget))
			{
				float sign = Mathf.Sign(Enemy.GlobalPosition.X - Enemy.AimPosition.X);
				return Mathf.IsZeroApprox(sign) ? Vector2.Right : new Vector2(sign, 0f);
			}
			return Enemy.FacingRight ? Vector2.Left : Vector2.Right;
		}
	}
}
