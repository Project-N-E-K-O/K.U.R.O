using System.Collections.Generic;

namespace Kuros.Systems.Challenges;

/// <summary>只读挑战进度。展示层读取实际目标值，不从说明文字反解析或另行结算挑战。</summary>
public readonly record struct ChallengeObjectiveProgress(ChallengeObjectiveKind Kind, string Name,
    int Current, int Target, string Description, string TextKey = "");

public sealed record ChallengeProgressSnapshot(string Name, ChallengeState State, int CurrentWave,
    int TotalWaves, bool IsExternal, double Elapsed, double? TimeLimit,
    IReadOnlyList<ChallengeObjectiveProgress> Objectives, string FailureReason);
