using Godot;
using Kuros.Items.Pickups;
using Kuros.Systems.Rewards;

namespace Kuros.Systems.Loot;

/// <summary>将现有奖励资源适配为可弹出的领取物，不复制构筑或发奖规则。</summary>
[GlobalClass]
public partial class RewardLootContent : LootDropContent
{
    [Export] public RewardDefinition? Reward { get; set; }
    [Export] public PackedScene? PickupScene { get; set; }
    public override bool IsValid => Reward?.IsValid == true && PickupScene != null;
    public override bool Spawn(LootSpawnContext context)
    {
        if (!IsValid || Reward!.Resolve(context.Random) is not { } reward) return false;
        var instance = PickupScene!.Instantiate();
        if (instance is not RewardPickup pickup) { instance.Free(); return false; }
        pickup.Reward = reward;
        context.AddToWorld(pickup);
        return true;
    }
}
