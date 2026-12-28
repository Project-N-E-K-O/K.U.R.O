using Godot;
using Kuros.Core;
using Kuros.Core.Events;
using Kuros.Fx;
using Kuros.Items.World;
using Kuros.Scenes;
using System.Collections.Generic;

namespace Kuros.Environments;

/// <summary>整杆接触伤害。宿主仅在本房追踪期间、转臂更新后调用。</summary>
[Tool, GlobalClass]
public partial class RotorHitArea : Area2D
{
    [Export] public CollisionShape2D ContactShape { get; set; } = null!;
    [Export(PropertyHint.Range, "0,200,1")] public int PlayerDamage { get; set; } = 10;
    [Export(PropertyHint.Range, "0,200,1")] public int FurnitureDamage { get; set; } = 10;
    [Export(PropertyHint.Range, "0.05,5,0.05")] public float HitInterval { get; set; } = .75f;
    [Export(PropertyHint.Range, "0,1000,10")] public float KnockbackDistance { get; set; }
    [Export(PropertyHint.Range, "0.01,2,0.01")] public float KnockbackDuration { get; set; } = .2f;

    private const TargetableFactions Targets = TargetableFactions.Player | TargetableFactions.WorldItem;
    private readonly PhysicsShapeQueryParameters2D _query = new();
    private readonly Dictionary<ulong, double> _nextHit = new();
    private RoomBlastSource? _source;
    private double _clock;

    internal void Tick(RoomScope2D scope, SamplePlayer player, double delta)
    {
        if (!IsInsideTree() || !CanProcess() || !IsVisibleInTree() || IsQueuedForDeletion()
            || !IsInstanceValid(ContactShape) || ContactShape.Disabled || ContactShape.Shape == null
            || !IsAncestorOf(ContactShape) || !AttackContext.InRoom(this, GetWorld2D(), scope)) return;

        if (!IsInstanceValid(_source) || _source!.Scope != scope || _source.Player != player)
        {
            Stop();
            _source = new RoomBlastSource
            {
                Scope = scope, Player = player, CollisionLayer = 0, CollisionMask = 0,
                ProcessMode = ProcessModeEnum.Disabled
            };
            AddChild(_source, @internal: InternalMode.Back);
        }

        _clock += delta;
        // 实体碰撞已经拦住了玩家，家具也会在下一步转动前挡杆。
        // 用当前朝向的扩边矩形直接查身体，避免重复命中角色的子区域。
        _query.Shape = ContactShape.Shape;
        _query.Transform = ContactShape.GlobalTransform;
        _query.CollisionMask = CollisionMask;
        foreach (var hit in GetWorld2D().DirectSpaceState.IntersectShape(_query))
        {
            if (_source is not { Active: true }) break;
            if (hit["collider"].AsGodotObject() is not PhysicsBody2D body
                || DamageDispatcher.ResolveDamageReceiver(body, Targets, CollisionMask) is not Node2D target)
                continue;

            int damage;
            if (target == player) damage = PlayerDamage;
            else if (body is StaticBody2D && target is RigidBodyWorldItemEntity
                     { ItemDefinition.IsFurniture: true, IsPickupAvailable: true, Destructible: true, CurrentHP: > 0 })
                damage = FurnitureDamage;
            else continue;

            ulong id = target.GetInstanceId();
            if (damage <= 0 || _nextHit.GetValueOrDefault(id) > _clock
                || !AttackContext.InRoom(target, GetWorld2D(), scope)) continue;
            if (!DamageDispatcher.DealDamage(body, damage, GlobalPosition, _source, DamageSource.AreaEffect,
                Targets, bypassDirectionCheck: true, requireAcceptedDamage: true)) continue;
            if (_source is not { Active: true }) break;
            _nextHit[id] = _clock + Mathf.Max(.05f, HitInterval);
            if (target == player && KnockbackDistance > 0 && ContactShape.Shape is RectangleShape2D rectangle
                && AttackContext.InRoom(player, GetWorld2D(), scope))
                player.ApplyKnockbackDisplacement(PushDirection(player.GlobalPosition, rectangle),
                    KnockbackDistance, Mathf.Max(.01f, KnockbackDuration));
        }
    }

    private Vector2 PushDirection(Vector2 point, RectangleShape2D rectangle)
    {
        // 沿接触面的外法线推开，避免从轴心向外推时把玩家顺着杆身送往宝箱。
        var local = ContactShape.ToLocal(point);
        var toEdge = rectangle.Size * .5f - local.Abs();
        var normal = toEdge.X < toEdge.Y
            ? (local.X < 0 ? Vector2.Left : Vector2.Right)
            : (local.Y < 0 ? Vector2.Up : Vector2.Down);
        return ContactShape.GlobalTransform.BasisXform(normal).Normalized();
    }

    internal void Stop()
    {
        _clock = 0;
        _nextHit.Clear();
        if (!IsInstanceValid(_source)) return;
        _source!.Cancelled = true;
        _source.QueueFree();
        _source = null;
    }

    public override void _ExitTree() => Stop();
}
