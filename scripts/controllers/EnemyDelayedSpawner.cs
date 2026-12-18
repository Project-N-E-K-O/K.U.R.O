using Godot;
using Kuros.Core;

namespace Kuros.Controllers
{
	/// <summary>
	/// 延时后生成敌人，可选延时删除自身。
	/// </summary>
	[GlobalClass]
	public partial class EnemyDelayedSpawner : Node2D
	{
		[Export] public PackedScene EnemyScene { get; set; } = null!;
		[Export(PropertyHint.Range, "0,60,0.01")] public float DelayEnemySpawn = 0f;
		[Export(PropertyHint.Range, "0,60,0.01")] public float DelayDestroySelf = 0f;
		[Export] public Vector2 SpawnOffset = Vector2.Zero;
		[Export] public NodePath SpawnParentPath { get; set; } = new();
		[Export] public bool FaceRight = false;
		[Export] public NodePath DestroyTargetPath { get; set; } = new();
		[Export] public Area2D? TriggerArea { get; set; }
		[Export(PropertyHint.Range, "0,100,1")] public float SpawnChance = 100f;

		private Node? _destroyTarget;
		private bool _triggered;
		private bool _hasSpawned;
		private RandomNumberGenerator _rng = new();

		public override void _Ready()
		{
			if (Engine.IsEditorHint()) return;

			if (EnemyScene == null)
			{
				GD.PushWarning($"[{nameof(EnemyDelayedSpawner)}] 未设置 EnemyScene。");
				return;
			}

			_destroyTarget = ResolveDestroyTarget();
			_rng.Randomize();

			if (TriggerArea != null)
			{
				// 轮询重叠区域而不是只靠 AreaEntered：相邻房间玩家进入长触发条后，
				// 之后走入当前房间时不会再发一次 AreaEntered。
				SetPhysicsProcess(true);
				return;
			}

			if (DelayEnemySpawn <= 0f)
				CallDeferred("DoSpawnDeferred");
			else
			{
				var timer = GetTree().CreateTimer(DelayEnemySpawn);
				timer.Timeout += DoSpawnDeferred;
			}
		}

		public override void _PhysicsProcess(double delta)
		{
			if (_triggered || TriggerArea == null || EnemyScene == null) return;
			foreach (Area2D area in TriggerArea.GetOverlappingAreas())
			{
				if (!IsInstanceValid(area) || area.GetParent() is not Node2D player || !player.IsInGroup("player"))
					continue;
				if (!IsPlayerInSameRoom(player)) continue;
				Trigger();
				return;
			}
		}

		// 家具可能挂在房间场景内，也可能被玩家放置到 World 下；按几何房间范围判断，不依赖节点祖先所有者。
		private bool IsPlayerInSameRoom(Node2D player)
		{
			if (Kuros.Scenes.RoomScope2D.TryResolve(this, out var room) && room != null)
				return room.Contains(player.GlobalPosition);
			return true; // 独立场景或未归属任何房间时保持原规则。
		}

		private void Trigger()
		{
			if (_triggered) return;
			_triggered = true;
			if (_rng.Randf() * 100f >= SpawnChance) return;

			if (DelayEnemySpawn <= 0f)
				DoSpawnDeferred();
			else
			{
				var timer = GetTree().CreateTimer(DelayEnemySpawn);
				timer.Timeout += DoSpawnDeferred;
			}
		}

		private void DoSpawnDeferred()
		{
			if (!IsInstanceValid(this)) return;
			if (_hasSpawned) return;
			_hasSpawned = true;

			var instance = EnemyScene.Instantiate();
			if (instance == null) return;

			var parent = ResolveSpawnParent();
			parent.AddChild(instance);

			if (instance is Node2D node2D)
				node2D.GlobalPosition = GlobalPosition + SpawnOffset;

			if (instance is GameActor actor)
				actor.FlipFacing(FaceRight);

			if (instance is Node node)
				node.Name = System.IO.Path.GetFileNameWithoutExtension(EnemyScene.ResourcePath);

			if (DelayDestroySelf > 0f)
			{
				var destroyTimer = GetTree().CreateTimer(DelayDestroySelf);
				destroyTimer.Timeout += () =>
				{
					var target = _destroyTarget;
					if (IsInstanceValid(target))
						target!.QueueFree();
				};
			}
		}

		private Node? ResolveDestroyTarget()
		{
			if (!DestroyTargetPath.IsEmpty)
			{
				var target = GetNodeOrNull<Node>(DestroyTargetPath);
				if (target != null) return target;
			}
			return this;
		}

		private Node ResolveSpawnParent()
		{
			if (!SpawnParentPath.IsEmpty)
			{
				var customParent = GetNodeOrNull<Node>(SpawnParentPath);
				if (customParent != null) return customParent;
			}

			var worldNode = GetTree().CurrentScene?.GetNodeOrNull<Node>("World");
			return worldNode ?? GetTree().CurrentScene ?? GetParent();
		}
	}
}
