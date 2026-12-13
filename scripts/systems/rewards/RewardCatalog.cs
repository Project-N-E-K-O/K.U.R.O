using System;
using System.Collections.Generic;
using Godot;

namespace Kuros.Systems.Rewards;

/// <summary>奖励定义的唯一资料目录，不保存商店库存、玩家余额或宝箱运行状态。</summary>
[Tool, GlobalClass]
public partial class RewardCatalog : Resource
{
    [Export] public Godot.Collections.Array<RewardDefinition> Rewards { get; set; } = new();
    public RewardDefinition? Find(string id)
    {
        foreach (var reward in Rewards) if (reward?.RewardId == id) return reward;
        return null;
    }
    public bool Validate(out string reason)
    {
        var ids = new HashSet<string>(StringComparer.Ordinal);
        foreach (var reward in Rewards)
            if (reward == null || string.IsNullOrWhiteSpace(reward.RewardId) || !reward.IsValid || !ids.Add(reward.RewardId))
            { reason = "奖励目录包含无效或重复 RewardId"; return false; }
        reason = ""; return Rewards.Count > 0;
    }
}
