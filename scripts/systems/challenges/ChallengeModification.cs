using Godot;
using System.Collections.Generic;
using System.Linq;

namespace Kuros.Systems.Challenges;

public partial class ChallengeRoomController
{
    public bool Adjusted { get; private set; }

    // 预览与提交共用一次校验。保留已抽到的目标和战斗进度，不修改目录资源。
    internal bool PrepareAdjustment(ChallengeAdjustment option, out ChallengeDefinition[] next, out string preview)
    {
        next = System.Array.Empty<ChallengeDefinition>();
        preview = "";
        if (Adjusted || EntryClosed || Run == null || Run.IsExternal || !option.Allows(Run)
            || !GodotObject.IsInstanceValid(_arena)) return false;
        bool running = Run.State == ChallengeState.Running;
        int furniture = running ? Run.FurnitureStartCount : CountFurniture();
        var changes = new List<string>();
        next = Run.Definitions.Select(d => (ChallengeDefinition)d.Duplicate()).ToArray();
        foreach (var d in next)
        {
            option.Adjust(d, furniture, running, changes);
            if (!d.IsValid || !Eligible(d)) return false;
        }
        int extra = next.Sum(d => d.ExtraWaves);
        if (changes.Count == 0 || !TryBuildCombatWaves(extra, out _, out _)
            || next.Any(d => d.Objective == ChallengeObjectiveKind.TimedClear &&
                (d.TimeLimit < Settings.MinimumSecondsPerWave * (BaseWaves.Count + extra) || d.TimeLimit <= Run.Elapsed))) return false;
        preview = string.Join("　", changes);
        return true;
    }

    internal bool CommitAdjustment(ChallengeAdjustment option, string expected)
    {
        if (!PrepareAdjustment(option, out var next, out string preview) || preview != expected) return false;
        if (Run!.State == ChallengeState.Ready)
            Run = new ChallengeRun(next, Run.RequiredCompletedObjectives);
        else
            Run.UpdateRunningObjectives(next);
        Adjusted = true;
        return true;
    }
}
