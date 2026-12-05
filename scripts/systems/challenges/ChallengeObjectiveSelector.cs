using System;
using System.Collections.Generic;
using System.Linq;
using Godot;

namespace Kuros.Systems.Challenges;

public static class ChallengeObjectiveSelector
{
    /// <summary>先按数量权重选档，再抽可行组合；谜题独占，限时预算覆盖额外波次。</summary>
    public static IReadOnlyList<ChallengeDefinition>? Select(IReadOnlyList<ChallengeDefinition> candidates,
        ChallengeSettings settings, int baseWaves, RandomNumberGenerator random, out string reason)
    {
        reason = "没有可行的挑战组合";
        if (!settings.IsValid) { reason = "挑战数量或难度配置无效"; return null; }
        var groups = new Dictionary<int,List<(ChallengeDefinition[] Terms,double Weight)>>();
        var chosen = new List<ChallengeDefinition>(); int visited = 0; bool exhausted = false;
        void Search(int start)
        {
            if (++visited > 20000) { exhausted = true; return; }
            if (chosen.Count >= settings.RequiredCompletedObjectives)
            {
                var timed = chosen.FirstOrDefault(d => d.Objective == ChallengeObjectiveKind.TimedClear);
                bool valid = timed == null || timed.TimeLimit >= (baseWaves + chosen.Sum(d => d.ExtraWaves)) * settings.MinimumSecondsPerWave;
                if (valid && settings.CountWeight(chosen.Count) > 0)
                {
                    if (!groups.TryGetValue(chosen.Count,out var group)) groups[chosen.Count] = group = new();
                    group.Add((chosen.ToArray(),chosen.Aggregate(1d,(weight,d)=>Math.Min(1e100,weight*d.Weight))));
                }
            }
            if (chosen.Count >= settings.MaximumObjectives || chosen.Any(d => d.Objective == ChallengeObjectiveKind.External)) return;
            for (int i = start; i < candidates.Count && !exhausted; i++)
            {
                var candidate = candidates[i];
                if (chosen.Any(d => d.Objective == candidate.Objective) || chosen.Count > 0 && candidate.Objective == ChallengeObjectiveKind.External) continue;
                chosen.Add(candidate); Search(i+1); chosen.RemoveAt(chosen.Count-1);
            }
        }
        Search(0);
        if (exhausted) { reason = "挑战组合数量过多，请减少重复目标配置"; return null; }
        if (groups.Count == 0) return null;
        double roll = random.Randf() * groups.Keys.Sum(settings.CountWeight); int count = groups.Keys.Last();
        foreach (int key in groups.Keys) { roll -= settings.CountWeight(key); if (roll < 0) { count = key; break; } }
        var options = groups[count]; roll = random.Randf() * options.Sum(option => option.Weight);
        var selected = options[^1].Terms;
        foreach (var option in options) { roll -= option.Weight; if (roll < 0) { selected = option.Terms; break; } }
        reason = ""; return selected;
    }
}
