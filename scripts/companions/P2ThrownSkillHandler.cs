using System;
using System.Linq;
using Godot;
using Kuros.Actors.Heroes;
using Kuros.Core;
using Kuros.Core.Interactions;
using Kuros.Environments;
using Kuros.Items;
using Kuros.Items.World;
using Kuros.Scenes;
using Kuros.Systems.Inventory;

namespace Kuros.Companions;

[GlobalClass]
public partial class P2ThrownSkillHandler : P2SupportSkillHandler
{
    [Export] public ItemDefinition? Item { get; set; }
    /// <summary>拾取前高亮的是场上同伴，默认与家具拾取描边一致。</summary>
    [Export] public Color PickupColor { get; set; } = Colors.White;
    [Export(PropertyHint.Range, "0,10,0.1,or_greater")] public float LandingStunDuration { get; set; } = 2;
    [Export(PropertyHint.Range, "1,256,1")] public float LandingStep { get; set; } = 32;
    [Export(PropertyHint.Range, "1,32,1")] public int LandingRings { get; set; } = 12;
    [Export(PropertyHint.Range, "4,32,1")] public int LandingDirections { get; set; } = 12;

    public override string GetHandlerTypeNormalized() => "throw";
    internal override bool AutomaticOnly => true;

    internal override bool Apply(P2SupportExecutor executor, P2SkillChoice choice, out string detail)
    {
        detail = "请靠近同伴后使用拾取动作";
        return false;
    }
}

public partial class P2SupportExecutor : IFallbackPickup
{
    private P2SupportSkillDefinition? _pickupSkill;
    private SpineVisualGroup? _pickupOutline;
    private Color _previousOutline;

    private void UpdatePickupRegistration()
    {
        _pickupSkill = _slots.FirstOrDefault(s => s?.Handler is P2ThrownSkillHandler);
        if (_pickupSkill != null)
        {
            if (!IsInGroup(IFallbackPickup.Group)) AddToGroup(IFallbackPickup.Group);
        }
        else
        {
            SetPickupHighlight(false);
            if (IsInGroup(IFallbackPickup.Group)) RemoveFromGroup(IFallbackPickup.Group);
        }
    }

    void IFallbackPickup.HighlightPickup(bool active) => SetPickupHighlight(active);

    private void SetPickupHighlight(bool active)
    {
        if (IsInstanceValid(_pickupOutline)) _pickupOutline!.OutlineColor = _previousOutline;
        _pickupOutline = null;
        if (!active || _pickupSkill?.Handler is not P2ThrownSkillHandler settings
            || !IsInstanceValid(Actor.VisualGroup)) return;
        _pickupOutline = Actor.VisualGroup;
        _previousOutline = _pickupOutline!.OutlineColor;
        _pickupOutline.OutlineColor = settings.PickupColor;
    }

    Node2D? IFallbackPickup.PickupTarget(GameActor player) => CanPickUp(player) ? Actor : null;

    private bool CanPickUp(GameActor player)
    {
        ResolveDependencies();
        return _pickupSkill?.Handler is P2ThrownSkillHandler { Item: { IsFurniture: true, SpawnEffectOnThrow: false } }
            && !_casting && WorldInteractionFocus.Valid(this) && CanProcess() && _player == player
            && Player.InventoryComponent is { HasFurnitureItem: false } && !Player.InCompanionFlight
            && !WorldInteractionFocus.Reserved(player) && GetSupportSkillCooldownRemainingSeconds(_pickupSkill) <= 0
            && Available() && Actor.CanBePickedUp && !HasHealingField && WithinCastRange(_pickupSkill);
    }

    bool IFallbackPickup.TryPickup(GameActor player)
    {
        if (!CanPickUp(player) || _pickupSkill is not { Handler: P2ThrownSkillHandler settings } skill
            || !RoomScope2D.TryResolve(Actor, out var room)) return false;
        var session = new P2ThrownSession(Actor, Player, settings, room, () => CommitThrow(skill));
        // 隐藏原角色会阻断常规支援。此处由会话自己检查房间、持有者和物品栈。
        Track(skill, float.PositiveInfinity, session.Keep, session.Cancel, interruptible: false);
        return session.Begin();
    }

    private void CommitThrow(P2SupportSkillDefinition skill)
    {
        var decision = SupportDecision.TriggerSupportSkill("local", "throw", skill.SkillId);
        TotalDecisionRequests++;
        LastIntent = decision.Intent;
        LastDecisionAtMs = Time.GetTicksMsec();
        RecordAppliedSkill(skill, decision, "投掷同伴");
        EmitSignal(SignalName.DecisionApplied, LastAppliedDecisionJson);
    }
}

