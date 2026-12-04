using Godot;
using Kuros.Core;
using Kuros.Core.Events;
using Kuros.Environments;

namespace Kuros.Actors.Enemies.Attacks
{
	/// <summary>
	/// Geisha 系「蓄力闪现突进」（skill3）：Warmup 站桩蓄力（时长即瞬移时刻 X，场景默认 1.05s）。
	/// 玩家位置在 <see cref="SnapshotLeadSeconds"/> 之前锁定（默认落后 Warmup 结束 0.4s，
	/// 留出躲避窗口）；进入 Active 时沿"敌人 → 玩家快照"方向最多 <see cref="BlinkDistance"/>，
	/// 用自身碰撞形状沿方向扫掠障碍（碰撞层去掉玩家层），有障碍则取最小距离
	/// （类似 skill1 的瞬移落点校验）→ 直接瞬移到落点并面向该方向。
	/// 动画帧事件 hit 时结算"沿途范围"：玩家 HitArea 中心到起点→落点线段的距离 ≤
	/// <see cref="CorridorHalfWidth"/> 即命中（DamageDispatcher 统一结算 + 沿突进方向击退）。
	/// Active 期间可临时屏蔽玩家层碰撞，避免瞬移与玩家重叠时产生推挤。
	/// <see cref="DrawCorridorDebug"/> 开启时在战场绘制判定走廊与玩家快照点（调试用）。
	/// </summary>
	public partial class EnemyE1GeishaBlinkStrikeAttack : EnemyAttackTemplate
	{
		[ExportCategory("Blink")]
		/// <summary>沿"指向玩家快照"方向的最大瞬移距离（世界像素）。</summary>
		[Export(PropertyHint.Range, "0,3000,10")] public float BlinkDistance { get; set; } = 1200f;
		/// <summary>障碍扫掠碰撞层；0 = 使用敌人自身的 CollisionMask 去掉玩家层。</summary>
		[Export(PropertyHint.Layers2DPhysics)] public uint ObstacleMask { get; set; }
		/// <summary>Active 期间暂时忽略玩家层碰撞（瞬移后与玩家重叠不推挤）；Recovery/结束时恢复。</summary>
		[Export] public bool IgnorePlayerCollisionDuringActive { get; set; } = true;

		[ExportCategory("Path Damage")]
		/// <summary>沿途判定走廊半宽（世界像素）：玩家中心到线段的距离。</summary>
		[Export(PropertyHint.Range, "0,1000,10")] public float CorridorHalfWidth { get; set; } = 250f;

		/// <summary>玩家位置快照的提前量（秒）：在 Warmup 结束前本时长锁定玩家位置，
		/// 到瞬移之间即为玩家的躲避窗口（默认 0.4s）。</summary>
		[Export(PropertyHint.Range, "0,5,0.05")] public float SnapshotLeadSeconds { get; set; } = 0.4f;

		[ExportCategory("Debug")]
		/// <summary>在战场绘制判定走廊（起点→落点，实际 CorridorHalfWidth 半宽）与玩家快照点。</summary>
		[Export] public bool DrawCorridorDebug { get; set; } = true;

		[ExportCategory("Afterimage")]
		/// <summary>残影控制器节点路径（相对敌人根）；找不到时静默跳过。</summary>
		[Export] public NodePath AfterimageControllerPath { get; set; } = new("AfterimageController");

		private Vector2 _blinkStart;
		private Vector2 _blinkEnd;
		private Vector2 _blinkDirection = Vector2.Right;
		private bool _blinked;
		private bool _sweepApplied;
		private bool _maskSaved;
		private uint _savedMask;
		private Node? _afterimage;
		private float _attackElapsed;
		private bool _snapshotTaken;
		private Vector2 _playerSnapshot;
		private Kuros.Fx.BlinkStrikeCorridorDebug? _debugDraw;

		protected override void OnAttackStarted()
		{
			base.OnAttackStarted();
			_blinked = false;
			_sweepApplied = false;
			_blinkDirection = Enemy?.FacingRight == true ? Vector2.Right : Vector2.Left;
			_blinkStart = Enemy?.GlobalPosition ?? Vector2.Zero;
			_blinkEnd = _blinkStart;
			_attackElapsed = 0f;
			_snapshotTaken = false;
			_playerSnapshot = _blinkStart;
			FreeDebugDraw();
			_afterimage = Enemy?.GetNodeOrNull<Node>(AfterimageControllerPath);
		}

		public override void _PhysicsProcess(double delta)
		{
			if (Enemy == null || !GodotObject.IsInstanceValid(Enemy) || !IsRunning) return;

			// 瞬移式突进：蓄力/突进全程不位移，归零速度防移动组件/外部源漂移。
			Enemy.Velocity = Vector2.Zero;

			// 在 Warmup 结束前 SnapshotLeadSeconds 锁定玩家位置，留出躲避窗口。
			if (CurrentPhase == AttackPhase.Warmup && !_snapshotTaken)
			{
				_attackElapsed += (float)delta;
				float snapshotAt = Mathf.Max(WarmupDuration - SnapshotLeadSeconds, 0f);
				if (_attackElapsed >= snapshotAt)
					TakePlayerSnapshot();
			}
		}

		private void TakePlayerSnapshot()
		{
			if (Player == null || !GodotObject.IsInstanceValid(Player)) return;
			_playerSnapshot = Player.GlobalPosition;
			_snapshotTaken = true;
		}

