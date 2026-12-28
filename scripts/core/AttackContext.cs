using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using Godot;
using Kuros.Core.Events;
using Kuros.Fx;
using Kuros.Scenes;

namespace Kuros.Core;

/// <summary>记录成功拦截的次数，让弹体区分招架与可穿过的免伤。</summary>
public interface IAttackBlockReporter
{
    ulong BlockSequence { get; }
}

/// <summary>世界层投掷效果按实际投掷者锁定房间。世界容器本身可能覆盖多个重叠的房间。</summary>
internal readonly struct WorldAttackRoom
{
    private readonly World2D? _world;
    private readonly RoomScope2D? _room;

    internal WorldAttackRoom(Node2D effect, GameActor? source)
    {
        var member = source ?? effect;
        if (RoomScope2D.TryResolveMember(member, out _room))
            _world = member.GetWorld2D();
    }

    internal bool Allows(Node2D effect, Node2D target)
        => _world != null && GodotObject.IsInstanceValid(effect) && effect.IsInsideTree()
        && !effect.IsQueuedForDeletion() && effect.GetWorld2D() == _world
        && (_room == null || GodotObject.IsInstanceValid(_room) && _room.Contains(effect.GlobalPosition))
        && AttackContext.InRoom(target, _world, _room);
}

/// <summary>一次出击内共享侍者的支援次数和冷却。由持有者推进，投影收回也继续计时。</summary>
internal sealed class AssistCooldown
{
    private int _uses;
    private float _remaining;
    internal bool Ready => _remaining <= 0;

    internal void Tick(float delta) => _remaining = Mathf.Max(0, _remaining - delta);

    internal void Record(int limit, float seconds)
    {
        if (limit <= 0 || ++_uses < limit) return;
        _uses = 0;
        _remaining = Mathf.Max(0, seconds);
    }
}

/// <summary>一次友方部署。身份和权限在入树前确定，战斗目标和输出倍率随本次部署更新。</summary>
public sealed class AttackProfile
{
    // 仅核心召唤的敌人投影有实体脚底，控制台等普通友军继续允许召唤者穿行。
    internal bool SolidReplica { get; init; }
    internal AssistCooldown? SharedAssist { get; init; }
    // 由本次部署维护，在受击侧按命中时刻读取。派生弹体、爆炸和持续区不另乘也不快照。
    internal float DamageMultiplier { get; set; } = 1f;
    public GameActor Beneficiary { get; }
    public TargetableFactions AllowedFactions { get; }
    public bool AllowSelfDamage { get; }
    public bool IsCancelled { get; private set; }
    private GameActor? _attacker;
    private GameActor? _target;

    public AttackProfile(GameActor beneficiary, GameActor? target, TargetableFactions allowedFactions,
        bool allowSelfDamage = false)
    {
        Beneficiary = beneficiary ?? throw new ArgumentNullException(nameof(beneficiary));
        AllowedFactions = allowedFactions;
        AllowSelfDamage = allowSelfDamage;
        _target = target;
    }

    internal void Bind(GameActor attacker)
    {
        if (_attacker != null || IsCancelled || attacker == Beneficiary)
            throw new InvalidOperationException("一次部署只能绑定一个独立的出手者。");
        _attacker = attacker;
        attacker.TreeExiting += Cancel;
    }

    public void SetTarget(GameActor? target)
    {
        if (!IsCancelled) _target = target;
    }

    public void Cancel()
    {
        if (IsCancelled) return;
        IsCancelled = true;
        _target = null;
        if (!GodotObject.IsInstanceValid(_attacker)) return;
        _attacker!.TreeExiting -= Cancel;
        if (_attacker.IsInsideTree())
            EnemyAttackLifetime.Clear(_attacker.GetTree(), new[] { _attacker.GetInstanceId() });
    }

    internal bool Allows(Node receiver)
    {
        if (IsCancelled || !GodotObject.IsInstanceValid(receiver) || receiver.IsQueuedForDeletion()
            || DamageDispatcher.BelongsToActor(receiver, Beneficiary)) return false;
        if (DamageDispatcher.BelongsToActor(receiver, _attacker)) return AllowSelfDamage;
        if (receiver is GameActor { AcceptsAttackContact: false } or IPassThroughHitReceiver) return false;
        // damage_receivable 和未分类节点在旧分发器中可以绕过阵营。部署权限始终先于这些例外。
        return (AllowedFactions & DamageDispatcher.GetFaction(receiver)) != 0;
    }

