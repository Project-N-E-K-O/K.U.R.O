using System.Collections.Generic;
using System.Globalization;
using Godot;
using Kuros.Actors.Heroes;
using Kuros.Core;
using Kuros.Items;
using Kuros.Items.Effects;

namespace Kuros.Systems.Rewards;

/// <summary>背包物品奖励。默认展示直接来自 ItemDefinition，不复制一份武器说明。</summary>
[Tool, GlobalClass]
public partial class ItemRewardDefinition : RewardDefinition
{
    [ExportGroup("Item")]
    [Export] public ItemDefinition? Item { get; set; }
    [Export(PropertyHint.Range, "1,9999,1")] public int Quantity { get; set; } = 1;
    public override bool IsValid => Item != null && !string.IsNullOrWhiteSpace(Item.ItemId)
        && Item.ItemId != "empty_item" && Item.MaxStackSize > 0 && Quantity > 0;
    public override string GetDisplayName() => string.IsNullOrWhiteSpace(DisplayName) ? Item?.DisplayName ?? RewardId : DisplayName;
    public override Texture2D? GetIcon() => Icon ?? Item?.Icon;
    protected override string GetDefaultDescription() => Item?.Description ?? "";
    protected override IReadOnlyDictionary<string, string> GetDescriptionValues() => new Dictionary<string, string>
    {
        ["ItemName"] = Item?.DisplayName ?? "", ["Quantity"] = Quantity.ToString(CultureInfo.InvariantCulture)
    };

    private static PlayerInventoryComponent? Inventory(GameActor receiver) =>
        (receiver as SamplePlayer)?.InventoryComponent ?? receiver.GetNodeOrNull<PlayerInventoryComponent>("Inventory");

    public override bool CanGrant(GameActor receiver, out string reason)
    {
        if (!base.CanGrant(receiver, out reason)) return false;
        var inventory = Inventory(receiver);
        if (inventory == null) { reason = "未找到背包"; return false; }
        if (inventory.GetSmartAddCapacity(Item!) < Quantity) { reason = "没有足够的物品栏空间"; return false; }
        return true;
    }

    public override bool TryGrant(GameActor receiver, out string reason)
    {
        if (!CanGrant(receiver, out reason)) return false;
        // AddItemSmart 每次只寻找一个额外空槽；对多槽堆叠分批调用，保持原拾取规则。
        int remaining = Quantity;
        while (remaining > 0)
        {
            int accepted = Inventory(receiver)!.AddItemSmart(Item!, remaining, receiver, showPopupIfFirstTime: false);
            if (accepted <= 0) { reason = "物品栏状态已变化，未能完整发放"; return false; }
            remaining -= accepted;
        }
        Item!.ApplyEffects(receiver, ItemEffectTrigger.OnPickup);
        return true;
    }
}
