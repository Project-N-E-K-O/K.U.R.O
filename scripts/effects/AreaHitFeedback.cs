using System.Collections.Generic;
using Godot;
using Kuros.Core;

namespace Kuros.Effects;

/// <summary>穿透目标进入时受击，停留按伤害间隔触发，区域减速独立于伤害刷新。</summary>
internal sealed class AreaHitFeedback
{
    private readonly Area2D _area;
    private readonly uint _mask;
    private Dictionary<ulong, float> _previous = new();
    private Dictionary<ulong, float> _current = new();

    internal AreaHitFeedback(Area2D area, uint mask, TargetableFactions targets)
    {
        _area = area;
        _mask = mask;
        area.CollisionMask = DamageDispatcher.IncludeFeedback(mask, targets);
    }

    internal void Update(GameActor? attacker, int damage, TargetableFactions targets,
        float delta = 0f, float interval = float.PositiveInfinity, float slowFraction = 0f)
    {
        if (!GodotObject.IsInstanceValid(_area) || !_area.Monitoring || !targets.HasFlag(TargetableFactions.Player)
            || damage <= 0 && slowFraction <= 0) return;
        _current.Clear();
        foreach (var hit in _area.GetOverlappingAreas())
        {
            if (!GodotObject.IsInstanceValid(hit) || hit.IsQueuedForDeletion()
                || (hit.CollisionLayer & IPassThroughHitReceiver.FeedbackLayer) == 0
                || (attacker is Kuros.Fx.RoomBlastSource room && !room.Contains(hit))
                || DamageDispatcher.ResolveDamageReceiver(hit, targets, _mask) is not IPassThroughHitReceiver receiver
                || receiver.FeedbackArea != hit) continue;
            // 两个物理步覆盖渲染帧和物理帧的先后差异。离开、效果卸载后自动失效。
            if (slowFraction > 0)
                receiver.ApplySlow(slowFraction, Mathf.Max(delta, 2f / Engine.PhysicsTicksPerSecond), attacker);
            if (damage <= 0) continue;
            ulong id = hit.GetInstanceId();
            bool entered = !_previous.TryGetValue(id, out float elapsed);
            elapsed += delta;
            if (entered || elapsed >= interval) receiver.OnAttackPassed(damage, attacker, targets);
            _current[id] = elapsed >= interval ? 0f : elapsed;
        }
        (_previous, _current) = (_current, _previous);
    }
}
