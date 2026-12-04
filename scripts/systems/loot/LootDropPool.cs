using System;
using Godot;

namespace Kuros.Systems.Loot;

/// <summary>一组奖励的抽取与散落规则。PickOne 选择一个条目，条目仍可一次生成多枚金币。</summary>
[GlobalClass]
public partial class LootDropPool : Resource
{
    /// <summary>Sequential 为各条目独立判定概率；PickOne 为按 Weight 互斥选择一个结果。</summary>
    [Export] public LootDropTable.LootSelectionMode SelectionMode { get; set; } = LootDropTable.LootSelectionMode.PickOne;

    /// <summary>本组参与结算的概率，0 表示不结算，1 表示必定抽取。</summary>
    [Export(PropertyHint.Range, "0,1,0.01")] public float TriggerChance { get; set; } = 1f;

    /// <summary>本组成功生成的世界实例数量上限，0 表示不限；五枚金币计为五个实例。</summary>
    [Export(PropertyHint.Range, "0,9999,1")] public int MaxDrops { get; set; }

    /// <summary>出生点、抛物线、随机落点与出生特效。留空使用系统默认表现。</summary>
    [Export] public LootDropPresentation? Presentation { get; set; }

    // 仅保留旧序列化字段；新掉落流程使用 Presentation，不再执行旧物理抛洒。
    [ExportGroup("Legacy Scatter (Unused)")]
    [Export(PropertyHint.Range, "0,4096,1")] public float ScatterRadius { get; set; } = 24f;

    /// <summary>旧物理抛洒字段，仅保留资源反序列化兼容；新流程不使用。</summary>
    [Export(PropertyHint.Range, "0,4096,1")] public float DefaultImpulse { get; set; }

    [ExportGroup("Placement")]
    /// <summary>相对于出生锚点的整体偏移，单位为世界像素。</summary>
    [Export] public Vector2 SpawnOffset { get; set; }

    [Export] public LootDropEntry[] Entries { get; set; } = Array.Empty<LootDropEntry>();

    public bool ShouldRoll(RandomNumberGenerator rng) => Entries != null && Entries.Length > 0
        && LootDropSystem.RollChance(rng, TriggerChance);

    /// <summary>只执行互斥抽取，不生成节点；空掉落参与权重，零权重和无效配置不参与。</summary>
    public LootDropEntry? PickOne(RandomNumberGenerator rng)
    {
        if (Entries == null) return null;
        double total = 0;
        LootDropEntry? last = null;
        foreach (var entry in Entries)
        {
            if (entry == null || !entry.IsValid || !float.IsFinite(entry.EffectiveWeight) || entry.EffectiveWeight <= 0) continue;
            total += entry.EffectiveWeight;
            last = entry;
        }
        if (last == null) return null;
        double roll = rng.Randf() * total;
        foreach (var entry in Entries)
        {
            if (entry == null || !entry.IsValid || !float.IsFinite(entry.EffectiveWeight) || entry.EffectiveWeight <= 0) continue;
            roll -= entry.EffectiveWeight;
            if (roll < 0) return entry;
        }
        // Randf 可能恰好返回 1，此时仍返回最后一个有效结果，不能额外产生空掉落概率。
        return last;
    }
}
