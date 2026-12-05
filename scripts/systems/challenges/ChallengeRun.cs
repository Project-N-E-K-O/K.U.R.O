using System;
using System.Collections.Generic;
using System.Linq;

namespace Kuros.Systems.Challenges;
public enum ChallengeState { Ready, Running, Succeeded, Failed }
public readonly record struct ChallengeObjectiveResult(ChallengeDefinition Definition, bool Completed, string Reason);

/// <summary>只记录事实，全部清场后一次评定词条，不查询世界或发奖。</summary>
public sealed class ChallengeRun
{
    public IReadOnlyList<ChallengeDefinition> Definitions { get; }
    public ChallengeDefinition Definition => Definitions[0];
    public IReadOnlyList<ChallengeObjectiveResult> Results { get; private set; } = Array.Empty<ChallengeObjectiveResult>();
    public ChallengeState State { get; private set; }
    public double Elapsed { get; private set; }
    public int CounterCount { get; private set; }
    public long DamageReceived { get; private set; }
    public int CompletedObjectives => Results.Count(result => result.Completed);
    public int ExtraWaves => Definitions.Sum(definition => definition.ExtraWaves);
    public int RequiredCompletedObjectives { get; }
    public string FailureReason { get; private set; } = "";
    public bool IsExternal => Definitions.Count == 1 && Definition.Objective == ChallengeObjectiveKind.External;
    public ChallengeRun(ChallengeDefinition definition) : this(new[] { definition }) { }
    public ChallengeRun(IEnumerable<ChallengeDefinition> definitions, int requiredCompletedObjectives = 1)
    {
        Definitions = definitions.Select(definition => (ChallengeDefinition)definition.Duplicate()).ToArray();
        RequiredCompletedObjectives = requiredCompletedObjectives;
    }
    public bool Start()
    {
        if (State != ChallengeState.Ready || Definitions.Count == 0 || Definitions.Any(d => !d.IsValid)
            || RequiredCompletedObjectives < 1 || RequiredCompletedObjectives > Definitions.Count
            || Definitions.Select(d => d.Objective).Distinct().Count() != Definitions.Count
            || Definitions.Count > 1 && Definitions.Any(d => d.Objective == ChallengeObjectiveKind.External)) return false;
        State = ChallengeState.Running; return true;
    }
    public void Tick(double delta)
    { if (State == ChallengeState.Running && delta > 0 && double.IsFinite(delta)) Elapsed += delta; }
    public void RecordDamage(int amount)
    { if (State == ChallengeState.Running && amount > 0) DamageReceived = Math.Min(long.MaxValue - amount, DamageReceived) + amount; }
    public void RecordCounter()
    { if (State == ChallengeState.Running && CounterCount < int.MaxValue) CounterCount++; }
    public bool CompleteWaves(int furnitureRemaining)
    {
        if (State != ChallengeState.Running || Definitions.Any(d => d.Objective == ChallengeObjectiveKind.External)) return false;
        Results = Definitions.Select(definition => Evaluate(definition, furnitureRemaining)).ToArray();
        State = CompletedObjectives >= RequiredCompletedObjectives ? ChallengeState.Succeeded : ChallengeState.Failed;
        FailureReason = State == ChallengeState.Failed ? string.Join("；", Results.Where(r => !r.Completed).Select(r => r.Reason)) : "";
        return State == ChallengeState.Succeeded;
    }
    private ChallengeObjectiveResult Evaluate(ChallengeDefinition definition, int furnitureRemaining)
    {
        string reason = definition.Objective switch
        {
            ChallengeObjectiveKind.NoDamage when DamageReceived > 0 => "玩家受到了伤害",
            ChallengeObjectiveKind.TimedClear when Elapsed >= definition.TimeLimit => "挑战超时",
            ChallengeObjectiveKind.PreserveFurniture when furnitureRemaining < definition.TargetCount => $"保留家具不足{definition.TargetCount}件",
            ChallengeObjectiveKind.Counters when CounterCount < definition.TargetCount => $"反制次数不足{definition.TargetCount}次",
            _ => ""
        };
        return new(definition, reason.Length == 0, reason);
    }
    public bool CompleteExternal(string id)
    {
        if (State != ChallengeState.Running || !IsExternal || Definition.ExternalObjectiveId != id) return false;
        Results = new[] { new ChallengeObjectiveResult(Definition,true,"") };
        State = ChallengeState.Succeeded; return true;
    }
    /// <summary>基础设施故障、死亡等中断；普通目标失败只能在清场时结算。</summary>
    public void Fail(string reason)
    { if (State == ChallengeState.Running) { State = ChallengeState.Failed; FailureReason = reason; } }
}