    public GameActor? ResolveTarget(GameActor attacker)
    {
        if (IsCancelled || attacker != _attacker || !AttackContext.Live(attacker)
            || !AttackContext.Live(Beneficiary) || !AttackContext.Live(_target)
            || _target == attacker || !Allows(_target) || !_target.CanBeAffected(null)
            || !RoomScope2D.TryResolveMember(attacker, out var room)) return null;
        var world = attacker.GetWorld2D();
        return AttackContext.InRoom(Beneficiary, world, room) && AttackContext.InRoom(_target, world, room)
            ? _target : null;
    }

    // 支援只允许本次召唤者。战斗目标验证同时检查部署有效性、同房和存活，不扩大攻击权限。
    internal bool CanSupportOwner(GameActor actor, GameActor target) =>
        target == Beneficiary && target is SamplePlayer { IsFalling: false } && ResolveTarget(actor) != null;
}

/// <summary>实际出手时生成，后续的飞行物、定时炸弹、爆炸共享同一份身份和权限。</summary>
public sealed class AttackContext
{
    private readonly AttackProfile? _profile;
    private readonly World2D _world;
    private readonly RoomScope2D? _room;
    private readonly bool _roomResolved;
    private readonly Node2D? _originalPlayer;
    public GameActor Attacker { get; }
    public GameActor Beneficiary => _profile?.Beneficiary ?? Attacker;
    public float OutgoingDamageMultiplier { get; }
    // null 表示各效果沿用自己的资源配置，不能当成 None 或强制 All。
    public TargetableFactions? FactionLimit => _profile?.AllowedFactions;
    public bool IsRestricted => _profile != null;
    public bool IsCancelled => _profile != null && (_profile.IsCancelled || !Live(Attacker)
        || !Live(Beneficiary) || !InRoom(Attacker, _world, _room) || !InRoom(Beneficiary, _world, _room));

    private AttackContext(SampleEnemy attacker, RoomScope2D? room, bool roomResolved)
    {
        Attacker = attacker;
        OutgoingDamageMultiplier = attacker.OutgoingDamageMultiplier;
        _profile = attacker.CombatProfile;
        _originalPlayer = attacker.PlayerTarget;
        _world = attacker.GetWorld2D();
        _room = room;
        _roomResolved = roomResolved;
    }

    internal static AttackContext? Capture(SampleEnemy attacker)
    {
        if (!GodotObject.IsInstanceValid(attacker) || !attacker.IsInsideTree() || attacker.IsQueuedForDeletion())
            return null;
        bool resolved = RoomScope2D.TryResolveMember(attacker, out var room);
        if (attacker.CombatProfile != null && (attacker.CombatTarget == null || !resolved)) return null;
        return new AttackContext(attacker, room, resolved);
    }

    internal static bool Live([NotNullWhen(true)] GameActor? actor) => GodotObject.IsInstanceValid(actor)
        && actor!.IsInsideTree() && !actor.IsQueuedForDeletion() && !actor.IsDeadOrDying && !actor.IsDowned;

    /// <summary>按真实实例核对普通攻击双方。无分房的独立场景沿用同一物理世界的规则。</summary>
    public static bool SameRoom(Node2D? source, Node2D? target)
        => GodotObject.IsInstanceValid(source) && GodotObject.IsInstanceValid(target)
        && RoomScope2D.TryResolveMember(source!, out var room)
        && InRoom(target!, source!.GetWorld2D(), room);

    // 只从范围附近的物理碰撞获取候选。身体和受击区共用同一接收者，警戒区不提供命中。
    internal static IEnumerable<GameActor> EnemiesInRadius(GameActor source, Vector2 center, float radius)
    {
        if (radius <= 0f) yield break;
        using var circle = new CircleShape2D { Radius = radius };
        foreach (var enemy in EnemiesInShape(source, circle, new Transform2D(0f, center)))
            if (center.DistanceSquaredTo(AimCenter(enemy)) <= radius * radius) yield return enemy;
    }

