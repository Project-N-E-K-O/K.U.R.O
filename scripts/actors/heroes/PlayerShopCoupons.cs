using System;
using System.Collections.Generic;

/// <summary>跟随当前玩家生命周期的一次性折扣券；交易预留/恢复不改金币基础规则。</summary>
public partial class SamplePlayer
{
    private readonly LinkedList<float> _shopCoupons = new();
    public event Action? ShopCouponsChanged;
    public int ShopCouponCount => _shopCoupons.Count;
    public float NextShopPriceMultiplier => _shopCoupons.First?.Value ?? 1;
    public void AddShopCoupon(float multiplier)
    {
        if (!float.IsFinite(multiplier) || multiplier <= 0 || multiplier >= 1)
            throw new ArgumentOutOfRangeException(nameof(multiplier));
        _shopCoupons.AddLast(multiplier);
        ShopCouponsChanged?.Invoke();
    }
    internal float ReserveShopCoupon()
    {
        if (_shopCoupons.First == null) return 1;
        float multiplier = _shopCoupons.First.Value; _shopCoupons.RemoveFirst(); ShopCouponsChanged?.Invoke(); return multiplier;
    }
    internal void RestoreShopCoupon(float multiplier) { if (multiplier < 1) { _shopCoupons.AddFirst(multiplier); ShopCouponsChanged?.Invoke(); } }
}
