using System.Collections.Generic;
using Godot;
using Kuros.Actors.Enemies.States;
using Kuros.Actors.Heroes;
using Kuros.Actors.Heroes.States;
using Kuros.Core;
using Kuros.Core.Effects;
using Kuros.Core.Events;
using Kuros.Effects;
using Kuros.Items.Effects;

namespace Kuros.Builds.Replica;

/// <summary>独立的出手者。只跟随本体已执行的操作，不读取输入、不持有背包或注册为玩家。</summary>
public partial class PlayerReplica : GameActor
{
    [Export] public Sprite2D? Weapon { get; set; }
    /// <summary>仅本体和分身之间的行走间距，0 表示仅按脚底实体阻挡。</summary>
    [Export(PropertyHint.Range, "0,500,1")] public float OwnerSpacing { get; set; } = 140;

    private SamplePlayer _source = null!;
    private PlayerWeaponSkillController? _skills;
    private float _damageRatio;
    private bool _rear;
    private float _followDelay;
    private double _elapsed;
    private Queue<(double Due, int Amount, IReadOnlySet<GameActor> Targets, IReadOnlySet<GameActor> OwnerHits)>? _followUps;
    private LaserPointerBeam? _sourceBeam;
    private LaserPointerBeam? _beam;

    internal bool Attached { get; private set; }
    // 部署时确定尺寸，收回转为残留后仍沿用同一组身体、外观和攻击变换。
    internal float SizeMultiplier { get; private set; } = 1;
    // 每段最多上报一次。只有与本体同段、同目标都造成有效伤害才算夹击。
    internal event System.Action<PlayerReplica, bool>? HitResolved;
    internal override bool CreditsPlayerKill => true;
    public override bool AcceptsAttackContact => false;
    public override bool CanBeAffected(ActorEffect? effect) => effect is LaserPointerBeam;

    // GDScript 仍通过原来的双参数入口生成外放投影。
    public void Bind(SamplePlayer source, float damageRatio) => Bind(source, damageRatio, false);

    public void Bind(SamplePlayer source, float damageRatio, bool attached, float followDelay = 0, float sizeMultiplier = 1)
    {
        _source = source;
        _damageRatio = Mathf.Max(0f, damageRatio);
        Attached = attached;
        SizeMultiplier = Mathf.Max(1, sizeMultiplier);
        if (Attached)
        {
            CollisionLayer = CollisionMask = 0;
            OwnerSpacing = 0;
            _followDelay = Mathf.Max(0, followDelay);
        }
        else CollisionMask |= EnemyReplicaBodyLayer;
        // 落点查询与入树后的脚底使用同一个倍率。受击区采用本体局部形状并继承该变换。
        Transform = ScaledBody(source.Transform, Position);
    }

    private Transform2D ScaledBody(Transform2D basis, Vector2 origin) =>
        new(basis.X * SizeMultiplier, basis.Y * SizeMultiplier, origin);

    public override void _Ready()
    {
        base._Ready();
        if (!AttackContext.Live(_source))
        {
            QueueFree();
            return;
        }
        var basis = _source.GlobalTransform;
        GlobalTransform = ScaledBody(basis, GlobalPosition);
        // 与周围家具按脚下位置排序。无纵深排序的场景沿用预制体后层。
        if (GetParent() is CanvasItem { YSortEnabled: true }) ZIndex = _source.ZIndex;
        _source.AttackFrameResolved += FollowAttack;
        if (!Attached)
            _source.MovementRequested += FollowMovement;
        if (!Attached || SizeMultiplier > 1)
        {
            _skills = _source.WeaponSkillController;
            if (_skills != null) _skills.ActiveEffectApplied += FollowVisual;
        }
        SyncPose();
    }

    public override void _ExitTree()
    {
        _followUps?.Clear();
        if (IsInstanceValid(_source))
        {
            _source.MovementRequested -= FollowMovement;
            _source.AttackFrameResolved -= FollowAttack;
        }
        if (IsInstanceValid(_skills)) _skills!.ActiveEffectApplied -= FollowVisual;
    }

    private bool Active => !IsQueuedForDeletion() && IsInsideTree() && CanProcess()
        && AttackContext.Live(_source) && AttackContext.SameRoom(_source, this);

