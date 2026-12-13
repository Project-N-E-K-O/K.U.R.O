using System;
using Godot;

namespace Kuros.Core.Events;
/// <summary>已实际发生的反制事实；不执行伤害或改变攻击状态。</summary>
public static class CombatChallengeEvents
{
    public static event Action<GameActor, GameActor?>? CounterSucceeded;
    internal static void ReportCounter(GameActor target, GameActor? attacker)
    {
        if (CounterSucceeded == null) return;
        foreach (Action<GameActor, GameActor?> listener in CounterSucceeded.GetInvocationList())
            try { listener(target, attacker); }
            catch (Exception error) { GD.PushWarning($"[CombatChallengeEvents] {error.Message}"); }
    }
}
