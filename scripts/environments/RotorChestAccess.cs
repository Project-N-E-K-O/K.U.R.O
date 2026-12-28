using Godot;
using Kuros.Core;

namespace Kuros.Environments;

/// <summary>玩家从尾端靠近，或由已受命的同伴在同一宝箱旁代开。两种方式均由玩家收取奖励。</summary>
[GlobalClass]
public partial class RotorChestAccess : ChestAccessPolicy
{
    [Export] public RotorRoom Room { get; set; } = null!;

    private bool Bound => IsInstanceValid(Room) && IsInsideTree() && !IsQueuedForDeletion()
        && IsInstanceValid(Room.Chest) && Room.Chest.AccessPolicy == this && Room.Chest.IsAncestorOf(this);
    public override long? CompanionWindow => Bound && Room.Visit is long visit && Room.CanDispatch ? visit : null;
    public override bool CanUnlock(GameActor actor) => Bound && actor == Room.Player && Room.Visit.HasValue
        && (Room.RearOpen || Room.CompanionArrived);
    public override bool CanActivateLocked(GameActor actor) => Bound && actor == Room.Player && Room.RearOpen;
    public override string GetLockedPrompt(GameActor actor) => CanActivateLocked(actor) ? "[{KEY}]" : "";
    public override void ActivateLocked(GameActor actor)
    {
        if (CanActivateLocked(actor)) Room.Chest.TryUnlockAndOpen(actor);
    }
}
