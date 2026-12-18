using System;
using System.Collections.Generic;
using System.Globalization;
using Godot;
using Kuros.Core;

namespace Kuros.Systems.Rewards;

[Tool, GlobalClass]
public partial class HealthRewardDefinition : RewardDefinition
{
    /// <summary>回复的生命值，也是说明模板 {Amount} 的来源。</summary>
    [Export(PropertyHint.Range, "1,99999,1")] public int Amount { get; set; } = 100;
    public override bool IsValid => Amount > 0;
    public override string GetDisplayName() => string.IsNullOrWhiteSpace(DisplayName) ? "生命恢复" : DisplayName;
    protected override string GetDefaultDescription() => $"回复{Amount}点生命。";
    protected override IReadOnlyDictionary<string, string> GetDescriptionValues() => new Dictionary<string, string>
        { ["Amount"] = Amount.ToString(CultureInfo.InvariantCulture) };
    public override bool CanGrant(GameActor receiver, out string reason)
    {
        if (!base.CanGrant(receiver, out reason)) return false;
        if (receiver.CurrentHealth >= receiver.MaxHealth) { reason = "生命值已满"; return false; }
        return true;
    }
    public override bool TryGrant(GameActor receiver, out string reason)
    {
        if (!CanGrant(receiver, out reason)) return false;
        int before = receiver.CurrentHealth;
        receiver.RestoreHealth((int)Math.Min(receiver.MaxHealth, (long)before + Amount));
        if (receiver.CurrentHealth <= before) { reason = "当前无法回复生命"; return false; }
        Kuros.Fx.HealingBurstFx.Spawn(receiver);
        return true;
    }
}
