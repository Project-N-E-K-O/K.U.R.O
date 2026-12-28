using System.Collections.Generic;
using Godot;
using Kuros.Core;
using Kuros.Scenes;

namespace Kuros.Builds.Replica;

/// <summary>每个投影独立维持引敌。只对空位就近补充，保留其他投影和同伴已吸引的目标。</summary>
internal sealed class ReplicaLure
{
    private readonly List<SampleEnemy> _targets = new();
    private readonly List<(float Distance, SampleEnemy Enemy)> _candidates = new();
    private GameActor? _actor;
    private SamplePlayer? _owner;
    private Area2D? _area;
    private RoomScope2D? _room;
    private float _radiusSquared, _interval, _scanIn;
    private int _count;

    // 暂时没有可引诱的敌人也要继续扫描。
    internal bool Active => _actor != null;

    internal bool Begin(GameActor actor, SamplePlayer owner, float radius, int count, float interval)
    {
        Clear();
        if (count <= 0 || !float.IsFinite(radius) || radius <= 0 || !float.IsFinite(interval) || interval <= 0
            || !AttackContext.Live(actor) || !AttackContext.Live(owner)
            || !RoomScope2D.TryResolveMember(actor, out var room)
            || !AttackContext.InRoom(owner, actor.GetWorld2D(), room)
            || ReplicaFeedbackArea.LureArea(actor, owner) is not { } area) return false;

        _actor = actor;
        _owner = owner;
        _area = area;
        _room = room;
        _radiusSquared = radius * radius;
        _count = count;
        _interval = interval;
        _scanIn = 0;
        Tick(0);
        return Active;
    }

    private void FillVacancies(GameActor actor, Area2D area)
    {
        var world = actor.GetWorld2D();
        foreach (var node in actor.GetTree().GetNodesInGroup("enemies"))
        {
            if (node is not SampleEnemy enemy || !Eligible(enemy) || enemy.Distracted) continue;
            float distance = actor.GlobalPosition.DistanceSquaredTo(enemy.GlobalPosition);
            if (distance <= _radiusSquared && AttackContext.InRoom(enemy, world, _room))
                _candidates.Add((distance, enemy));
        }
        _candidates.Sort(static (a, b) => a.Distance.CompareTo(b.Distance));
        foreach (var (_, enemy) in _candidates)
        {
            if (!enemy.TryDistract(this, actor, area)) continue;
            // TryDistract 会刷新玩家引用，不能接管正在追击其他玩家的敌人。
            if (enemy.PlayerTarget != _owner)
            {
                enemy.ReleaseDistraction(this);
                continue;
            }
            _targets.Add(enemy);
            if (_targets.Count == _count) break;
        }
        _candidates.Clear();
    }

    private static bool Eligible(SampleEnemy enemy) => AttackContext.Live(enemy)
        && enemy.CanBeDistracted && enemy.IsVisibleInTree() && enemy.CanProcess();

    private bool StillDistracted(SampleEnemy enemy) => Eligible(enemy) && enemy.PlayerTarget == _owner
        && enemy.Distracted && enemy.CombatTarget == _actor && AttackContext.Live(_actor)
        && enemy.GlobalPosition.DistanceSquaredTo(_actor.GlobalPosition) <= _radiusSquared
        && AttackContext.InRoom(enemy, _actor.GetWorld2D(), _room);

    internal void Tick(float dt)
    {
        if (!Active) return;
        if (!AttackContext.Live(_actor) || !AttackContext.Live(_owner)
            || _actor is SampleEnemy { CombatProfile.IsCancelled: true }
            || !AttackContext.InRoom(_actor, _actor.GetWorld2D(), _room)
            || !AttackContext.InRoom(_owner, _actor.GetWorld2D(), _room)
            || !GodotObject.IsInstanceValid(_area) || !_area!.IsInsideTree()
            || _area.IsQueuedForDeletion() || !_actor.IsAncestorOf(_area))
        {
            Clear();
            return;
        }
        for (int i = _targets.Count - 1; i >= 0; i--)
        {
            var enemy = _targets[i];
            if (StillDistracted(enemy)) continue;
            if (GodotObject.IsInstanceValid(enemy)) enemy.ReleaseDistraction(this);
            _targets.RemoveAt(i);
        }
        _scanIn -= dt;
        if (_targets.Count >= _count || _scanIn > 0) return;
        _scanIn = _interval;
        FillVacancies(_actor, _area);
    }

    internal void Clear()
    {
        foreach (var enemy in _targets)
            if (GodotObject.IsInstanceValid(enemy)) enemy.ReleaseDistraction(this);
        _targets.Clear();
        _actor = null;
        _owner = null;
        _area = null;
        _room = null;
    }
}
