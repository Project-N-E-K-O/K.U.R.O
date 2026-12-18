using System;
using System.Collections.Generic;
using System.Linq;

namespace Kuros.Systems.Challenges;
public enum ChallengeState { Ready, Running, Succeeded, Failed }
public readonly record struct ChallengeObjectiveResult(ChallengeDefinition Definition, bool Completed, string Reason);

/// <summary>只记录事实，全部清场后一次评定词条，不查询世界或发奖。</summary>
public sealed class ChallengeRun
{
    public IReadOnlyList<ChallengeDefinition> Definitions { get; private set; }
    public ChallengeDefinition Definition => Definitions[0];
    public IReadOnlyList<ChallengeObjectiveResult> Results { get; private set; } = Array.Empty<ChallengeObjectiveResult>();
    public ChallengeState State { get; private set; }
    public double Elapsed { get; private set; }
    public int CounterCount { get; private set; }
    /// <summary>家具保护开战时的有效家具数量，目标仅依据此快照解析一次。</summary>
    public int FurnitureStartCount { get; private set; }
    /// <summary>正数DamageTaken通知的次数；完全吸收不计，沿用角色已有的伤害合并结算。</summary>
    public int DamageHitCount { get; private set; }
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
    internal void UpdateRunningObjectives(ChallengeDefinition[] definitions) => Definitions = definitions;

    public bool Start(int furnitureCount = 0)
    {
        if (State != ChallengeState.Ready || Definitions.Count == 0 || Definitions.Any(d => !d.IsValid)
            || RequiredCompletedObjectives < 1 || RequiredCompletedObjectives > Definitions.Count
            || Definitions.Select(d => d.Objective).Distinct().Count() != Definitions.Count
            || Definitions.Count > 1 && Definitions.Any(d => d.Objective == ChallengeObjectiveKind.External)) return false;
        var furnitureObjectives = Definitions.Where(d => d.Objective == ChallengeObjectiveKind.PreserveFurniture).ToArray();
        if (furnitureObjectives.Length > 0)
        {
            if (furnitureCount <= 0) return false;
            FurnitureStartCount = furnitureCount;
            foreach (var definition in furnitureObjectives)
                definition.TargetCount = definition.GetRequiredFurnitureCount(furnitureCount);
        }
        State = ChallengeState.Running; return true;
    }
    public void Tick(double delta)
    { if (State == ChallengeState.Running && delta > 0 && double.IsFinite(delta)) Elapsed += delta; }
    public void RecordDamage(int amount)
    {
        if (State != ChallengeState.Running || amount <= 0) return;
        DamageReceived = Math.Min(long.MaxValue - amount, DamageReceived) + amount;
        if (DamageHitCount < int.MaxValue) DamageHitCount++;
    }
    public void RecordCounter()
    { if (State == ChallengeState.Running && CounterCount < int.MaxValue) CounterCount++; }
    public bool CompleteWaves(int furnitureRemaining)
    {
        if (State != ChallengeState.Running || Definitions.Any(d => d.Objective == ChallengeObjectiveKind.External)) return false;
        Results = Definitions.Select(definition => Evaluate(definition, furnitureRemaining)).ToArray();
        State = CompletedObjectives >= RequiredCompletedObjectives ? ChallengeState.Succeeded : ChallengeState.Failed;
        FailureReason = State == ChallengeState.Failed ? string.Join(ChallengeTexts.Get("join.reasons"), Results.Where(r => !r.Completed).Select(r => r.Reason)) : "";
        return State == ChallengeState.Succeeded;
    }
    private ChallengeObjectiveResult Evaluate(ChallengeDefinition definition, int furnitureRemaining)
    {
        string reason = definition.Objective switch
        {
            ChallengeObjectiveKind.DamageLimit when DamageHitCount > definition.MaxDamageHits => ChallengeTexts.Get("failure.damage_limit", ("current", DamageHitCount), ("target", definition.MaxDamageHits)),
            ChallengeObjectiveKind.TimedClear when Elapsed >= definition.TimeLimit => ChallengeTexts.Get("failure.timed_out"),
            ChallengeObjectiveKind.PreserveFurniture when furnitureRemaining < definition.TargetCount => ChallengeTexts.Get("failure.furniture", ("target", definition.TargetCount)),
            ChallengeObjectiveKind.Counters when CounterCount < definition.TargetCount => ChallengeTexts.Get("failure.counters", ("target", definition.TargetCount)),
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