    internal static IEnumerable<GameActor> EnemiesInShape(GameActor source, Shape2D shape, Transform2D transform,
        uint mask = uint.MaxValue, bool requireHurtArea = false)
    {
        if (!Live(source) || !RoomScope2D.TryResolveMember(source, out var room)) yield break;
        var world = source.GetWorld2D();
        using var query = new PhysicsShapeQueryParameters2D
        {
            Shape = shape, Transform = transform, CollisionMask = mask,
            CollideWithAreas = true, CollideWithBodies = true
        };
        var seen = new HashSet<ulong>();
        int limit = 128;
        var hits = world.DirectSpaceState.IntersectShape(query, limit);
        while (hits.Count == limit)
            hits = world.DirectSpaceState.IntersectShape(query, limit *= 2);
        foreach (var hit in hits)
        {
            if (hit["collider"].As<Node>() is not Node collider || !GodotObject.IsInstanceValid(collider)
                || collider.IsQueuedForDeletion()
                || DamageDispatcher.ResolveDamageReceiver(collider, TargetableFactions.Enemy) is not GameActor enemy
                || !Live(enemy) || !enemy.IsInGroup("enemies")
                || (collider is Area2D && collider != enemy.CombatHitArea)
                || (requireHurtArea && enemy.CombatHitArea != null && collider != enemy.CombatHitArea)
                || !seen.Add(enemy.GetInstanceId()) || !InRoom(enemy, world, room)) continue;
            yield return enemy;
        }
    }

    internal static bool InRoom(Node2D node, World2D world, RoomScope2D? expected)
    {
        if (!GodotObject.IsInstanceValid(node) || !node.IsInsideTree() || node.IsQueuedForDeletion()
            || node.GetWorld2D() != world) return false;
        // 已绑定的房内实例可直接校验，避免每颗追踪弹每帧重复解析整层房间。
        if (expected != null)
        {
            if (!GodotObject.IsInstanceValid(expected) || !expected.IsInsideTree()
                || !expected.Contains(node.GlobalPosition)) return false;
            if (expected.GetParent().IsAncestorOf(node)) return true;
        }
        return RoomScope2D.TryResolveMember(node, out var actual) && actual == expected;
    }

    // 普通攻击物可在出手者退场后独立存活，仍按出手时捕获的房间结算。
    public bool InSourceRoom(Node2D node) => _roomResolved && InRoom(node, _world, _room);
    public bool Contains(Node2D node) => !IsRestricted || InSourceRoom(node);

    internal bool InSourceBounds(Vector2 point)
        => _roomResolved && (_room == null || GodotObject.IsInstanceValid(_room) && _room.Contains(point));

    /// <summary>跟踪射击瞄准启用的受击形状中心。砸地与定点投掷仍使用目标脚下的世界坐标。</summary>
    internal static Vector2 AimCenter(Node2D target)
    {
        var area = target switch
        {
            IPassThroughHitReceiver feedback => feedback.FeedbackArea,
            SamplePlayer player => player.HitArea ?? player.CombatHitArea,
            GameActor actor => actor.CombatHitArea,
            _ => null
        };
        if (!GodotObject.IsInstanceValid(area) || !area!.IsInsideTree()) return target.GlobalPosition;
        foreach (uint owner in area.GetShapeOwners())
            if (!area.IsShapeOwnerDisabled(owner) && area.ShapeOwnerGetShapeCount(owner) > 0)
                return (area.GlobalTransform * area.ShapeOwnerGetTransform(owner)).Origin;
        return area.GlobalPosition;
    }

    public bool Allows(Node receiver) => _profile == null || !IsCancelled && receiver is Node2D node
        && Contains(node) && _profile.Allows(receiver);

