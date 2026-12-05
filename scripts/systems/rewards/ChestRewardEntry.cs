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
    public bool IsValid => !string.IsNullOrWhiteSpace(EntryId) && Reward?.IsValid == true
        && System.Enum.IsDefined(Rarity) && System.Enum.IsDefined(UnavailablePolicy)
        && float.IsFinite(WeightWithinRarity) && WeightWithinRarity >= 0
        && (UnavailablePolicy != UnavailableRewardPolicy.UseFallback || Fallback?.IsValid == true);
    public RewardDefinition? Applicable(GameActor receiver)
    {
        if (!IsValid) return null;
        if (Reward!.CanGrant(receiver, out _)) return Reward;
        return UnavailablePolicy == UnavailableRewardPolicy.UseFallback && Fallback!.CanGrant(receiver, out _) ? Fallback : null;
    }
}
