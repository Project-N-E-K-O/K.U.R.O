using System.Collections.Generic;
using System.Globalization;
using Godot;
using Kuros.Core;

namespace Kuros.Systems.Rewards;

[Tool, GlobalClass]
public partial class ExperienceRewardDefinition : RewardDefinition
{
    /// <summary>沿用玩家现有 Score 升级进度，不直接奖励额外升级或构筑。</summary>
    [Export(PropertyHint.Range, "1,99999,1")] public int Amount { get; set; } = 500;
    public override bool IsValid => Amount > 0;
    public override string GetDisplayName() => string.IsNullOrWhiteSpace(DisplayName) ? "经验奖励" : DisplayName;
    protected override string GetDefaultDescription() => $"获得{Amount}点经验。";
    protected override IReadOnlyDictionary<string, string> GetDescriptionValues() => new Dictionary<string, string>
        { ["Amount"] = Amount.ToString(CultureInfo.InvariantCulture) };
    public override bool CanGrant(GameActor receiver, out string reason)
    {
        if (!base.CanGrant(receiver, out reason)) return false;
        if (receiver is not SamplePlayer actor || actor.Score > int.MaxValue - Amount)
        { reason = "当前无法增加经验"; return false; }
        return true;
    }
    public override bool TryGrant(GameActor receiver, out string reason)
    {
        if (!CanGrant(receiver, out reason)) return false;
        ((SamplePlayer)receiver).AddScore(Amount);
        return true;
    }
}
