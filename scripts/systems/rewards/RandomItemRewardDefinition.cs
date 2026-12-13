using Godot;
using Kuros.Core;
using Kuros.Items;

namespace Kuros.Systems.Rewards;

/// <summary>只在生成商品时抽一次物品，随后使用具体 ItemRewardDefinition 展示与发放。</summary>
[Tool, GlobalClass]
public partial class RandomItemRewardDefinition : RewardDefinition
{
    [Export] public Godot.Collections.Array<ItemDefinition> Candidates { get; set; } = new();
    [Export(PropertyHint.Range, "1,9999,1")] public int Quantity { get; set; } = 1;
    public override bool IsValid
    {
        get
        {
            if (Quantity <= 0) return false;
            foreach (var item in Candidates)
                if (item != null && item.ItemId.Length > 0 && item.ItemId != "empty_item" && item.MaxStackSize > 0) return true;
            return false;
        }
    }
    protected override string GetDefaultDescription() => "生成商品时确定一件物品";
    public override RewardDefinition? Resolve(RandomNumberGenerator random)
    {
        if (!IsValid) return null;
        var items = new System.Collections.Generic.List<ItemDefinition>();
        foreach (var item in Candidates)
            if (item != null && item.ItemId.Length > 0 && item.ItemId != "empty_item" && item.MaxStackSize > 0) items.Add(item);
        return new ItemRewardDefinition
        {
            RewardId = RewardId, Item = items[random.RandiRange(0, items.Count - 1)], Quantity = Quantity,
            DisplayName = DisplayName, Icon = Icon, DescriptionTemplate = DescriptionTemplate
        };
    }
    public override bool TryGrant(GameActor receiver, out string reason)
    {
        reason = "随机物品需要先生成具体商品";
        return false;
    }
}
