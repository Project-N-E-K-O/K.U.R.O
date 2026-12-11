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
        reason = "";
        if (string.IsNullOrWhiteSpace(ProfileId)) reason = "宝箱缺少ProfileId";
        else if (!Enum.IsDefined(RarityMode)) reason = "宝箱RarityMode无效";
        else if (!float.IsFinite(BaseRareChance) || BaseRareChance < 0 || BaseRareChance > 1) reason = "宝箱BaseRareChance必须在0～1之间";
        else if (!float.IsFinite(MaximumRareChance) || MaximumRareChance < BaseRareChance || MaximumRareChance > 1)
            reason = "宝箱MaximumRareChance必须不低于BaseRareChance且不超过1";
        else if (!float.IsFinite(RareBonusPerDifficultyTier) || RareBonusPerDifficultyTier < 0) reason = "宝箱RareBonusPerDifficultyTier无效";
        else if (!float.IsFinite(RareBonusPerExtraObjective) || RareBonusPerExtraObjective < 0) reason = "宝箱RareBonusPerExtraObjective无效";
        else if (PickupScene == null) reason = "宝箱缺少PickupScene";
        else if (CoinScene == null) reason = "宝箱缺少CoinScene";
        else if (Entries.Count == 0) reason = "宝箱Entries为空";
        if (reason.Length > 0) return false;
        var ids = new HashSet<string>(StringComparer.Ordinal);
        for (int i = 0; i < Entries.Count; i++)
        {
            var entry = Entries[i];
            if (entry == null) { reason = $"宝箱Entries[{i}]为空"; return false; }
            if (!entry.Validate(out var detail)) { reason = $"宝箱条目{entry.EntryId}：{detail}"; return false; }
            if (!ids.Add(entry.EntryId)) { reason = $"宝箱EntryId重复：{entry.EntryId}"; return false; }
        }
        return true;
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
