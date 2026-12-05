using System;
using System.Collections.Generic;
using Godot;
using Kuros.Systems.Rewards;

namespace Kuros.Systems.Shop;

public enum ShopPurchaseStatus { Success, Unavailable, Busy, InsufficientGold, RewardUnavailable, GrantFailed, Pending, Cancelled, Abandoned }
public readonly record struct ShopPurchaseResult(ShopPurchaseStatus Status, string Message, int Price)
{
    public bool Success => Status == ShopPurchaseStatus.Success;
}

/// <summary>唯一购买事务入口。选择型商品先付款并消耗库存，再揭示候选；放弃不退款，系统取消或发奖失败回滚。</summary>
public static class ShopPurchaseService
{
    private static readonly HashSet<ulong> Buyers = new();
    private static readonly Dictionary<ShopOfferInstance, Action> PendingChoices = new();
    public static void CancelPending(ShopOfferInstance offer)
    {
        if (PendingChoices.TryGetValue(offer,out var cancel)) cancel();
    }
    public static ShopPurchaseResult TryPurchase(ShopOfferInstance? offer, SamplePlayer buyer, float priceMultiplier = 1,
        Action<ShopPurchaseResult>? completed = null)
    {
        if (offer == null || offer.IsSoldOut || !GodotObject.IsInstanceValid(buyer) || !buyer.IsInsideTree())
            return new(ShopPurchaseStatus.Unavailable,"商品不可购买",0);
        ulong buyerId=buyer.GetInstanceId();
        if (offer.IsPurchasing || !Buyers.Add(buyerId)) return new(ShopPurchaseStatus.Busy,"正在处理购买",0);
        offer.IsPurchasing=true;
        int price=0;
        float coupon=1;
        void RestoreCoupon()
        {
            float value=coupon; coupon=1;
            if(value<1 && GodotObject.IsInstanceValid(buyer)) buyer.RestoreShopCoupon(value);
        }
        bool pending=false, released=false;
        void Release()
        {
            if(released) return;
            released=true;offer.IsPurchasing=false;Buyers.Remove(buyerId);PendingChoices.Remove(offer);
        }
        try
        {
            price=offer.GetPrice(priceMultiplier * buyer.NextShopPriceMultiplier);
            if (!offer.Product.CanGrant(buyer,out string reason)) return new(ShopPurchaseStatus.RewardUnavailable,reason,price);
            if (buyer.GetGold()<price) return new(ShopPurchaseStatus.InsufficientGold,"金币不足",price);
            coupon=buyer.ReserveShopCoupon();
            if (offer.Product is IInteractiveReward { RequiresChoice:true } interactive)
            {
                var result=BeginPaidChoice(offer,buyer,price,interactive,Release, result =>
                {
                    if(result.Status is ShopPurchaseStatus.Success or ShopPurchaseStatus.Abandoned) coupon=1;
                    else RestoreCoupon();
                    completed?.Invoke(result);
                });
                pending=result.Status==ShopPurchaseStatus.Pending;
                return result;
            }
            var committed=Commit(offer,buyer,price);
            if(committed.Success) coupon=1;
            return committed;
        }
        catch(Exception error)
        {
            GD.PushWarning($"[ShopPurchaseService] Purchase failed: {error.Message}");
            return new(ShopPurchaseStatus.GrantFailed,"购买失败",price);
        }
        finally { if(!pending) { RestoreCoupon(); Release(); } }
    }

