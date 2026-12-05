using System;
using System.Collections.Generic;
using Godot;
using Kuros.Core;
using Kuros.Systems.Loot;

namespace Kuros.Systems.Rewards;
public enum RewardRarityMode { WithBonuses, Fixed }
public readonly record struct ChestRewardContext(int DifficultyTier, int CompletedObjectives);
public sealed record ChestRewardSelection(string EntryId, RewardRarity Rarity, RewardDefinition Reward);

/// <summary>先抽奖励档次再抽档内有效条目。无效条目不会稀释档次概率，也不反复重抽。</summary>
[Tool, GlobalClass]
public partial class ChestRewardProfile : Resource
{
    [Export] public string ProfileId { get; set; } = "";
    [Export] public string PoolId { get; set; } = "challenge";
    [Export] public RewardCatalog? Catalog { get; set; }
    [Export] public Godot.Collections.Array<ChestRewardEntry> Entries { get; set; } = new();
    [Export] public RewardRarityMode RarityMode { get; set; }
    [Export(PropertyHint.Range, "0,1,0.01")] public float BaseRareChance { get; set; } = .3f;
    [Export(PropertyHint.Range, "0,1,0.01")] public float RareBonusPerDifficultyTier { get; set; }
    [Export(PropertyHint.Range, "0,1,0.01")] public float RareBonusPerExtraObjective { get; set; }
    [Export(PropertyHint.Range, "0,1,0.01")] public float MaximumRareChance { get; set; } = 1;
    [Export] public RewardDefinition? CommonFallback { get; set; }
    [Export] public RewardDefinition? RareFallback { get; set; }
    [Export] public LootDropPresentation? Presentation { get; set; }
    [Export] public PackedScene? PickupScene { get; set; }
    [Export] public PackedScene? CoinScene { get; set; }
    public float RareChance(ChestRewardContext context) => RarityMode == RewardRarityMode.Fixed ? BaseRareChance
        : Mathf.Clamp(BaseRareChance + Math.Max(0,context.DifficultyTier) * RareBonusPerDifficultyTier
            + Math.Max(0,context.CompletedObjectives - 1) * RareBonusPerExtraObjective, 0, MaximumRareChance);
    public bool Validate(out string reason)
    {
        reason = "宝箱概率或奖励池配置无效";
        if (string.IsNullOrWhiteSpace(ProfileId) || !Enum.IsDefined(RarityMode) || !float.IsFinite(BaseRareChance)
            || BaseRareChance < 0 || BaseRareChance > 1 || !float.IsFinite(MaximumRareChance) || MaximumRareChance < BaseRareChance
            || MaximumRareChance > 1 || !float.IsFinite(RareBonusPerDifficultyTier) || RareBonusPerDifficultyTier < 0
            || !float.IsFinite(RareBonusPerExtraObjective) || RareBonusPerExtraObjective < 0 || PickupScene == null || CoinScene == null) return false;
        var ids = new HashSet<string>(StringComparer.Ordinal);
        foreach (var entry in Entries)
            if (entry?.IsValid != true || !ids.Add(entry.EntryId)) return false;
        if (Entries.Count == 0) return false;
        reason = ""; return true;
    }
    public bool TrySelect(GameActor receiver, ChestRewardContext context, RandomNumberGenerator random,
        out ChestRewardSelection? selection, out string reason)
    {
        selection = null;
        if (!Validate(out reason)) return false;
        if (!GodotObject.IsInstanceValid(receiver) || !receiver.IsInsideTree() || receiver.IsDeadOrDying)
        { reason = "当前无法领取奖励"; return false; }
        float chance = RareChance(context);
        RewardRarity rarity = chance >= 1 || chance > 0 && random.Randf() < chance ? RewardRarity.Rare : RewardRarity.Common;
        var candidates = new List<(ChestRewardEntry Entry, RewardDefinition Reward)>(); double total = 0;
        foreach (var entry in Entries)
            if (entry.Rarity == rarity && entry.WeightWithinRarity > 0 && entry.Applicable(receiver) is { } reward)
            { candidates.Add((entry,reward)); total += entry.WeightWithinRarity; }
        RewardDefinition? selected = null; string id = "fallback";
        if (candidates.Count > 0)
        {
            double roll = random.Randf() * total;
            var picked = candidates[^1];
            foreach (var candidate in candidates) { roll -= candidate.Entry.WeightWithinRarity; if (roll < 0) { picked = candidate; break; } }
            selected = picked.Reward; id = picked.Entry.EntryId;
        }
        else
        {
            var fallback = rarity == RewardRarity.Rare ? RareFallback : CommonFallback;
            if (fallback?.CanGrant(receiver, out _) == true) selected = fallback;
        }
        if (selected?.Resolve(random) is not { } snapshot) { reason = $"{rarity}档没有可领取的奖励或兜底"; return false; }
        selection = new(id,rarity,snapshot); reason = ""; return true;
    }
    public LootDropTable CreateDropTable(ChestRewardSelection selection)
    {
        LootDropContent content; int count = 1;
        if (selection.Reward is CurrencyRewardDefinition currency)
        {
            count = currency.MinimumAmount;
            content = new CoinLootContent { Scene = CoinScene, CoinAmount = 1 };
        }
        else content = new RewardLootContent { Reward = selection.Reward, PickupScene = PickupScene };
        return new LootDropTable { Pools = new[] { new LootDropPool { Presentation = Presentation,
            Entries = new[] { new LootDropEntry { Content = content, MinCount = count, MaxCount = count } } } } };
    }
}
