using Godot;
using Kuros.Core;

namespace Kuros.Systems.Rewards;
public enum RewardRarity { Common, Rare }
public enum UnavailableRewardPolicy { Exclude, UseFallback }

/// <summary>宝箱来源条目；档次/档内权重/兜底不污染共享奖励定义。</summary>
[Tool, GlobalClass]
public partial class ChestRewardEntry : Resource
{
    [Export] public string EntryId { get; set; } = "";
    [Export] public RewardDefinition? Reward { get; set; }
    [Export] public RewardRarity Rarity { get; set; }
    [Export(PropertyHint.Range, "0,100,0.1,or_greater")] public float WeightWithinRarity { get; set; } = 1;
    [Export] public UnavailableRewardPolicy UnavailablePolicy { get; set; }
    [Export] public RewardDefinition? Fallback { get; set; }
    public bool IsValid => Validate(out _);
    public bool Validate(out string reason)
    {
        reason = "";
        if (string.IsNullOrWhiteSpace(EntryId)) reason = "缺少EntryId";
        else if (Reward == null) reason = "缺少Reward引用";
        else if (!Reward.IsValid) reason = $"奖励{Reward.RewardId}的效果参数无效";
        else if (!System.Enum.IsDefined(Rarity)) reason = "Rarity无效";
        else if (!System.Enum.IsDefined(UnavailablePolicy)) reason = "UnavailablePolicy无效";
        else if (!float.IsFinite(WeightWithinRarity) || WeightWithinRarity < 0) reason = "WeightWithinRarity必须为非负有限数";
        else if (UnavailablePolicy == UnavailableRewardPolicy.UseFallback && Fallback?.IsValid != true) reason = "Fallback未配置或无效";
        return reason.Length == 0;
    }
    public RewardDefinition? Applicable(GameActor receiver)
    {
        if (!IsValid) return null;
        if (Reward!.CanGrant(receiver, out _)) return Reward;
        return UnavailablePolicy == UnavailableRewardPolicy.UseFallback && Fallback!.CanGrant(receiver, out _) ? Fallback : null;
    }
}