    private bool HoldingThrowable => _source.InventoryComponent?.GetSelectedQuickBarStack()
        is { IsEmpty: false, IsThrowOnCooldown: false, Item.IsThrowable: true };

    private void FollowMovement(Vector2 input, ref Vector2 ownerVelocity)
    {
        if (!Active) return;
        FacingRight = _source.FacingRight ^ _rear;
        // 静止时不做重叠恢复，避免被持续顶住时每帧挪动。
        Velocity = Vector2.Zero;
        if (input.IsZeroApprox()) return;
        var dt = (float)GetPhysicsProcessDeltaTime();
        // 每具同期分身和残留都使用相同的原始输入。只有本体累计各分身施加的接近限制。
        Velocity = LimitApproach(input, GlobalPosition - _source.GlobalPosition, dt);
        MoveReplicaBody();
        ownerVelocity = LimitApproach(ownerVelocity, _source.GlobalPosition - GlobalPosition, dt);
    }

    // 只裁去本步过量的接近分量。保留沿边走位或主动分开的速度，不推开另一方。
    private Vector2 LimitApproach(Vector2 velocity, Vector2 offset, float dt)
    {
        float distance = offset.Length();
        if (OwnerSpacing <= 0 || dt <= 0 || Mathf.IsZeroApprox(distance)) return velocity;
        var outward = offset / distance;
        float closing = -velocity.Dot(outward);
        float allowed = Mathf.Max(0, distance - OwnerSpacing) / dt;
        return velocity + outward * Mathf.Max(0, closing - allowed);
    }

    public override void _Process(double delta)
    {
        if (!Active)
        {
            QueueFree();
            return;
        }
        if (_source.StateMachine?.CurrentState is not PlayerAttackState) _rear = false;
        SyncPose();
        if (_followUps != null)
        {
            _elapsed += delta;
            while (_followUps.TryPeek(out var hit) && hit.Due <= _elapsed)
            {
                _followUps.Dequeue();
                ResolveHits(hit.Targets, hit.Amount, hit.OwnerHits);
            }
        }
        if (_sourceBeam != null && (!IsInstanceValid(_sourceBeam) || _sourceBeam.IsQueuedForDeletion()
            || _source.StateMachine?.CurrentState is not PlayerAttackState))
        {
            if (IsInstanceValid(_beam)) EffectController.RemoveEffect(_beam!);
            _beam = _sourceBeam = null;
        }
    }

    // 在本体脚底局部空间镜像、缩放；攻击区偏移和形状一起放大，不改写共享的 Shape2D。
    private Transform2D Project(Transform2D transform, bool rear)
    {
        var source = _source.GlobalTransform;
        if (!rear && SizeMultiplier == 1) return transform.Translated(GlobalPosition - source.Origin);
        var projected = ScaledBody(source, GlobalPosition);
        if (rear) projected.X = -projected.X;
        return projected * source.AffineInverse() * transform;
    }

    private void SyncPose()
    {
        if (Attached) GlobalPosition = _source.GlobalPosition;
        FacingRight = _source.FacingRight ^ _rear;
        if (ResolveSpineSprite() is { } pose && _source.ResolveSpineSprite() is { } sourcePose)
        {
            pose.GlobalTransform = Project(sourcePose.GlobalTransform, _rear);
            pose.Call("sync_pose", sourcePose);
        }
        if (Weapon == null) return;
        var icon = _source.ItemAttachment?.WeaponIcon;
        Weapon.Visible = IsInstanceValid(icon) && icon!.IsVisibleInTree() && !HoldingThrowable;
        if (!Weapon.Visible) return;
        Weapon.Texture = icon!.Texture;
        Weapon.GlobalTransform = Project(icon.GlobalTransform, _rear);
    }

    // 激光笔的光束是表现，实际伤害走下方各段命中帧。投影不再触发武器技能、被动或电池消耗。
    private void FollowVisual(ItemEffectEntry entry, ActorEffect original)
    {
        if (original is not LaserPointerBeam beam || !Active || HoldingThrowable) return;
        if (IsInstanceValid(_beam)) EffectController.RemoveEffect(_beam!);
        _sourceBeam = beam;
        _beam = (LaserPointerBeam?)entry.InstantiateEffect();
        if (_beam != null)
        {
            _beam.VisualScale = SizeMultiplier;
            ApplyEffect(_beam);
        }
    }