		protected override void OnActivePhase()
		{
			base.OnActivePhase();
			if (Enemy == null) return;

			Vector2 origin = Enemy.GlobalPosition;
			_blinkStart = origin;

			if (!_snapshotTaken) TakePlayerSnapshot();
			Vector2 targetPos = _snapshotTaken ? _playerSnapshot : origin;
			Vector2 toTarget = targetPos - origin;
			_blinkDirection = toTarget.LengthSquared() < 0.0001f
				? (Enemy.FacingRight ? Vector2.Right : Vector2.Left)
				: toTarget.Normalized();

			float distance = ComputeClampedDistance(_blinkDirection);
			_blinkEnd = origin + _blinkDirection * distance;

			Enemy.GlobalPosition = _blinkEnd;
			Enemy.Velocity = Vector2.Zero;
			if (Mathf.Abs(_blinkDirection.X) > 0.01f)
				Enemy.FlipFacing(_blinkDirection.X > 0f);
			Enemy.ForceUpdateTransform();
			_blinked = true;

			ApplyPlayerPassThrough();
			StartAfterimage();
			SpawnDebugDraw();
		}

		protected override void OnRecoveryStarted()
		{
			base.OnRecoveryStarted();
			RestorePlayerCollision();
			StopAfterimage();
		}

		protected override void OnAnimationHit()
		{
			base.OnAnimationHit();
			ApplyPathDamage();
		}

		protected override void OnAttackFinished()
		{
			RestorePlayerCollision();
			StopAfterimage();
			FreeDebugDraw();
			base.OnAttackFinished();
		}

		public override void _ExitTree()
		{
			RestorePlayerCollision();
			StopAfterimage();
			FreeDebugDraw();
			base._ExitTree();
		}

		/// <summary>调试：在战场绘制判定走廊（起点→落点 × 实际半宽）与玩家快照点。</summary>
		private void SpawnDebugDraw()
		{
			if (!DrawCorridorDebug || Enemy == null) return;
			var parent = Enemy.GetParent();
			if (parent == null) return;

			_debugDraw = new Kuros.Fx.BlinkStrikeCorridorDebug
			{
				StartPoint = _blinkStart,
				EndPoint = _blinkEnd,
				HalfWidth = Mathf.Max(CorridorHalfWidth, 0f),
				SnapshotPoint = _playerSnapshot,
				HasSnapshot = _snapshotTaken,
				LineColor = new Color(1f, 0.55f, 0.1f, 0.95f),
			};
			parent.AddChild(_debugDraw);
		}

		private void FreeDebugDraw()
		{
			if (_debugDraw != null && GodotObject.IsInstanceValid(_debugDraw))
				_debugDraw.QueueFree();
			_debugDraw = null;
		}

		/// <summary>期望距离被自身形状扫掠截短：有障碍时取最小安全距离。</summary>
		private float ComputeClampedDistance(Vector2 direction)
		{
			float desired = Mathf.Max(BlinkDistance, 0f);
			if (Enemy == null || desired <= 0f) return 0f;

			uint mask = ObstacleMask != 0
				? ObstacleMask
				: (Enemy.CollisionMask & ~PlayerLayerBit());
			var exclude = new Godot.Collections.Array<Rid> { Enemy.GetRid() };
			Vector2 clipped = PlatformCarryPhysics.ClipMotion(Enemy, direction * desired, mask, exclude);
			return clipped.Length();
		}

		/// <summary>命中帧结算：玩家中心到"起点→落点"线段的距离在走廊内即命中。</summary>
		private void ApplyPathDamage()
		{
			if (_sweepApplied || !_blinked || Enemy == null) return;
			_sweepApplied = true;
			if (Player == null || !GodotObject.IsInstanceValid(Player)) return;

			Vector2 center = Player.HitArea is { } hit && GodotObject.IsInstanceValid(hit)
				? hit.GlobalPosition
				: Player.GlobalPosition;
			Vector2 closest = Geometry2D.GetClosestPointToSegment(center, _blinkStart, _blinkEnd);
			if (center.DistanceTo(closest) > CorridorHalfWidth) return;

			float damage = GetDamage();
			if (damage <= 0f) return;
			if (!DamageDispatcher.DealDamage(Player, damage, closest, Enemy, DamageSource.DirectAttack,
					TargetableFactions.Player, AllowSelfDamage, null, _blinkDirection))
			{
				return;
			}

			TryApplyPlayerKnockback(Player, KnockbackDistance, KnockbackDuration, _blinkDirection);
		}

		private void ApplyPlayerPassThrough()
		{
			if (!IgnorePlayerCollisionDuringActive || Enemy == null || _maskSaved) return;
			_savedMask = Enemy.CollisionMask;
			Enemy.CollisionMask = _savedMask & ~PlayerLayerBit();
			_maskSaved = true;
		}

		private void RestorePlayerCollision()
		{
			if (!_maskSaved) return;
			if (Enemy != null && GodotObject.IsInstanceValid(Enemy))
				Enemy.CollisionMask = _savedMask;
			_maskSaved = false;
		}

		private uint PlayerLayerBit()
			=> 1u << (Mathf.Clamp(PlayerCollisionLayer, 1, 32) - 1);

		private void StartAfterimage()
		{
			if (_afterimage == null || !GodotObject.IsInstanceValid(_afterimage))
				_afterimage = Enemy?.GetNodeOrNull<Node>(AfterimageControllerPath);
			_afterimage?.Call("start");
		}

		private void StopAfterimage()
		{
			if (_afterimage != null && GodotObject.IsInstanceValid(_afterimage))
				_afterimage.Call("stop");
		}
	}
}
