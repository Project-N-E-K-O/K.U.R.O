using System;
using Godot;
using Kuros.Systems.Rewards;

namespace Kuros.Systems.Shop;

public enum ShopRarity { Common, Rare }

/// <summary>商品的售价、初始库存和展示覆盖。售出状态只存于 ShopOfferInstance，不改共享资源。</summary>
[GlobalClass]
public partial class ShopOfferDefinition : Resource
{
    [ExportGroup("Identity")]
    [Export] public string OfferId { get; set; } = "";
    [Export] public RewardDefinition? Product { get; set; }
    [Export] public ShopRarity Rarity { get; set; }
    [ExportGroup("Sale")]
    [Export(PropertyHint.Range, "0,999999,1")] public int BasePrice { get; set; } = 10;
    [Export(PropertyHint.Range, "1,9999,1")] public int Stock { get; set; } = 1;
    [Export(PropertyHint.Range, "0,100,0.1,or_greater")] public float SelectionWeight { get; set; } = 1;
    [ExportGroup("Presentation Overrides")]
    [Export] public Texture2D? IconOverride { get; set; }
    [Export] public string NameOverride { get; set; } = "";
    [Export(PropertyHint.MultilineText)] public string DescriptionOverride { get; set; } = "";
    public bool IsValid => !string.IsNullOrWhiteSpace(OfferId) && BasePrice >= 0 && Stock > 0 && Product?.IsValid == true;

    public ShopOfferInstance? Resolve(RandomNumberGenerator random, Texture2D? fallbackIcon = null)
    {
        if (!IsValid) return null;
        var product = Product!.Resolve(random);
        if (product?.IsValid != true) return null;
        try
        {
            return new ShopOfferInstance(OfferId, product, BasePrice, Stock,
                IconOverride ?? product.GetIcon() ?? fallbackIcon ?? GD.Load<Texture2D>("res://assets/art/godot_icon.png"),
                string.IsNullOrWhiteSpace(NameOverride) ? product.GetDisplayName() : NameOverride,
                string.IsNullOrWhiteSpace(DescriptionOverride) ? product.GetDescription() : DescriptionOverride, Rarity);
        }
        catch (InvalidOperationException error)
        {
            GD.PushWarning($"[ShopOfferDefinition] {error.Message}");
            return null;
        }
    }
}
