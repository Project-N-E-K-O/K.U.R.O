using System.Collections.Generic;
using Godot;

namespace Kuros.Systems.Shop;

/// <summary>商品候选目录，与酒店的房间目录无关。生成器只传入随机数，商品不查找房间或修改楼层。</summary>
[GlobalClass]
public partial class ShopCatalog : Resource
{
    /// <summary>非空时按类别独立抽取；旧 Offers/OfferCount 作为兼容入口。</summary>
    [Export] public Godot.Collections.Array<ShopOfferPool> Pools { get; set; } = new();
    [Export] public Godot.Collections.Array<ShopOfferDefinition> Offers { get; set; } = new();
    [Export(PropertyHint.Range, "1,20,1")] public int OfferCount { get; set; } = 3;
    [Export] public Texture2D? FallbackIcon { get; set; }
    [Export] public Kuros.Systems.Rewards.RewardCatalog? Rewards { get; set; }

    public IReadOnlyList<ShopOfferInstance> CreateInventory(RandomNumberGenerator random)
    {
        var result = new List<ShopOfferInstance>();
        if (Pools.Count > 0)
        {
            foreach (var pool in Pools)
                if (pool != null) Draw(pool.Offers, pool.Count, pool.AllowDuplicates, random, result);
        }
        else Draw(Offers, OfferCount, false, random, result);
        return result.AsReadOnly();
    }

    private void Draw(IEnumerable<ShopOfferDefinition> offers, int count, bool repeat,
        RandomNumberGenerator random, List<ShopOfferInstance> result)
    {
        var candidates = new List<ShopOfferDefinition>();
        var ids = new HashSet<string>();
        foreach (var offer in offers)
            if (offer?.IsValid == true && float.IsFinite(offer.SelectionWeight) && offer.SelectionWeight > 0 && ids.Add(offer.OfferId)) candidates.Add(offer);
        int target = result.Count + System.Math.Clamp(count, 0, 20);
        while (result.Count < target && candidates.Count > 0)
        {
            double total=0; foreach(var candidate in candidates) total+=candidate.SelectionWeight;
            double roll=random.Randf()*total;
            int index=candidates.Count-1;
            for(int i=0;i<candidates.Count;i++) { roll-=candidates[i].SelectionWeight; if(roll<0) { index=i; break; } }
            var selected=candidates[index];
            var instance=selected.Resolve(random,FallbackIcon);
            if (!repeat || instance == null) candidates.RemoveAt(index);
            if(instance!=null) result.Add(instance);
        }
    }
}