    private void FollowAttack(Area2D area, float damage, ISet<GameActor> controlContacts,
        IReadOnlySet<GameActor> ownerHits, IReadOnlySet<GameActor>? ownerRejected)
    {
        if (!Active || HoldingThrowable || !IsInstanceValid(area) || !area.IsInsideTree()
            || area.IsQueuedForDeletion() || !area.Monitoring
            || !_source.CurrentAttackTargetableFactions.HasFlag(TargetableFactions.Enemy)) return;
        int amount = Mathf.RoundToInt(damage * _damageRatio);
        if (amount <= 0) return;
        if (Attached) GlobalPosition = _source.GlobalPosition;

        // 巨大附身保留本体追击，并补查扩大的范围。不能重试本体被格挡的目标或改写夹击依据。
        IReadOnlySet<GameActor> targets = ownerHits;
        if (!Attached || SizeMultiplier > 1)
        {
            var front = CollectTargets(area, false);
            if (Attached)
            {
                if (ownerRejected != null) front.ExceptWith(ownerRejected);
                front.UnionWith(ownerHits);
            }
            targets = front;
        }
        bool frontOccupied = targets.Count > 0 || (Attached && ownerRejected != null);
        bool rear = false;
        if (!frontOccupied && _source.EffectController?.GetEffect<ReplicaRearEffect>() != null)
        {
            targets = CollectTargets(area, true);
            rear = targets.Count > 0;
        }
        if (_rear != rear)
        {
            _rear = rear;
            SyncPose();
        }
        else FacingRight = _source.FacingRight ^ _rear;
        if (targets.Count == 0) return;
        // 追击锁定这一段的目标、实际本体命中和伤害。到期不重选、不追加击退。
        if (_followDelay > 0)
            (_followUps ??= new()).Enqueue((_elapsed + _followDelay, amount, targets, ownerHits));
        else
            ResolveHits(targets, amount, ownerHits, Attached ? null : controlContacts);
    }

    private HashSet<GameActor> CollectTargets(Area2D area, bool rear)
    {
        var targets = new HashSet<GameActor>();
        var at = Project(area.GlobalTransform, rear);
        foreach (uint owner in area.GetShapeOwners())
        {
            if (area.IsShapeOwnerDisabled(owner)) continue;
            var transform = at * area.ShapeOwnerGetTransform(owner);
            for (int i = 0; i < area.ShapeOwnerGetShapeCount(owner); ++i)
                foreach (var enemy in AttackContext.EnemiesInShape(this, area.ShapeOwnerGetShape(owner, i),
                             transform, area.CollisionMask, requireHurtArea: true))
                    targets.Add(enemy);
        }
        return targets;
    }

    private void ResolveHits(IReadOnlySet<GameActor> targets, int amount,
        IReadOnlySet<GameActor> ownerHits, ISet<GameActor>? controlContacts = null)
    {
        bool accepted = false;
        bool joint = false;
        foreach (var target in targets)
        {
            if (!Active) return;
            if (!AttackContext.Live(target) || !AttackContext.SameRoom(this, target)
                || DamageDispatcher.GetFaction(target) != TargetableFactions.Enemy
                || !DamageDispatcher.DealDamage(target, amount, GlobalPosition, this, DamageSource.DirectAttack,
                    TargetableFactions.Enemy, requireAcceptedDamage: true)) continue;

            accepted = true;
            joint |= ownerHits.Contains(target);
            // 同一段的控制只给首个有效出手者，不能因多个残留分身重叠而重复击退。
            if (controlContacts?.Add(target) == true && Active && AttackContext.SameRoom(this, target)
                && target.StateMachine?.CurrentState is EnemyHitState)
                _source.EffectController?.GetEffect<KnockbackOnAttackEffect>()?.ApplyHit(this, target);
        }
        if (accepted && Active) HitResolved?.Invoke(this, joint);
    }
}
