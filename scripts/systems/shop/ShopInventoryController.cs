using System.Collections.Generic;
using Godot;

namespace Kuros.Systems.Shop;

/// <summary>单个商店房的库存所有者。初始化一次，离开再进入不会重抽；显示与交互读取 Offers。</summary>
public partial class ShopInventoryController : Node
{
    [Export] public ShopCatalog? Catalog { get; set; }
    public IReadOnlyList<ShopOfferInstance> Offers { get; private set; } = System.Array.Empty<ShopOfferInstance>();
    public bool IsInitialized { get; private set; }
    public override void _Ready() => Initialize();
    public override void _ExitTree()
    {
        foreach (var offer in Offers) ShopPurchaseService.CancelPending(offer);
    }
    public void Initialize(RandomNumberGenerator? random = null)
    {
        if (IsInitialized || Catalog == null) return;
        if (random == null) { random = new RandomNumberGenerator(); random.Randomize(); }
        Offers = Catalog.CreateInventory(random);
        IsInitialized = true;
    }
}
