using System;
using Godot;

namespace Kuros.Systems.Challenges;
// 保留序列化编号：原 NoDamage 的编号1现在表示可配置的受伤次数上限。
public enum ChallengeObjectiveKind { ClearWaves = 0, DamageLimit = 1, TimedClear = 2, PreserveFurniture = 3, Counters = 4, External = 5 }

[GlobalClass]
public partial class ChallengeDefinition : Resource
{
    [Export] public string ChallengeId { get; set; } = "";
    [Export] public string DisplayName { get; set; } = "";
    [Export] public string NameTextKey { get; set; } = "";
    [Export] public string DescriptionTextKey { get; set; } = "";
    [Export] public string ProgressTextKey { get; set; } = "";
    /// <summary>正式资源使用CSV键；DisplayName仅兼容旧资源及临时自定义名称。</summary>
    public string ResolvedDisplayName => !string.IsNullOrEmpty(NameTextKey) ? ChallengeTexts.Get(NameTextKey)
        : !string.IsNullOrEmpty(DisplayName) ? DisplayName : ChallengeTexts.Get("name." + Objective);
    public string ResolvedProgressTextKey => string.IsNullOrEmpty(ProgressTextKey) ? "progress." + Objective : ProgressTextKey;
    [Export] public bool Enabled { get; set; } = true;
    [Export(PropertyHint.Range, "0,100,1,or_greater")] public float Weight { get; set; } = 1;
    [Export] public ChallengeObjectiveKind Objective { get; set; }
    /// <summary>反制目标次数；家具保护仅在本次运行副本中存储开战时解析出的件数，不作为家具配置入口。</summary>
    [Export(PropertyHint.Range, "1,100,1")] public int TargetCount { get; set; } = 3;
    /// <summary>家具保护要求的保留比例，0.7表示70%；开战时乘以区域内有效家具数量并向上取整。</summary>
    [Export(PropertyHint.Range, "0.01,1,0.01")] public float FurniturePreserveRatio { get; set; } = .7f;
    /// <summary>DamageLimit允许的最大实际受伤次数，包含上限；0表示无伤。</summary>
    [Export(PropertyHint.Range, "0,100,1,or_greater")] public int MaxDamageHits { get; set; } = 3;
    /// <summary>秒，仅TimedClear使用且必须大于0；其他目标设0表示不限制时间。</summary>
    [Export(PropertyHint.Range, "0,600,1,or_greater")] public float TimeLimit { get; set; }
    [Export(PropertyHint.Range, "0,10,1")] public int ExtraWaves { get; set; }
    [Export] public string ExternalObjectiveId { get; set; } = "puzzle_complete";
    public bool IsValid => Enabled && !string.IsNullOrWhiteSpace(ChallengeId) && Enum.IsDefined(Objective)
        && float.IsFinite(Weight) && Weight > 0 && ExtraWaves >= 0 && ExtraWaves <= 10
        && (Objective != ChallengeObjectiveKind.Counters || TargetCount > 0)
        && (Objective != ChallengeObjectiveKind.PreserveFurniture || float.IsFinite(FurniturePreserveRatio)
            && FurniturePreserveRatio > 0 && FurniturePreserveRatio <= 1)
        && (Objective != ChallengeObjectiveKind.DamageLimit || MaxDamageHits >= 0)
        && (Objective != ChallengeObjectiveKind.TimedClear || float.IsFinite(TimeLimit) && TimeLimit > 0)
        && (Objective != ChallengeObjectiveKind.External || !string.IsNullOrWhiteSpace(ExternalObjectiveId));
    public int GetRequiredFurnitureCount(int furnitureCount)
    {
        if (furnitureCount <= 0 || !float.IsFinite(FurniturePreserveRatio)
            || FurniturePreserveRatio <= 0 || FurniturePreserveRatio > 1) return 0;
        // 转为十进制计算，避免5 * 0.8之类整数边界因浮点误差被多取整一件。
        return Math.Max(1, (int)Math.Ceiling(furnitureCount * (decimal)FurniturePreserveRatio));
    }
    public string Description => GetDescription();
    /// <summary>准备阶段可传入当前家具数预览件数；开战后使用运行副本中已经锁定的TargetCount。</summary>
    public string GetDescription(int? furnitureCount = null) => ChallengeTexts.Get(
        string.IsNullOrEmpty(DescriptionTextKey) ? "description." + Objective : DescriptionTextKey,
        ("max_hits", MaxDamageHits), ("seconds", TimeLimit), ("extra_waves", ExtraWaves),
        ("target", Objective == ChallengeObjectiveKind.PreserveFurniture && furnitureCount.HasValue
            ? GetRequiredFurnitureCount(furnitureCount.Value) : TargetCount));
}
