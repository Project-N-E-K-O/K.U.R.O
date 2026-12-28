using System;
using System.Collections.Generic;
using Godot;
using Kuros.Systems.Inventory;
using Kuros.Utils;

namespace Kuros.Items.World
{
    /// <summary>
    /// 根据物品定义在场景中生成对应的 <see cref="WorldItemEntity"/>。
    /// </summary>
    public static class WorldItemSpawner
    {
        /// <summary>动态世界道具组。换关时统一清理全局和房间内的动态道具。</summary>
        public const string StageWorldItemsGroup = "stage_world_items";

        private const string DefaultSceneDirectory = "res://scenes/items/";
        private static readonly Dictionary<string, PackedScene> CachedScenes = new(StringComparer.OrdinalIgnoreCase);

        /// <summary>
        /// 换关清场：把场上所有动态道具（放置家具/掉落物/投掷副本等）移除。
        /// 在 StageSession.ApplyStage（Regenerate 重排前）调用;玩家资产不回收（语义 = 关卡重置清场）。
        /// </summary>
        public static void ClearStageWorldItems(Node context)
        {
            var tree = context?.GetTree();
            if (tree == null) return;
            foreach (var node in tree.GetNodesInGroup(StageWorldItemsGroup))
            {
                if (node != null && GodotObject.IsInstanceValid(node))
                    node.QueueFree();
            }
        }

        /// <summary>
        /// 清除场景缓存（用于开发调试）
        /// </summary>
        public static void ClearCache()
        {
            CachedScenes.Clear();
        }

        public static IWorldItemEntity? SpawnFromStack(Node context, InventoryItemStack stack, Vector2 globalPosition,
            Action<Node2D>? beforeAddToTree = null, Node? parent = null)
        {
            if (context == null) throw new ArgumentNullException(nameof(context));
            if (stack == null) throw new ArgumentNullException(nameof(stack));
            // 受击脱手可延迟到物理帧结束。只允许已离手、尚未落入世界的有效借用栈生成一次。
            if (stack.Issue is { CanDeploy: false }) return null;

            var scene = ResolveScene(stack.Item);
            if (scene == null)
            {
                GameLogger.Error(nameof(WorldItemSpawner), $"未找到 {stack.Item.ItemId} 对应的世界场景。");
                return null;
            }

            var currentScene = context.GetTree().CurrentScene ?? context;

            // 优先把物品加到带有 y_sort_enabled 的 "World" 容器节点下，
            // 保证动态放置的物品与玩家/敌人参与同一层 Y-sort 排序。
            // 若场景中找不到符合条件的容器，则退回到 CurrentScene 根节点。
            // 房间设备可指定所属房间，生成物随该实例卸载。
            Node worldNode = parent ?? currentScene;
            if (parent == null && currentScene.FindChild("World", recursive: false, owned: false) is Node2D worldContainer
                && worldContainer.YSortEnabled)
            {
                worldNode = worldContainer;
            }

            GameLogger.Info(nameof(WorldItemSpawner), $"Instantiating scene: {scene.ResourcePath}");
            var rootNode = scene.Instantiate();
            if (rootNode == null)
            {
                GameLogger.Error(nameof(WorldItemSpawner), $"无法实例化场景 {scene.ResourcePath}。");
                return null;
            }

            // 支持两种世界物品实体：WorldItemEntity (CharacterBody2D) 或 RigidBodyWorldItemEntity (Node2D wrapper)
            if (rootNode is WorldItemEntity entity)
            {
                PrepareBeforeAdd(entity, worldNode, globalPosition, beforeAddToTree);
                worldNode.AddChild(entity);
                entity.AddToGroup(StageWorldItemsGroup);
                entity.GlobalPosition = globalPosition;
                entity.InitializeFromStack(stack);
                return entity;
            }

            if (rootNode is RigidBodyWorldItemEntity rigidEntity)
            {
                PrepareBeforeAdd(rigidEntity, worldNode, globalPosition, beforeAddToTree);
                worldNode.AddChild(rigidEntity);
                rigidEntity.AddToGroup(StageWorldItemsGroup);
                rigidEntity.GlobalPosition = globalPosition;
                rigidEntity.InitializeFromStack(stack);
                return rigidEntity;
            }

            // 如果根节点类型不符合预期，记录详细错误并清理实例
            GameLogger.Error(nameof(WorldItemSpawner),
                $"场景 {scene.ResourcePath} 的根节点类型为 {rootNode.GetType().Name}，必须是 WorldItemEntity 或 RigidBodyWorldItemEntity。考虑检查场景的根节点和附加的脚本资源。");
            rootNode.QueueFree();
            return null;
        }

        private static void PrepareBeforeAdd(Node2D node, Node parent, Vector2 position, Action<Node2D>? prepare)
        {
            if (prepare == null) return;
            node.Position = !node.TopLevel && parent is CanvasItem canvas
                ? canvas.GetGlobalTransform().AffineInverse() * position : position;
            prepare(node);
        }

        public static PackedScene? ResolveScene(ItemDefinition definition)
        {
            if (definition == null) return null;

            // Try the explicit path first
            var rawPath = definition.ResolveWorldScenePath();

            // If the resolved path is not available, fall back to the default convention using ItemId.
            string[] tryPaths;
            if (!string.IsNullOrWhiteSpace(rawPath))
            {
                tryPaths = new[] { rawPath, $"{DefaultSceneDirectory}{definition.ItemId}.tscn" };
            }
            else
            {
                tryPaths = new[] { $"{DefaultSceneDirectory}{definition.ItemId}.tscn" };
            }

            foreach (var path in tryPaths)
            {
                if (string.IsNullOrWhiteSpace(path)) continue;

                if (CachedScenes.TryGetValue(path, out var cached))
                {
                    return cached;
                }

                var scene = ResourceLoader.Load<PackedScene>(path);
                if (scene != null)
                {
                    CachedScenes[path] = scene;
                    return scene;
                }
            }

            return null;
        }
    }
}
