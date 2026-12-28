using Godot;
using Kuros.Core;
using Kuros.Core.Interactions;
using Kuros.Fx;
using Kuros.Scenes;

namespace Kuros.Environments;

/// <summary>轨道靶场只认本实例的目标死亡结算。开箱和发奖仍归 RewardChest。</summary>
[GlobalClass]
public partial class RailTargetAccess : ChestAccessPolicy
{
    [Export] public SampleEnemy Target { get; set; } = null!;
    [Export] public StaticBody2D ReturnGate { get; set; } = null!;
    private SampleEnemy? _bound;
    private ulong _attackOwner;

    public override void _EnterTree()
    {
        if (!IsInstanceValid(Target) || Target.IsDeadOrDying) return;
        _bound = Target;
        GameActor.DeathFinalized += OnDeath;
    }

    public override void _Ready()
    {
        // 目标固定在车上。只免疫强制位移，保留正常攻击、受击和死亡流程。
        if (!OwnsTarget()) return;
        _attackOwner = Target.GetInstanceId();
        Target.ActiveImmunities |= ImmunityFlags.ForcedMovement;
    }

    private bool OwnsTarget()
    {
        // FinalizeDeath 发事件前已 QueueFree，不能用排除待释放对象的通用存活判定。
        return IsInstanceValid(_bound) && _bound == Target && _bound!.IsInsideTree()
            && GetParent() is RewardChest chest && RoomScope2D.TryResolveMember(chest, out var scope)
            && scope != null && scope.GetParent().IsAncestorOf(_bound)
            && _bound.GetWorld2D() == chest.GetWorld2D() && scope.Contains(_bound.GlobalPosition)
            && WorldInteractionFocus.Valid(ReturnGate) && scope.GetParent().IsAncestorOf(ReturnGate);
    }

    private void OnDeath(GameActor actor)
    {
        if (actor != _bound || !actor.IsDeadOrDying || !actor.IsDead || !CanProcess() || !OwnsTarget()
            || GetParent() is not RewardChest chest || chest.AccessPolicy != this || !chest.IsEnabled) return;
        ClearAttacks();
        ReturnGate.Hide();
        ReturnGate.SetDeferred(CollisionObject2D.PropertyName.CollisionLayer, 0);
        ReturnGate.SetDeferred(CollisionObject2D.PropertyName.CollisionMask, 0);
        chest.Unlock();
    }

    private void ClearAttacks()
    {
        if (_attackOwner != 0) EnemyAttackLifetime.Clear(GetTree(), [_attackOwner]);
        _attackOwner = 0;
    }

    public override void _ExitTree()
    {
        GameActor.DeathFinalized -= OnDeath;
        ClearAttacks();
        _bound = null;
        RequestReady();
    }

    public override bool CanUnlock(GameActor actor) => false;
    public override bool CanActivateLocked(GameActor actor) => false;
    public override string GetLockedPrompt(GameActor actor) => "";
    public override void ActivateLocked(GameActor actor) { }
}
