using System;
using Godot;
using Kuros.Systems.Rewards;

namespace Kuros.Systems.Shop;

/// <summary>一次商店生成的商品快照。随机结果、价格、文案与奖励配置固定，库存属于本实例。</summary>
public sealed class ShopOfferInstance
{
    public string OfferId { get; }
    public Texture2D? Icon { get; }
    public string DisplayName { get; }
    public string Description { get; }
    public int BasePrice { get; }
    public int RemainingStock { get; private set; }
    public bool IsSoldOut => RemainingStock <= 0;
    public bool IsPurchasing { get; internal set; }
    public RewardDefinition Product { get; }
    public ShopRarity Rarity { get; }
    public event Action<ShopOfferInstance>? StockChanged;

    internal ShopOfferInstance(string id, RewardDefinition product, int price, int stock, Texture2D? icon, string name, string description, ShopRarity rarity = ShopRarity.Common)
    {
        OfferId=id; Product=product; BasePrice=price; RemainingStock=stock; Icon=icon; DisplayName=name; Description=description;
        Rarity=rarity;
    }

    /// <summary>折扣按本次基础价计算，向上取整；不回写商品定义。倍率必须在 0～1 之间。</summary>
    public int GetPrice(float priceMultiplier = 1)
    {
        if (!float.IsFinite(priceMultiplier) || priceMultiplier < 0 || priceMultiplier > 1)
            throw new ArgumentOutOfRangeException(nameof(priceMultiplier));
        // float 的0.8转double可能成为0.8000000119，避免10金币八折被Ceiling成9。
        return (int)Math.Ceiling(BasePrice * (decimal)priceMultiplier);
    }

    internal void CommitPurchase()
    {
        RemainingStock--;
        NotifyStockChanged();
    }

    /// <summary>仅供预付款交易在系统中断/失败时恢复本次消耗的一份库存。</summary>
    internal void RestorePurchase()
    {
        RemainingStock++;
        NotifyStockChanged();
    }

    private void NotifyStockChanged()
    {
        if (StockChanged == null) return;
        foreach (Action<ShopOfferInstance> listener in StockChanged.GetInvocationList())
            try { listener(this); } catch (Exception error) { GD.PushWarning($"[ShopOfferInstance] Stock listener failed: {error.Message}"); }
    }
}
