using System;
using Godot;
using Kuros.Core;

namespace Kuros.Systems.Loot;

/// <summary>统一执行掉落表的概率、互斥抽取、实例数量与散落规则；具体内容负责自身生成。</summary>
public static class LootDropSystem
{
    private static LootDropPresentation? _defaultPresentation;

    /// <summary>敌人死亡入口；返回成功生成的实例数。可传入随机数实例用于可复现的检查。</summary>
    public static int SpawnLootForActor(GameActor actor, LootDropTable? table, RandomNumberGenerator? random = null)
    {
        if (!GodotObject.IsInstanceValid(actor) || !actor.IsInsideTree() || table == null) return 0;
        var rng = random ?? new RandomNumberGenerator();
        if (random == null) rng.Randomize();
        if (!table.ShouldRoll(rng)) return 0;

        int total = 0;
        foreach (var pool in table.GetPools())
            total += SpawnPool(actor, pool, rng);
        return total;
    }

    /// <summary>宝箱等非Actor来源的明确世界锚点入口；抽取、数量、运动仍复用相同掉落流程。</summary>
    public static int SpawnLootAt(GameActor receiver, Node parent, Vector2 worldPosition, LootDropTable? table,
        RandomNumberGenerator? random = null, Action<Node2D>? onSpawned = null)
    {
        if (!GodotObject.IsInstanceValid(receiver) || !receiver.IsInsideTree() || !GodotObject.IsInstanceValid(parent)
            || !parent.IsInsideTree() || table == null) return 0;
        var rng = random ?? new RandomNumberGenerator();
        if (random == null) rng.Randomize();
        if (!table.ShouldRoll(rng)) return 0;
        int total = 0;
        foreach (var pool in table.GetPools()) total += SpawnPool(receiver, pool, rng, parent, worldPosition, onSpawned);
        return total;
    }

    internal static bool RollChance(RandomNumberGenerator rng, float chance) =>
        float.IsFinite(chance) && (chance >= 1f || chance > 0f && rng.Randf() < chance);

    private static int SpawnPool(GameActor actor, LootDropPool pool, RandomNumberGenerator rng, Node? parent = null,
        Vector2? origin = null, Action<Node2D>? onSpawned = null)
    {
        if (!pool.ShouldRoll(rng)) return 0;
        if (pool.SelectionMode == LootDropTable.LootSelectionMode.PickOne)
        {
            var selected = pool.PickOne(rng);
            // 无掉落及生成失败都结束这次选择，不能重新抽取而改变概率。
            return selected == null ? 0 : SpawnEntry(actor, pool, selected, rng, pool.MaxDrops > 0 ? pool.MaxDrops : int.MaxValue, parent, origin, onSpawned);
        }

        int spawned = 0;
        foreach (var entry in pool.Entries)
        {
            if (entry == null || !entry.ShouldDrop(rng)) continue;
            int remaining = pool.MaxDrops > 0 ? pool.MaxDrops - spawned : int.MaxValue;
            if (remaining <= 0) break;
            spawned += SpawnEntry(actor, pool, entry, rng, remaining, parent, origin, onSpawned);
        }
        return spawned;
    }

    private static int SpawnEntry(GameActor actor, LootDropPool pool, LootDropEntry entry, RandomNumberGenerator rng, int budget,
        Node? parentOverride = null, Vector2? originOverride = null, Action<Node2D>? onSpawned = null)
    {
        var content = entry.ResolveContent();
        if (content == null || !content.IsValid || content.IsEmpty) return 0;
        int count = entry.RollCount(rng, pool.SelectionMode);
        Node parent = parentOverride ?? ResolveWorld(actor);
        var presentation = entry.Presentation ?? pool.Presentation ?? (_defaultPresentation ??=
            GD.Load<LootDropPresentation>("res://resources/loot/DefaultDropPresentation.tres") ?? new LootDropPresentation());
        Vector2 origin = (originOverride ?? presentation.ResolveOrigin(actor)) + pool.SpawnOffset + entry.PositionOffset;
        int spawned = 0;
        for (int i = 0; i < count && spawned < budget; i++)
        {
            var context = new LootSpawnContext(actor, parent, origin, Vector2.Zero, rng)
            {
                Spawned = onSpawned,
                Presentation = presentation,
                MotionPlan = presentation.Animate ? presentation.RollPlan(actor, origin, rng) : null
            };
            if (!content.Spawn(context)) continue;
            if (spawned++ == 0)
                foreach (var effect in presentation.SpawnEffects) effect?.Spawn(parent, origin);
        }
        return spawned;
    }

    private static Node ResolveWorld(GameActor actor)
    {
        Node scene = actor.GetTree().CurrentScene ?? actor.GetParent() ?? actor.GetTree().Root;
        return scene.FindChild("World", recursive: false, owned: false) is Node2D world && world.YSortEnabled
            ? world
            : scene;
    }

}

