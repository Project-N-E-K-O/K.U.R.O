using System;
using Godot;
using Kuros.Items;
using Kuros.Items.World;
using Kuros.Systems.Inventory;

namespace Kuros.Systems.Loot;

/// <summary>背包物品掉落内容；从候选中等概率选择一种，沿用 WorldItem 工厂并在入树前挂载统一掉落表现。</summary>
[GlobalClass]
public partial class ItemLootContent : LootDropContent
{
    /// <summary>候选物品，可配置武器、食品等 ItemDefinition；只有一个候选时固定生成该物品。</summary>
    [Export] public ItemDefinition[] Items { get; set; } = Array.Empty<ItemDefinition>();

    /// <summary>每个世界实例内的最少物品数量，与 LootDropEntry 的实例数量分开计算。</summary>
    [Export(PropertyHint.Range, "1,9999,1")] public int MinQuantity { get; set; } = 1;

    /// <summary>每个世界实例内的最多物品数量，不能小于 MinQuantity。</summary>
    [Export(PropertyHint.Range, "1,9999,1")] public int MaxQuantity { get; set; } = 1;

    public override bool IsValid => Items != null && Array.Exists(Items, item => item != null)
        && MinQuantity > 0 && MaxQuantity >= MinQuantity;

    public override bool Spawn(LootSpawnContext context)
    {
        if (!IsValid) return false;
        int available = Array.FindAll(Items, item => item != null).Length;
        int choice = context.Random.RandiRange(0, available - 1);
        foreach (var item in Items)
        {
            if (item == null || choice-- > 0) continue;
            int quantity = MinQuantity == MaxQuantity ? MinQuantity : context.Random.RandiRange(MinQuantity, MaxQuantity);
            var entity = WorldItemSpawner.SpawnFromStack(context.Source, new InventoryItemStack(item, quantity), context.Position, context.PrepareInstance);
            if (entity == null) return false;
            // 物品工厂自行入树，不经过 LootSpawnContext.AddToWorld。
            if (entity is Node2D instance) context.Spawned?.Invoke(instance);
            return true;
        }
        return false;
    }
}
