using Godot;

namespace Kuros.Systems.Shop;

/// <summary>一个商品类别的独立抽取池；权重只在本池内归一化。</summary>
[GlobalClass]
public partial class ShopOfferPool : Resource
{
    [Export] public string PoolId { get; set; } = "";
    [Export(PropertyHint.Range, "0,20,1")] public int Count { get; set; } = 1;
    [Export] public Godot.Collections.Array<ShopOfferDefinition> Offers { get; set; } = new();
    [Export] public bool AllowDuplicates { get; set; }
}
