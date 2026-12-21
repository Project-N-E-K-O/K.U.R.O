using Godot;
using Kuros.Core;
using Kuros.Items.World;

namespace Kuros.Systems.Loot;

/// <summary>单份掉落的生成上下文；出生位置、运动计划与随机数由统一掉落系统提供。Impulse 仅保留旧接口兼容，新流程为零。</summary>
public readonly record struct LootSpawnContext(
    GameActor Source, Node Parent, Vector2 Position, Vector2 Impulse, RandomNumberGenerator Random)
{
    internal LootDropPresentation? Presentation { get; init; }
    internal LootDropMotionPlan? MotionPlan { get; init; }
    internal System.Action<Node2D>? Spawned { get; init; }

    /// <summary>可供世界物品工厂在入树前调用，确保出生时已经禁止飞行中拾取。</summary>
    public void PrepareInstance(Node2D node)
    {
        if (Presentation != null && MotionPlan.HasValue)
            LootDropMotion.Prepare(node, Presentation, MotionPlan.Value);
    }

    /// <summary>先设置出生坐标再入树，保证独立场景的 _Ready 读到正确位置；加入现有换关清理组。</summary>
    public void AddToWorld(Node2D node)
    {
        node.Position = !node.TopLevel && Parent is CanvasItem canvas
            ? canvas.GetGlobalTransform().AffineInverse() * Position
            : Position;
        node.AddToGroup(WorldItemSpawner.StageWorldItemsGroup);
        PrepareInstance(node);
        Parent.AddChild(node);
        Spawned?.Invoke(node);
    }
}
