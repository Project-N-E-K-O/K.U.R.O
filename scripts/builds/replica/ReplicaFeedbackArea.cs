using System.Collections.Generic;
using Godot;
using Kuros.Core;
using Kuros.Fx;

namespace Kuros.Builds.Replica;

/// <summary>
/// 投影的穿透受击区。挂在角色之内、伤害接收者之外，提供命中表现与有效接触通知。
/// 不修改源角色的 HitArea、阵营、碰撞掩码或攻击目标。
/// </summary>
internal partial class ReplicaFeedbackArea : Node2D, IPassThroughHitReceiver
{
    private GameActor _actor = null!;
    private SamplePlayer _owner = null!;
    private Area2D _source = null!;
    private System.Action? _onHit;
    private bool _useDisabledShape;
    private readonly List<(CollisionShape2D Source, CollisionShape2D Copy)> _shapes = new();
    public Area2D FeedbackArea { get; private set; } = null!;
    public uint FeedbackBodyLayers => IsInstanceValid(_owner)
        ? _owner.CollisionLayer | (_owner.CombatHitArea?.CollisionLayer ?? 0u) : 0u;

    internal static void Install(GameActor actor, SamplePlayer owner, ReplicaModel? model,
        System.Action? onHit = null)
    {
        // 分身没有角色受击区，使用本体的实际形状。敌人投影沿用该型号的受击区和形态切换。
        var template = actor is PlayerReplica ? (GameActor)owner : actor;
        if (template.CombatHitArea is not { } source || !template.IsAncestorOf(source)) return;
        var receiver = new ReplicaFeedbackArea
        {
            _actor = actor, _owner = owner, _source = source, _onHit = onHit,
            _useDisabledShape = model?.UseDisabledHitShapeForFeedback == true,
            FeedbackArea = new Area2D
            {
                CollisionLayer = IPassThroughHitReceiver.FeedbackLayer,
                CollisionMask = 0,
                Monitoring = false
            }
        };
        receiver.AddChild(receiver.FeedbackArea);
        actor.AddChild(receiver);
    }

    internal static Area2D? LureArea(GameActor actor, SamplePlayer owner)
    {
        foreach (var child in actor.GetChildren())
            if (child is ReplicaFeedbackArea receiver && receiver._actor == actor && receiver._owner == owner
                && !receiver.IsQueuedForDeletion() && receiver._shapes.Count > 0
                && IsInstanceValid(receiver.FeedbackArea) && receiver.FeedbackArea.IsInsideTree()
                && !receiver.FeedbackArea.IsQueuedForDeletion())
                return receiver.FeedbackArea;
        return null;
    }

    public override void _Ready()
    {
        foreach (var child in _source.GetChildren())
        {
            if (child is not CollisionShape2D shape) continue;
            // 保留受击形状名称，近战敌人接近诱饵时沿用原有的目标边距计算。
            var copy = new CollisionShape2D { Name = shape.Name, Shape = shape.Shape, Transform = shape.Transform, Disabled = shape.Disabled };
            _shapes.Add((shape, copy));
            FeedbackArea.AddChild(copy);
        }
        SyncArea();
    }

    public override void _PhysicsProcess(double delta) => SyncArea();

    private void SyncArea()
    {
        if (!IsInstanceValid(_source) || !_source.IsInsideTree() || !IsInstanceValid(_owner))
        {
            QueueFree();
            return;
        }
        var template = _actor is PlayerReplica ? (GameActor)_owner : _actor;
        var relative = template.GlobalTransform.AffineInverse() * _source.GlobalTransform;
        if (!Transform.IsEqualApprox(relative)) Transform = relative;
        // 骨骼可能移动区域或单个形状，艺伎变身还会在两套形状间切换。
        foreach (var (shape, copy) in _shapes)
        {
            if (!IsInstanceValid(shape) || shape.GetParent() != _source)
            {
                copy.Disabled = true;
                continue;
            }
            if (copy.Shape != shape.Shape) copy.Shape = shape.Shape;
            if (!copy.Transform.IsEqualApprox(shape.Transform)) copy.Transform = shape.Transform;
            bool disabled = shape.Disabled && !(_useDisabledShape && _shapes.Count == 1);
            if (copy.Disabled != disabled) copy.Disabled = disabled;
        }
    }

    public void OnAttackPassed(int damage, GameActor? attacker, TargetableFactions targets,
        float stunSeconds = 0, PassThroughImpact impact = default)
    {
        if (damage <= 0 || !targets.HasFlag(TargetableFactions.Player)
            || !IsInstanceValid(attacker) || attacker is not SampleEnemy { CombatProfile: null }
            || !AttackContext.Live(_actor) || !AttackContext.Live(_owner) || !CanProcess()
            || _actor is SampleEnemy { CombatProfile.IsCancelled: true }
            || !AttackContext.SameRoom(attacker, _actor) || !AttackContext.SameRoom(_actor, _owner)) return;
        HologramVisualEffect.PlayHit(_actor);
        _onHit?.Invoke();
    }

    public void ApplySlow(float fraction, float seconds, GameActor? attacker) { }
}
