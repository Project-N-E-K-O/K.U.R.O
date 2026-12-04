using System;
using Godot;
using Kuros.Items;

namespace Kuros.Systems.Loot
{
    /// <summary>
    /// 单条掉落结果：抽取规则与具体内容分开，实例数量不再与物品堆叠数量混用。
    /// </summary>
    [GlobalClass]
    public partial class LootDropEntry : Resource
    {
        [ExportGroup("Content")]
        [Export] public LootDropContent? Content { get; set; }

        /// <summary>Sequential 模式下该条目的独立触发概率。</summary>
        [Export(PropertyHint.Range, "0,1,0.01")] public float Chance { get; set; } = 1f;

        /// <summary>PickOne 模式下的相对权重；该模式不再把 Chance 当作权重。</summary>
        [Export(PropertyHint.Range, "0,100,0.01,or_greater")] public float Weight { get; set; } = 1f;

        /// <summary>抽中后最少生成几个世界实例；无掉落内容忽略数量。</summary>
        [Export(PropertyHint.Range, "1,9999,1")] public int MinCount { get; set; } = 1;

        /// <summary>抽中后最多生成几个世界实例，例如 MinCount=MaxCount=5 表示五枚独立金币。</summary>
        [Export(PropertyHint.Range, "1,9999,1")] public int MaxCount { get; set; } = 1;

        // 保留旧资源序列化字段，兼容不迁移的 Enemy_SpecialDrops；新配置使用上方 Content。
        [ExportGroup("Legacy Item Entry")]
        [Export] public ItemDefinition? Item { get; set; }

        [Export(PropertyHint.Range, "0,1,0.01")]
        public float DropChance { get; set; } = 1f;

        [Export(PropertyHint.Range, "1,9999,1")]
        public int MinQuantity { get; set; } = 1;

        [Export(PropertyHint.Range, "1,9999,1")]
        public int MaxQuantity { get; set; } = 1;

        [Export(PropertyHint.Range, "1,8,1")]
        public int MaxStacks { get; set; } = 1;

        [ExportGroup("Presentation")]
        /// <summary>覆盖所在池的掉落表现，留空沿用池配置。</summary>
        [Export] public LootDropPresentation? Presentation { get; set; }
        [Export] public Vector2 PositionOffset { get; set; } = Vector2.Zero;

        [ExportGroup("Legacy Scatter (Unused)")]
        [Export(PropertyHint.Range, "0,4096,1")]
        public float ImpulseStrength { get; set; } = 0f;

        [Export(PropertyHint.Range, "0,360,1")]
        public float ImpulseSpreadDegrees { get; set; } = 360f;

        public bool IsValid => Content != null
            ? Content.IsValid && (Content.IsEmpty || MinCount > 0 && MaxCount >= MinCount)
            : Item != null && MinQuantity > 0 && MaxQuantity >= MinQuantity && MaxStacks > 0;

        internal float EffectiveWeight => Content != null ? Weight : DropChance;

        internal LootDropContent? ResolveContent() => Content ?? (Item == null ? null : new ItemLootContent
        {
            Items = new[] { Item }, MinQuantity = MinQuantity, MaxQuantity = MaxQuantity
        });

        public bool ShouldDrop(RandomNumberGenerator rng)
        {
            if (!IsValid) return false;
            return LootDropSystem.RollChance(rng, Content != null ? Chance : DropChance);
        }

        public int RollQuantity(RandomNumberGenerator rng)
        {
            if (!IsValid) return 0;
            if (MinQuantity == MaxQuantity) return MinQuantity;
            return rng.RandiRange(MinQuantity, MaxQuantity);
        }

        public int RollStackCount(RandomNumberGenerator rng)
        {
            return RollCount(rng, LootDropTable.LootSelectionMode.Sequential);
        }

        public int RollCount(RandomNumberGenerator rng, LootDropTable.LootSelectionMode mode)
        {
            if (!IsValid || Content?.IsEmpty == true) return 0;
            // 旧 PickOne 始终生成一份，不将旧 MaxStacks 的含义改成新实例数量。
            int min = Content != null ? MinCount : 1;
            int max = Content != null ? MaxCount : mode == LootDropTable.LootSelectionMode.PickOne ? 1 : MaxStacks;
            return min == max ? min : rng.RandiRange(min, max);
        }
    }
}

