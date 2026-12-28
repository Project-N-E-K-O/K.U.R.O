using Godot;
using Kuros.Core;
using Kuros.Core.Effects;

namespace Kuros.Effects
{
    /// <summary>
    /// 无人机眩晕效果（**世界型一次性效果**）：实例化后立刻在 <see cref="WorldSpawnPosition"/>（无则根节点位置）
    /// 做一次空间扫描，命中带 `StunArea` 的敌人则施加 <see cref="FreezeEffect"/>（眩晕 <see cref="Duration"/> 秒），随后自毁。
    ///
    /// 用 Node2D 而非 ActorEffect：本效果的位置由世界坐标决定，**不需要宿主 actor**。
    /// 旧实现是 ActorEffect，破坏时由物品管线挂到 `LastDroppedBy`（最后投掷者）身上——drone 死亡掉落、
    /// 从未被拾取投掷的家具没有投掷者，于是该效果被直接丢弃（"死亡掉落的无人机炸了不眩晕 netAdmin"）。
    /// 世界型与投掷者无关，两种来源都能生效。
    /// </summary>
    [GlobalClass]
    public partial class DroneStunEffect : Node2D, IWorldSpawnable
    {
        /// <summary>由生成方（投掷/破坏管线）注入的世界落点。</summary>
        public Vector2? WorldSpawnPosition { get; set; }

        /// <summary>眩晕持续时长（秒）。</summary>
        [Export(PropertyHint.Range, "0,60,0.1")] public float Duration { get; set; } = 6.0f;

        private bool _scanned;

        public override void _Process(double delta)
        {
            // 扫描留到首个可处理帧，避免禁用的实例在入树时触发。
            if (_scanned || IsQueuedForDeletion()) return;
            _scanned = true;
            InstantScan();
        }

        private void InstantScan()
        {
            if (WorldSpawnPosition.HasValue)
                GlobalPosition = WorldSpawnPosition.Value;

            var area = GetNodeOrNull<Area2D>("Area2D");
            var shapeNode = area?.GetNodeOrNull<CollisionShape2D>("CollisionShape2D");
            var spaceState = area?.GetWorld2D()?.DirectSpaceState;
            if (shapeNode?.Shape == null || spaceState == null)
            {
                QueueFree();
                return;
            }

            var query = new PhysicsShapeQueryParameters2D
            {
                Shape = shapeNode.Shape,
                Transform = shapeNode.GlobalTransform,
                CollisionMask = 1u,
                CollideWithAreas = true,
                CollideWithBodies = false,
            };

            // 单次只影响最近的有效接收者，不依赖空间查询的返回顺序。
            GameActor? selected = null;
            float nearest = float.PositiveInfinity;
            var freeze = new FreezeEffect { Duration = Duration, EffectId = $"drone_stun_{GetInstanceId()}" };
            foreach (var result in spaceState.IntersectShape(query, 256))
            {
                if (result["collider"].As<Node>() is not DroneStunTarget areaTarget
                    || areaTarget.Resolve(this) is not { } enemy || !enemy.IsInGroup("enemies")
                    || enemy.ActiveImmunities.HasFlag(ImmunityFlags.Stun) || !enemy.CanBeAffected(freeze)) continue;
                float distance = shapeNode.GlobalPosition.DistanceSquaredTo(areaTarget.GlobalPosition);
                if (distance >= nearest) continue;
                nearest = distance;
                selected = enemy;
            }
            if (selected != null)
            {
                var previous = selected.EffectController?.GetEffect<FreezeEffect>();
                selected.ApplyEffect(freeze);
                if (freeze.GetParent() != null && previous != null
                    && previous.EffectId.StartsWith("drone_stun_"))
                    selected.RemoveEffect(previous.EffectId);
            }
            if (freeze.GetParent() == null) freeze.Free();

            QueueFree();
        }
    }
}
