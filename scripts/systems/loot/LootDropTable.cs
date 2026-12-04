using System;
using System.Collections.Generic;
using Godot;

namespace Kuros.Systems.Loot
{
    /// <summary>
    /// 可复用的敌人战利品表，描述掉落概率、数量以及散落表现。
    /// </summary>
    [GlobalClass]
    public partial class LootDropTable : Resource
    {
        /// <summary>
        /// Sequential: 各条目独立判定 Chance。
        /// PickOne: 按 Weight 互斥选择一条，可选中无掉落，也可生成多枚金币。
        /// </summary>
        public enum LootSelectionMode { Sequential, PickOne }

        /// <summary>整张表的触发概率。将无掉落放进权重池时应设为 1，避免重复乘概率。</summary>
        [Export(PropertyHint.Range, "0,1,0.01")]
        public float GlobalDropChance { get; set; } = 1f;

        /// <summary>按顺序独立结算的掉落组；当前普通、精英表各有一个互斥组。</summary>
        [Export] public LootDropPool[] Pools { get; set; } = Array.Empty<LootDropPool>();

        // 原表字段作为兼容入口；Pools 非空时忽略这些字段，不重复执行旧掉落流程。
        [ExportGroup("Legacy Item Table")]
        [Export] public LootSelectionMode SelectionMode { get; set; } = LootSelectionMode.PickOne;

        [Export(PropertyHint.Range, "0,32,1")]
        public int MaxDrops { get; set; } = 0; // 0 表示不限

        [Export(PropertyHint.Range, "0,256,1")]
        public float ScatterRadius { get; set; } = 24f;

        [Export(PropertyHint.Range, "0,4096,1")]
        public float DefaultImpulse { get; set; } = 0f;

        [Export] public Vector2 SpawnOffset { get; set; } = Vector2.Zero;

        /// <summary>旧版 Entries 表的表现配置；无需重写 Enemy_SpecialDrops 资源。</summary>
        [Export] public LootDropPresentation? Presentation { get; set; }

        [Export] public LootDropEntry[] Entries { get; set; } = Array.Empty<LootDropEntry>();

        public bool ShouldRoll(RandomNumberGenerator rng)
        {
            bool configured = Pools != null && Pools.Length > 0 || Entries != null && Entries.Length > 0;
            return configured && LootDropSystem.RollChance(rng, GlobalDropChance);
        }

        /// <summary>旧表仅适配为一个池，后续使用同一套抽取与生成实现；无需改写特殊掉落资源。</summary>
        public IEnumerable<LootDropPool> GetPools()
        {
            if (Pools != null && Pools.Length > 0)
            {
                foreach (var pool in Pools)
                    if (pool != null) yield return pool;
                yield break;
            }
            if (Entries == null || Entries.Length == 0) yield break;
            yield return new LootDropPool
            {
                SelectionMode = SelectionMode, MaxDrops = MaxDrops, ScatterRadius = ScatterRadius,
                DefaultImpulse = DefaultImpulse, SpawnOffset = SpawnOffset, Entries = Entries, Presentation = Presentation
            };
        }
    }
}