/// <summary>一次拾取只绑定一名同伴、一个临时栈和本次投出的刚体。</summary>
internal sealed class P2ThrownSession(P2CompanionController actor, SamplePlayer player,
    P2ThrownSkillHandler settings, RoomScope2D? room, Action commit) : IBoundFurniture
{
    private readonly PlayerInventoryComponent _inventory = player.InventoryComponent!;
    private InventoryItemStack? _stack;
    private RigidBodyWorldItemEntity? _projectile;
    private bool _throwFacingRight;
    private bool _finished;

    internal bool Begin()
    {
        // 入槽回调可能撤回物品或替换指令。确认成功后再隐藏同伴、挂起原指令。
        long? PickupOrder() => actor.Tasks is { Active: true } tasks ? tasks.TaskId : null;
        var order = PickupOrder();
        _stack = new InventoryItemStack(settings.Item!, 1) { Binding = this };
        if (!_inventory.TryHoldBoundFurniture(_stack, player) || _finished ||
            !WorldInteractionFocus.Valid(actor) || !actor.CanBePickedUp || PickupOrder() != order)
        {
            Finish(null, 0);
            return false;
        }
        actor.Thrown = this;
        actor.ResetMovement();
        actor.Velocity = Vector2.Zero;
        actor.Hide();
        if (!_finished) PlayItemSound(FurnitureSound.Pickup, ThrowableModifiers.None);
        return !_finished;
    }

    // 临时刚体只负责出手与飞行。拾取和落地以真实同伴、实际安全落点为准。
    private void PlayItemSound(FurnitureSound sound, ThrowableModifiers modifiers)
    {
        if (_stack?.Item is { FurnitureAudio: { } profile } item && WorldInteractionFocus.Valid(actor))
            profile.Play(sound, item.EffectiveTier(modifiers, 0), actor.GetWorld2D(), actor.GlobalPosition);
    }

    private bool SameContext() => !_finished && WorldInteractionFocus.Valid(actor) && actor.Thrown == this
        && actor.Player == player && WorldInteractionFocus.Valid(player) && player.InventoryComponent == _inventory
        && !player.IsDeadOrDying && !player.IsDowned && !player.IsFalling && player.IsVisibleInTree()
        && actor.GetWorld2D() == player.GetWorld2D() && RoomScope2D.TryResolve(player, out var current) && current == room;

    internal bool Keep() => SameContext() && (_projectile != null
        ? WorldInteractionFocus.Valid(_projectile) : _inventory.FurnitureSlotStack == _stack);

    public bool TryPlace(GameActor owner, Vector2 point)
    {
        if (player != owner || _projectile != null || !Keep()) return false;
        if (player.TestMove(player.GlobalTransform, point - player.GlobalPosition)) point = player.GlobalPosition;
        Finish(LandingPoint(point), 0, ThrowableModifiers.None);
        return true;
    }

    public ThrowableModifiers FilterModifiers(ThrowableModifiers modifiers) => modifiers with { PassThroughEnemies = false };

    public bool TryLaunch(GameActor owner, RigidBodyWorldItemEntity entity, Vector2 impulse)
    {
        if (owner != player || _projectile != null || !Keep() || entity.LastDroppedBy != player ||
            entity.ItemDefinition != _stack!.Item || impulse.IsZeroApprox() || !entity.TryBindThrowLanding(OnLanding))
            return false;
        _projectile = entity;
        entity.ApplyThrowImpulse(impulse);
        if (!entity.IsInThrowLifecycle || _finished) return false;
        // 与飞行中的 Yui 共用出手方向，避免玩家转身或撞击回弹影响落地朝向。
        _throwFacingRight = entity.ThrowDirection.X > 0;
        _inventory.ClearFurnitureSlot(player);
        commit();
        return true;
    }

    private void OnLanding(Vector2 point, bool landed)
    {
        if (_finished) return;
        var modifiers = _projectile?.Modifiers;
        _projectile = null;
        if (!SameContext()) { Cancel(); return; }
        if (landed) actor.SetVisualFacing(_throwFacingRight);
        Finish(LandingPoint(point), landed ? settings.LandingStunDuration : 0, landed ? modifiers : null);
    }

    private Vector2 LandingPoint(Vector2 point)
    {
        bool Safe(Vector2 candidate)
        {
            if (room != null && !room.Contains(candidate)) return false;
            var ground = FallPhysics.Query(player.GetWorld2D(), candidate);
            return ground.Hazard == null || ground.Supported;
        }
        if (Safe(point)) return point;
        var back = (player.GlobalPosition - point).Normalized();
        if (back.IsZeroApprox()) back = Vector2.Right;
        for (int ring = 1; ring <= settings.LandingRings; ring++)
            for (int i = 0; i < settings.LandingDirections; i++)
            {
                var p = point + back.Rotated(Mathf.Tau * i / settings.LandingDirections) * ring * settings.LandingStep;
                if (Safe(p)) return p;
            }
        return player.GlobalPosition;
    }

    internal void Cancel()
    {
        if (_finished) return;
        // 换房或失去原持有者时，不能从新的位置继续旧房间的指令。
        if (WorldInteractionFocus.Valid(actor) && actor.Thrown == this && !SameContext())
            actor.Tasks?.Cancel();
        Finish(WorldInteractionFocus.Valid(player) ? player.GlobalPosition : null, 0);
    }

    private void Finish(Vector2? point, float stun, ThrowableModifiers? landing = null)
    {
        if (_finished) return;
        _finished = true;
        if (WorldInteractionFocus.Valid(_projectile)) _projectile!.QueueFree();
        if (_stack != null && GodotObject.IsInstanceValid(_inventory) && _inventory.FurnitureSlotStack == _stack)
            _inventory.ClearFurnitureSlot(GodotObject.IsInstanceValid(player) ? player : null);
        if (!GodotObject.IsInstanceValid(actor) || actor.Thrown != this) return;
        actor.Thrown = null;
        if (!WorldInteractionFocus.Valid(actor)) return;
        if (point.HasValue) actor.GlobalPosition = point.Value;
        actor.ResetMovement();
        if (stun > 0) actor.Stun(stun);
        actor.Show();
        if (landing.HasValue) PlayItemSound(FurnitureSound.Land, landing.Value);
    }
}
