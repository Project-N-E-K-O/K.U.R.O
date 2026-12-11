using System;
using Godot;

namespace Kuros.Systems.Challenges;

/// <summary>显式难度与词条数量规则，不使用可能为负数的楼层编号计算难度。</summary>
[Tool, GlobalClass]
public partial class ChallengeSettings : Resource
{
    [Export(PropertyHint.Range, "0,100,1")] public int DifficultyTier { get; set; }
    [Export(PropertyHint.Range, "1,3,1")] public int MaximumObjectives { get; set; } = 3;
    [Export(PropertyHint.Range, "1,3,1")] public int RequiredCompletedObjectives { get; set; } = 1;
    [Export(PropertyHint.Range, "0,100,1")] public float SingleObjectiveWeight { get; set; } = 70;
    [Export(PropertyHint.Range, "0,100,1")] public float TwoObjectiveWeight { get; set; } = 25;
    [Export(PropertyHint.Range, "0,100,1")] public float ThreeObjectiveWeight { get; set; } = 5;
    [Export(PropertyHint.Range, "0,100,1")] public float MultiObjectiveWeightPerTier { get; set; } = 5;
    [Export(PropertyHint.Range, "0.1,2,0.05")] public float TimeLimitScalePerTier { get; set; } = 1;
    /// <summary>仅增加反制目标次数；家具保护由FurniturePreserveRatio决定。</summary>
    [Export(PropertyHint.Range, "0,20,1")] public int TargetCountBonusPerTier { get; set; }
    [Export(PropertyHint.Range, "0,120,1")] public float MinimumSecondsPerWave { get; set; } = 15;
    public bool IsValid => DifficultyTier >= 0 && MaximumObjectives is >= 1 and <= 3
        && RequiredCompletedObjectives >= 1 && RequiredCompletedObjectives <= MaximumObjectives
        && float.IsFinite(SingleObjectiveWeight) && SingleObjectiveWeight >= 0
        && float.IsFinite(TwoObjectiveWeight) && TwoObjectiveWeight >= 0
        && float.IsFinite(ThreeObjectiveWeight) && ThreeObjectiveWeight >= 0
        && float.IsFinite(MultiObjectiveWeightPerTier) && MultiObjectiveWeightPerTier >= 0
        && float.IsFinite(TimeLimitScalePerTier) && TimeLimitScalePerTier > 0
        && float.IsFinite(MinimumSecondsPerWave) && MinimumSecondsPerWave >= 0 && TargetCountBonusPerTier >= 0;
    public double CountWeight(int count) => count switch
    {
        1 => SingleObjectiveWeight,
        2 => TwoObjectiveWeight + (double)DifficultyTier * MultiObjectiveWeightPerTier,
        3 => ThreeObjectiveWeight + (double)DifficultyTier * MultiObjectiveWeightPerTier,
        _ => 0
    };
    public ChallengeDefinition Scale(ChallengeDefinition source)
    {
        var copy = (ChallengeDefinition)source.Duplicate();
        if (copy.Objective == ChallengeObjectiveKind.Counters)
            copy.TargetCount = (int)Math.Min(9999, copy.TargetCount + (long)DifficultyTier * TargetCountBonusPerTier);
        if (copy.Objective == ChallengeObjectiveKind.TimedClear)
            copy.TimeLimit = (float)Math.Clamp(copy.TimeLimit * Math.Pow(TimeLimitScalePerTier, DifficultyTier), .001, 86400);
        return copy;
    }
}
