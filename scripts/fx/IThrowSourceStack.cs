using Kuros.Systems.Inventory;

namespace Kuros.Fx
{
    /// <summary>代投效果只允许回写本次出手的武器栈，不能通过物品 ID 查找另一件同名武器。</summary>
    public interface IThrowSourceStack
    {
        void SetThrowSourceStack(InventoryItemStack source);
    }
}