    private static ShopPurchaseResult BeginPaidChoice(ShopOfferInstance offer, SamplePlayer buyer, int price,
        IInteractiveReward interactive, Action release, Action<ShopPurchaseResult>? completed)
    {
        bool paid=false, consumed=false, finished=false, opening=true, cancelRequested=false;
        ShopPurchaseResult? finalResult=null;
        void Finish(ShopPurchaseResult result, bool rollback)
        {
            if(finished) return;
            finished=true;
            try
            {
                if(rollback)
                {
                    if(paid) { paid=false;if(GodotObject.IsInstanceValid(buyer)) buyer.RefundGold(price); }
                    if(consumed) { consumed=false;offer.RestorePurchase(); }
                }
            }
            finally { release(); }
            finalResult=result;
            try { completed?.Invoke(result); } catch(Exception error) { GD.PushWarning($"[ShopPurchaseService] Completion listener: {error.Message}"); }
        }
        void Cancel()
        {
            if(finished) return;
            cancelRequested=true;
            if(opening) return;
            interactive.CancelChoice(buyer);
            if(!finished) Finish(new(ShopPurchaseStatus.Cancelled,"选牌已中断，已退还金币",price),true);
        }
        PendingChoices[offer]=Cancel;
        try
        {
            if(!buyer.TrySpendGold(price))
            {
                Finish(new(ShopPurchaseStatus.InsufficientGold,"金币不足",price),false);
                return finalResult!.Value;
            }
            paid=true;
            if(cancelRequested || !ValidBuyer(buyer))
            {
                Finish(new(ShopPurchaseStatus.Cancelled,"购买已中断，已退还金币",price),true);
                return finalResult!.Value;
            }
            // 先消费一份库存，再生成随机候选。放弃同样花费本次机会。
            consumed=true;offer.CommitPurchase();
            if(cancelRequested)
            {
                Finish(new(ShopPurchaseStatus.Cancelled,"购买已中断，已退还金币",price),true);
                return finalResult!.Value;
            }
            if(!interactive.BeginChoice(buyer, selection =>
            {
                if(finished) return;
                if(selection.Outcome==RewardChoiceOutcome.Abandoned)
                    Finish(new(ShopPurchaseStatus.Abandoned,"已放弃选牌",price),false);
                else if(selection.Outcome==RewardChoiceOutcome.Cancelled)
                    Finish(new(ShopPurchaseStatus.Cancelled,"选牌已中断，已退还金币",price),true);
                else
                {
                    var result=GrantPaidChoice(buyer,price,selection.Choice);
                    Finish(result,!result.Success);
                }
            },out string reason))
                Finish(new(ShopPurchaseStatus.RewardUnavailable,reason,price),true);
            opening=false;
            if(cancelRequested && !finished) Cancel();
            return finalResult ?? new(ShopPurchaseStatus.Pending,"已支付金币，请选择卡牌",price);
        }
        catch(Exception error)
        {
            opening=false;
            GD.PushWarning($"[ShopPurchaseService] Choice failed: {error.Message}");
            Finish(new(ShopPurchaseStatus.GrantFailed,"选牌失败，已退还金币",price),true);
            return finalResult!.Value;
        }
    }

    private static bool ValidBuyer(SamplePlayer buyer) => GodotObject.IsInstanceValid(buyer)
        && buyer.IsInsideTree() && !buyer.IsQueuedForDeletion() && !buyer.IsDeadOrDying;

    private static ShopPurchaseResult GrantPaidChoice(SamplePlayer buyer,int price,RewardChoice? choice)
    {
        if(!ValidBuyer(buyer) || choice==null) return new(ShopPurchaseStatus.Unavailable,"当前无法领取卡牌",price);
        try
        {
            var check=choice.Validate();
            if(!check.Success) return new(ShopPurchaseStatus.RewardUnavailable,check.Reason,price);
            var grant=choice.Grant();
            return grant.Success ? new(ShopPurchaseStatus.Success,"领取成功",price) : new(ShopPurchaseStatus.GrantFailed,grant.Reason,price);
        }
        catch(Exception error)
        {
            GD.PushWarning($"[ShopPurchaseService] Grant failed: {error.Message}");
            return new(ShopPurchaseStatus.GrantFailed,"领取失败",price);
        }
    }

    private static ShopPurchaseResult Commit(ShopOfferInstance offer, SamplePlayer buyer, int price)
    {
        bool paid=false,granted=false;
        try
        {
            if(!GodotObject.IsInstanceValid(buyer) || !buyer.IsInsideTree() || buyer.IsQueuedForDeletion() || buyer.IsDeadOrDying || offer.IsSoldOut)
                return new(ShopPurchaseStatus.Unavailable,"当前无法购买",price);
            if(!offer.Product.CanGrant(buyer,out string reason)) return new(ShopPurchaseStatus.RewardUnavailable,reason,price);
            if(!buyer.TrySpendGold(price)) return new(ShopPurchaseStatus.InsufficientGold,"金币不足",price);
            paid=true;
            bool success=offer.Product.TryGrant(buyer,out reason);
            var reward=new RewardGrantResult(success,reason);
            if(!reward.Success) { buyer.RefundGold(price);paid=false;return new(ShopPurchaseStatus.GrantFailed,reward.Reason,price); }
            granted=true;offer.CommitPurchase();
            return new(ShopPurchaseStatus.Success,"购买成功",price);
        }
        catch(Exception error)
        {
            if(paid && !granted && GodotObject.IsInstanceValid(buyer)) buyer.RefundGold(price);
            GD.PushWarning($"[ShopPurchaseService] Purchase failed: {error.Message}");
            return new(ShopPurchaseStatus.GrantFailed,"购买失败",price);
        }
    }
}