    // 部署的攻击区经常只监测玩家层。按出手帧的世界形状查询，不修改原版检测区或依赖上一帧的重叠缓存。
    internal IEnumerable<GameActor> TargetsInShape(Shape2D shape, Transform2D transform, uint mask = uint.MaxValue)
    {
        if (_profile == null || IsCancelled || mask == 0 || !GodotObject.IsInstanceValid(shape)) yield break;
        using var query = new PhysicsShapeQueryParameters2D
        {
            Shape = shape, Transform = transform, CollisionMask = mask,
            CollideWithAreas = true, CollideWithBodies = true
        };
        var seen = new HashSet<ulong>();
        foreach (var result in _world.DirectSpaceState.IntersectShape(query, 256))
        {
            if (IsCancelled) yield break;
            if (result["collider"].As<Node>() is not { } collider || !GodotObject.IsInstanceValid(collider)
                || collider.IsQueuedForDeletion() || !collider.IsInsideTree()) continue;
            // 排除追击、警戒、攻击等大范围 Area，不能把它们当成受击区。
            if (DamageDispatcher.ResolveDamageReceiver(collider, _profile.AllowedFactions, mask) is not GameActor actor
                || !Live(actor)) continue;
            var hit = actor.CombatHitArea;
            if (hit != null ? collider != hit : collider != actor) continue;
            if (seen.Add(actor.GetInstanceId()) && Allows(actor) && actor.CanBeAffected(null)) yield return actor;
        }
    }

    internal IEnumerable<GameActor> TargetsInArea(Area2D? area, uint mask = uint.MaxValue)
    {
        if (_profile == null || area == null || IsCancelled || !Contains(area)) yield break;
        var seen = new HashSet<ulong>();
        foreach (uint owner in area.GetShapeOwners())
        {
            if (area.IsShapeOwnerDisabled(owner)) continue;
            var transform = area.GlobalTransform * area.ShapeOwnerGetTransform(owner);
            for (int i = 0; i < area.ShapeOwnerGetShapeCount(owner); i++)
            {
                foreach (var actor in TargetsInShape(area.ShapeOwnerGetShape(owner, i), transform, mask))
                    if (seen.Add(actor.GetInstanceId())) yield return actor;
                if (IsCancelled || !Contains(area)) yield break;
            }
        }
    }

    // 受限攻击只对实际接受伤害的目标追加击退、眩晕等。格挡与无敌不能被二次效果绕过。
    internal bool TryDamage(GameActor actor, float damage, Vector2 origin, DamageSource source = DamageSource.DirectAttack)
        => _profile != null && Live(actor) && Allows(actor) && actor.CanBeAffected(null)
            && DamageDispatcher.DealDamage(actor, damage, origin, Attacker, source, _profile.AllowedFactions,
                _profile.AllowSelfDamage, requireAcceptedDamage: true);

    // 追踪弹每帧读取。投掷物只在释放时调用一次，之后按世界落点飞行。
    public Node2D? ResolveTarget()
    {
        if (_profile != null) return IsCancelled ? null : _profile.ResolveTarget(Attacker);
        var target = GodotObject.IsInstanceValid(Attacker) && Attacker is SampleEnemy enemy
            ? enemy.CombatTarget : _originalPlayer;
        return GodotObject.IsInstanceValid(target) && target!.IsInsideTree() && !target.IsQueuedForDeletion()
            ? target : null;
    }

    // 定向武器替换原瞄准阵营。派生范围效果沿用自身配置，再受本次部署的权限上限约束。
    public void ApplyPermissions(ref TargetableFactions factions, ref bool allowSelfDamage, bool directed = false)
    {
        if (_profile == null) return;
        factions = directed ? _profile.AllowedFactions : factions & _profile.AllowedFactions;
        allowSelfDamage &= _profile.AllowSelfDamage;
    }

    // 在实例覆盖完成后、入树之前统一注入。显式受限的攻击禁止落回只认识 Attacker 的伤害脚本。
    internal static bool TryBind(Node effect, GameActor? attacker, AttackContext? context)
    {
        if (context is { IsCancelled: true }) return false;
        if (effect is IAttackContextReceiver receiver)
            receiver.AttackContext = context;
        else if (context is { IsRestricted: true } && effect is IAttackerProvider)
            return false;
        if (effect is IAttackerProvider provider) provider.Attacker = context?.Attacker ?? attacker;
        return true;
    }
}

public interface IAttackContextReceiver : IAttackerProvider
{
    AttackContext? AttackContext { get; set; }
}
