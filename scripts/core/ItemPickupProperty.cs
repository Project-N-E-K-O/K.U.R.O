using Godot;
using Kuros.Items;
using Kuros.Actors.Heroes;

namespace Kuros.Core
{
	/// <summary>
	/// 物品拾取属性 - 拾取物品时自动添加到玩家物品栏
	/// 整份物品都能入槽时才允许拾取。
	/// </summary>
	public partial class ItemPickupProperty : PickupProperty
	{
		[ExportGroup("Item")]
		[Export] public ItemDefinition? Item { get; set; }
		[Export(PropertyHint.Range, "1,9999,1")]
		public int Quantity { get; set; } = 1;

		// 该类拾取后会移除整个节点，不支持像世界物品那样保留剩余数量。
		public override bool CanPickupByActor(GameActor actor) =>
			base.CanPickupByActor(actor) && Item != null && Quantity > 0
			&& actor is SamplePlayer player && player.InventoryComponent?.GetSmartAddCapacity(Item) >= Quantity;

		protected override void OnPicked(GameActor actor)
		{
			base.OnPicked(actor);

			// 如果是玩家，尝试添加到物品栏
			if (actor is SamplePlayer player && Item != null)
			{
				if (player.InventoryComponent != null)
				{
					int added = player.InventoryComponent.AddItemSmart(Item, Quantity);
					if (added <= 0)
					{
						GD.PrintErr($"ItemPickupProperty: Failed to add {Item.DisplayName} to inventory - inventory may be full");
					}
				}
				else
				{
					GD.PrintErr($"ItemPickupProperty: Player {player.Name} has no InventoryComponent");
				}
			}
			else
			{
				GD.PrintErr($"ItemPickupProperty: Actor is not SamplePlayer or Item is null. Actor: {actor?.GetType().Name}, Item: {Item?.DisplayName}");
			}
		}
	}
}

