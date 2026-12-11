using Godot;
using Kuros.Core;
using Kuros.Managers;

namespace Kuros.Systems.Rewards;
public enum BuildConsumableKind { FreeRerolls, ExtraOptions }

[Tool, GlobalClass]
public partial class BuildConsumableRewardDefinition : RewardDefinition
{
    [Export] public BuildConsumableKind Kind { get; set; }
    [Export(PropertyHint.Range, "1,7,1")] public int Amount { get; set; } = 1;
    public override bool IsValid => Amount > 0 && System.Enum.IsDefined(Kind);
    public override string GetDisplayName() => string.IsNullOrWhiteSpace(DisplayName)
        ? Kind == BuildConsumableKind.FreeRerolls ? $"免费刷新×{Amount}" : $"下次候选+{Amount}" : DisplayName;
    protected override string GetDefaultDescription() => Kind == BuildConsumableKind.FreeRerolls
        ? $"获得{Amount}次一次性免费刷新，成功刷新时消耗。" : $"下一次升级多显示{Amount}张候选，仍只选一张。";
    public override bool CanGrant(GameActor receiver, out string reason)
    {
        if (!base.CanGrant(receiver, out reason)) return false;
        if (!GodotObject.IsInstanceValid(BuildSelectionManager.Instance)) { reason = "构筑管理器尚未就绪"; return false; }
        return BuildSelectionManager.Instance.CanUseConsumableReward(receiver, out reason);
    }
    public override bool TryGrant(GameActor receiver, out string reason)
    {
        if (!CanGrant(receiver, out reason)) return false;
        BuildSelectionManager.Instance.AddConsumableReward(Kind, Amount); return true;
    }
}
