using Godot;
using System.Collections.Generic;

namespace Kuros.Systems.Challenges;

[GlobalClass]
public partial class ChallengeAdjustment : Resource
{
    public enum Window { BeforeStart, DuringCombat, Both }
    [Export] public string Title { get; set; } = "调整挑战";
    [Export] public Window Available { get; set; } = Window.BeforeStart;
    [Export(PropertyHint.Range,"0,120,1,or_greater")] public float CombatWindowSeconds { get; set; } = 10;
    [Export(PropertyHint.Range,"0.1,3,0.05")] public float TimeScale { get; set; } = 1;
    [Export] public int DamageLimitDelta { get; set; }
    [Export] public int CounterDelta { get; set; }
    [Export(PropertyHint.Range,"-1,1,0.01")] public float FurnitureRatioDelta { get; set; }
    [Export(PropertyHint.Range,"-10,10,1")] public int ExtraWaveDelta { get; set; }
    [Export(PropertyHint.Range,"-1,1,0.01")] public float BaseRareChanceDelta { get; set; }

    internal bool Allows(ChallengeRun run) => run.State switch {
        ChallengeState.Ready => Available is Window.BeforeStart or Window.Both,
        ChallengeState.Running => (Available is Window.DuringCombat or Window.Both) && run.Elapsed < CombatWindowSeconds,
        _ => false
    };

    internal void Adjust(ChallengeDefinition d, int furniture, bool running, List<string> changes)
    {
        switch (d.Objective)
        {
            case ChallengeObjectiveKind.TimedClear:
                float seconds = Mathf.Round(d.TimeLimit * TimeScale * 10) / 10;
                if (!Mathf.IsEqualApprox(d.TimeLimit, seconds)) changes.Add($"限时 {d.TimeLimit:0.#}→{seconds:0.#}秒");
                d.TimeLimit = seconds;
                break;
            case ChallengeObjectiveKind.DamageLimit:
                int hits = Mathf.Max(0, d.MaxDamageHits + DamageLimitDelta);
                if (hits != d.MaxDamageHits) changes.Add($"容许受伤 {d.MaxDamageHits}→{hits}次");
                d.MaxDamageHits = hits;
                break;
            case ChallengeObjectiveKind.Counters:
                int count = Mathf.Max(1, d.TargetCount + CounterDelta);
                if (count != d.TargetCount) changes.Add($"反制 {d.TargetCount}→{count}次");
                d.TargetCount = count;
                break;
            case ChallengeObjectiveKind.PreserveFurniture:
                int old = d.GetRequiredFurnitureCount(furniture);
                d.FurniturePreserveRatio = Mathf.Clamp(d.FurniturePreserveRatio + FurnitureRatioDelta, .01f, 1);
                int next = d.GetRequiredFurnitureCount(furniture);
                if (next != old) changes.Add($"保留家具 {old}→{next}件");
                if (running) d.TargetCount = next;
                break;
            case ChallengeObjectiveKind.ClearWaves when !running:
                int waves = Mathf.Max(0, d.ExtraWaves + ExtraWaveDelta);
                if (waves != d.ExtraWaves) changes.Add($"额外波次 {d.ExtraWaves}→{waves}");
                d.ExtraWaves = waves;
                break;
        }
    }
}
