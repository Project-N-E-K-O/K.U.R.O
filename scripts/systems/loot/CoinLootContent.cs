using Godot;
using Kuros.Items.Pickups;

namespace Kuros.Systems.Loot;

/// <summary>金币掉落内容；实例枚数由条目控制，每枚金额由此资源控制。</summary>
[GlobalClass]
public partial class CoinLootContent : SceneLootContent
{
    /// <summary>每枚金币增加的余额。例如实例数量 5、CoinAmount 1 表示五枚金币，共增加 5。</summary>
    [Export(PropertyHint.Range, "1,999999,1,or_greater")] public int CoinAmount { get; set; } = 1;

    public override bool IsValid => base.IsValid && CoinAmount > 0;

    protected override bool ConfigureInstance(Node2D node)
    {
        if (node is not Coin coin) return false;
        coin.CoinAmount = CoinAmount;
        return true;
    }
}
