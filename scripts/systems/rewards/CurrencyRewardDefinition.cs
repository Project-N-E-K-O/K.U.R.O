using System.Collections.Generic;
using Godot;
using Kuros.Core;

namespace Kuros.Systems.Rewards;

/// <summary>统一描述金币金额。直接领取走钱包，宝箱通过适配层生成真实金币。</summary>
[Tool, GlobalClass]
public partial class CurrencyRewardDefinition : RewardDefinition
{
    [Export(PropertyHint.Range, "1,999999,1")] public int MinimumAmount { get; set; } = 10;
    [Export(PropertyHint.Range, "1,999999,1")] public int MaximumAmount { get; set; } = 10;
    public override bool IsValid => MinimumAmount > 0 && MaximumAmount >= MinimumAmount && MaximumAmount <= 999999;
    public override string GetDisplayName() => string.IsNullOrWhiteSpace(DisplayName) ? "金币" : DisplayName;
    protected override string GetDefaultDescription() => MinimumAmount == MaximumAmount ? $"获得{MinimumAmount}金币。" : $"获得{MinimumAmount}～{MaximumAmount}金币。";
    protected override IReadOnlyDictionary<string,string> GetDescriptionValues() => new Dictionary<string,string>
        { ["MinimumAmount"] = MinimumAmount.ToString(), ["MaximumAmount"] = MaximumAmount.ToString() };
    public override RewardDefinition? Resolve(RandomNumberGenerator random)
    {
        if (!IsValid) return null;
        var copy = (CurrencyRewardDefinition)Duplicate();
        copy.MinimumAmount = copy.MaximumAmount = MinimumAmount == MaximumAmount ? MinimumAmount : random.RandiRange(MinimumAmount, MaximumAmount);
        return copy;
    }
    public override bool CanGrant(GameActor receiver, out string reason)
    {
        if (!base.CanGrant(receiver, out reason)) return false;
        if (receiver is not SamplePlayer) { reason = "当前目标没有金币钱包"; return false; }
        reason = ""; return true;
    }
    public override bool TryGrant(GameActor receiver, out string reason)
    {
        if (!CanGrant(receiver, out reason)) return false;
        if (MinimumAmount != MaximumAmount) { reason = "金币奖励尚未确定金额"; return false; }
        ((SamplePlayer)receiver).AddGold(MinimumAmount); return true;
    }
}
