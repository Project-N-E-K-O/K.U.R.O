using System;
using Godot;

namespace Kuros.Systems.Challenges;
public enum ChallengeObjectiveKind { ClearWaves, NoDamage, TimedClear, PreserveFurniture, Counters, External }

[GlobalClass]
public partial class ChallengeDefinition : Resource
{
    [Export] public string ChallengeId { get; set; } = "";
    [Export] public string DisplayName { get; set; } = "";
    [Export] public bool Enabled { get; set; } = true;
    [Export(PropertyHint.Range, "0,100,1,or_greater")] public float Weight { get; set; } = 1;
    [Export] public ChallengeObjectiveKind Objective { get; set; }
    [Export(PropertyHint.Range, "1,100,1")] public int TargetCount { get; set; } = 3;
    [Export(PropertyHint.Range, "1,600,1")] public float TimeLimit { get; set; } = 90;
    [Export(PropertyHint.Range, "0,10,1")] public int ExtraWaves { get; set; }
    [Export] public string ExternalObjectiveId { get; set; } = "puzzle_complete";
    public bool IsValid => Enabled && !string.IsNullOrWhiteSpace(ChallengeId) && Enum.IsDefined(Objective)
        && float.IsFinite(Weight) && Weight > 0 && ExtraWaves >= 0 && ExtraWaves <= 10
        && (Objective is not (ChallengeObjectiveKind.Counters or ChallengeObjectiveKind.PreserveFurniture) || TargetCount > 0)
        && (Objective != ChallengeObjectiveKind.TimedClear || float.IsFinite(TimeLimit) && TimeLimit > 0)
        && (Objective != ChallengeObjectiveKind.External || !string.IsNullOrWhiteSpace(ExternalObjectiveId));
    public string Description => Objective switch
    {
        ChallengeObjectiveKind.NoDamage => "从开启挑战到清场，全程不受到实际伤害。",
        ChallengeObjectiveKind.TimedClear => $"在{TimeLimit:0}秒内清除全部波次。",
        ChallengeObjectiveKind.PreserveFurniture => $"清场时，区域内至少保留{TargetCount}件一次性投掷家具。",
        ChallengeObjectiveKind.Counters => $"清场前成功触发{TargetCount}次反制。",
        ChallengeObjectiveKind.External => "完成本房机关或谜题。",
        _ => $"清除全部敌人，包含额外{ExtraWaves}波。"
    };
}
