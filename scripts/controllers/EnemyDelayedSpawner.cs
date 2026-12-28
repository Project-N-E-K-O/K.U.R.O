using Godot;
using Kuros.Core;
using Kuros.Items.World;
using Kuros.Scenes;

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
			if (TriggerArea == null || EnemyScene == null || !IsInstanceValid(_destroyTarget)) return;
			var furniture = _destroyTarget as RigidBodyWorldItemEntity;
			if (furniture != null && !furniture.CanCheckTransformation) return;
			foreach (Area2D area in TriggerArea.GetOverlappingAreas())
			{
				if (!IsInstanceValid(area) || area.GetParent() is not Node2D player || !player.IsInGroup("player"))
					continue;
				if (!IsPlayerInSameRoom(player)) continue;
				Trigger(furniture);
				return;
			}
		}

		// 房间内的家具按所属实例判断，放置到世界下的家具按位置判断。
		private bool IsPlayerInSameRoom(Node2D player) =>
			RoomScope2D.TryResolveMember(this, out var room)
			&& RoomScope2D.TryResolveMember(player, out var playerRoom) && room == playerRoom;

		private void Trigger(RigidBodyWorldItemEntity? furniture)
		{
			SetPhysicsProcess(false);
			bool transform = SpawnChance >= 100f || _rng.Randf() * 100f < SpawnChance;
			furniture?.RecordTransformation(transform);
			if (!transform) return;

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
			if (!IsInstanceValid(this) || !IsInsideTree() || IsQueuedForDeletion()) return;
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

			Kuros.Core.Events.CombatFeedbackEvents.ReportSpawn(instance);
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
