using Godot;

namespace Kuros.Core;

/// <summary>静态身体可直接在场景中标组，动态对象由 Inspector 开关同步组和正在进行的飞行。</summary>
internal static class FlightPassage
{
    internal const string Group = "flight_passable";
    internal static event System.Action<Node>? Changed;

    internal static void SetAllowed(Node target, bool allowed)
    {
        if (!target.IsInsideTree() || target.IsInGroup(Group) == allowed) return;
        if (allowed) target.AddToGroup(Group);
        else target.RemoveFromGroup(Group);
        Changed?.Invoke(target);
    }
}
