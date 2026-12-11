using Godot;
using Kuros.Core;

namespace Kuros.Systems.Rewards;
[Tool, GlobalClass]
public partial class ShopCouponRewardDefinition : RewardDefinition
{
    [Export(PropertyHint.Range, "0.1,0.95,0.05")] public float PriceMultiplier { get; set; } = .8f;
    public override bool IsValid => float.IsFinite(PriceMultiplier) && PriceMultiplier > 0 && PriceMultiplier < 1;
    public override string GetDisplayName() => string.IsNullOrWhiteSpace(DisplayName) ? "一次折扣券" : DisplayName;
    protected override string GetDefaultDescription() => $"下一件商品按原价的{PriceMultiplier * 100:0}%购买，成功成交后消耗。";
    public override bool CanGrant(GameActor receiver, out string reason)
    {
        if (!base.CanGrant(receiver, out reason)) return false;
        if (receiver is SamplePlayer) return true;
        reason = "奖励需要玩家钱包"; return false;
    }
    public override bool TryGrant(GameActor receiver, out string reason)
    {
        if (!CanGrant(receiver, out reason)) return false;
        ((SamplePlayer)receiver).AddShopCoupon(PriceMultiplier); return true;
    }
}
