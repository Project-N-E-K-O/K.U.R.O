using System.Collections.Generic;
using Godot;
using Kuros.Core;
using Kuros.Environments;
using Kuros.Scenes;

namespace Kuros.Companions;

/// <summary>每个同伴独立持有战斗状态。由同伴在物理帧推进，使用游戏时间，不读系统时钟。</summary>
[GlobalClass]
public partial class P2CombatReaction : Node
{
    [ExportGroup("Accumulated Stun")]
    /// <summary>滚动窗口内的有效普通受击次数。0 关闭累计眩晕。</summary>
    [Export(PropertyHint.Range, "0,20,1,or_greater")] public int HitsToStun { get; set; } = 3;
    [Export(PropertyHint.Range, "0,30,0.1,or_greater")] public float HitWindowSeconds { get; set; } = 6f;
    [Export(PropertyHint.Range, "0,15,0.1,or_greater")] public float AccumulatedStunDuration { get; set; } = 3f;

    [ExportGroup("Knockback")]
    [Export(PropertyHint.Range, "0,5,0.05,or_greater")] public float KnockbackMultiplier { get; set; } = 1.5f;
    /// <summary>以世界像素限制单次击退距离。0 表示只按倍率和环境碰撞限制。</summary>
    [Export(PropertyHint.Range, "0,3000,1,or_greater")] public float MaxKnockbackDistance { get; set; }
    [Export(PropertyHint.Layers2DPhysics)] public uint ObstacleMask { get; set; } = 1;

    private readonly Queue<double> _hits = new();
    private readonly List<(float Fraction, double Until)> _slows = new();
    private double _clock;
    private float _pendingStun;
    private RoomScope2D? _room;
    private Vector2 _displacement;
    private float _elapsed, _duration;

    internal int HitCount => _hits.Count;
    public bool IsKnockedBack => _elapsed < _duration;
    public float SpeedMultiplier { get; private set; } = 1f;

    private void Prune()
    {
        while (_hits.TryPeek(out var time) && (_clock - time > HitWindowSeconds || HitsToStun <= 0))
            _hits.Dequeue();
    }

    internal void RecordHit(P2CompanionController actor)
    {
        if (HitsToStun <= 0 || HitWindowSeconds <= 0 || AccumulatedStunDuration <= 0) return;
        Prune();
        if (!RoomScope2D.TryResolve(actor, out var room)) return;
        if (room != _room) _hits.Clear();
        _room = room;
        _hits.Enqueue(_clock);
        if (_hits.Count < HitsToStun) return;
        _pendingStun = AccumulatedStunDuration;
        _hits.Clear();
    }

    internal float TakePendingStun()
    {
        float result = _pendingStun;
        _pendingStun = 0;
        return result;
    }

    // 同一强度刷新期限，强减速结束后较弱、尚未过期的效果仍可继续。
    internal void Slow(float fraction, float seconds)
    {
        if (fraction <= 0 || seconds <= 0 || !float.IsFinite(fraction) || !float.IsFinite(seconds)) return;
        fraction = Mathf.Min(fraction, 1);
        double until = _clock + seconds;
        for (int i = _slows.Count - 1; i >= 0; --i)
        {
            var active = _slows[i];
            if (active.Fraction >= fraction && active.Until >= until) return;
            if (active.Fraction <= fraction && active.Until <= until) _slows.RemoveAt(i);
        }
        _slows.Add((fraction, until));
        SpeedMultiplier = Mathf.Min(SpeedMultiplier, 1 - fraction);
    }

    internal void ApplyImpact(P2CompanionController actor, PassThroughImpact impact)
    {
        Slow(impact.SlowFraction, impact.SlowSeconds);
        float distance = impact.Distance * KnockbackMultiplier;
        if (distance <= 0 || !float.IsFinite(distance) || impact.Duration <= 0 || !float.IsFinite(impact.Duration)
            || impact.Direction.IsZeroApprox() || !impact.Direction.IsFinite()
            || !RoomScope2D.TryResolve(actor, out var room)) return;
        _room = room;
        if (MaxKnockbackDistance > 0) distance = Mathf.Min(distance, MaxKnockbackDistance);
        _displacement = impact.Direction.Normalized() * distance;
        _elapsed = 0;
        _duration = impact.Duration;
    }

    internal Vector2 Tick(P2CompanionController actor, float delta)
    {
        _clock += delta;
        Prune();
        SpeedMultiplier = 1;
        for (int i = _slows.Count - 1; i >= 0; --i)
        {
            if (_slows[i].Until <= _clock) _slows.RemoveAt(i);
            else SpeedMultiplier = Mathf.Min(SpeedMultiplier, 1 - _slows[i].Fraction);
        }
        if (_hits.Count == 0 && _pendingStun <= 0 && !IsKnockedBack) _room = null;
        if (_room != null && (!IsInstanceValid(_room) || !_room.Contains(actor.GlobalPosition)))
            ResetCombat();
        if (!IsKnockedBack) return Vector2.Zero;
        // 以累计进度之差计算匀减速位移，末帧落点不依赖刷新率。
        float before = 1 - _elapsed / _duration;
        _elapsed = Mathf.Min(_duration, _elapsed + delta);
        float after = 1 - _elapsed / _duration;
        var step = _displacement * (before * before - after * after);
        var safe = ClipStep(actor, step);
        if (safe != step) _elapsed = _duration;
        return safe;
    }

    private Vector2 ClipStep(P2CompanionController actor, Vector2 step)
    {
        var area = actor.SkillHitArea;
        if (!IsInstanceValid(area) || !actor.IsAncestorOf(area) || !area!.IsInsideTree()) return Vector2.Zero;
        if (ObstacleMask != 0)
            step = PlatformCarryPhysics.ClipMotion(area, step, ObstacleMask, new() { actor.GetRid() });
        if (_room == null || _room.Contains(actor.GlobalPosition + step)) return step;
        float low = 0, safe = 1;
        for (int i = 0; i < 16; ++i)
        {
            float mid = (low + safe) * .5f;
            if (_room.Contains(actor.GlobalPosition + step * mid)) low = mid;
            else safe = mid;
        }
        return step * low;
    }

    internal void ClearHit()
    {
        _hits.Clear();
        _pendingStun = 0;
        _duration = _elapsed = 0;
        _room = null;
    }

    internal void ResetCombat()
    {
        ClearHit();
        _slows.Clear();
        SpeedMultiplier = 1;
    }

    public override void _ExitTree() => ResetCombat();
}
