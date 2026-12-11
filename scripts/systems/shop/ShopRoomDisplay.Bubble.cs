using System;
using Godot;
using Kuros.Core;
using Kuros.Core.Interactions;

namespace Kuros.Systems.Shop;

public partial class ShopRoomDisplay : IWorldInteractionSource
{
    [Export] public PackedScene? BubbleScene { get; set; }
    public Node InteractionNode => this;
    public Vector2 InteractionPosition => FocusedProduct?.InteractionPosition ?? GlobalPosition;
    public bool AutoOpenBubble => true;
    public Node2D BubbleAnchor => FocusedProduct?.GetNodeOrNull<Marker2D>("BubbleAnchor") ?? (Node2D?)FocusedProduct ?? this;
    public GameActor? FindInteractionPlayer() { BindSources(); return _player; }
    public bool IsInteractionAvailable(GameActor actor)
    {
        if(actor is not SamplePlayer buyer || !WorldInteractionFocus.Valid(actor)) return false;
        UpdateFocus(buyer);
        return FocusedProduct!=null;
    }
    public bool HasInteractionBubble(GameActor actor) => FocusedProduct!=null && !FocusedProduct.Offer.IsSoldOut && !FocusedProduct.Offer.IsPurchasing;
    public InteractionBubbleData DescribeBubble(GameActor actor)
    {
        if(actor is not SamplePlayer buyer || FocusedProduct==null) return new("商店","","购买",false,"请靠近商品");
        RefreshInfo(buyer);
        var offer=FocusedProduct!.Offer;
        return new(offer.DisplayName,offer.Description,"购买",CanPurchaseFocused,
            CanPurchaseFocused?(_messageTime>0?_status.Text:""):PurchaseLockReason,offer);
    }
    public bool ConfirmBubble(GameActor actor, InteractionBubbleData expected)
    {
        if(actor is not SamplePlayer buyer || expected.Identity is not ShopOfferInstance offer) return false;
        var result=TryPurchaseFocused(buyer,offer);
        return result.Success || result.Status is ShopPurchaseStatus.Pending or ShopPurchaseStatus.Abandoned;
    }
    public void RetractWorldHint(Action completed) => completed();
}
