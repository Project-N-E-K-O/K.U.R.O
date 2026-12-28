using Godot;
using Kuros.Core;
using Kuros.Core.Interactions;

namespace Kuros.Environments;

/// <summary>全部踏板点亮后允许直接开箱或交给具备破解能力的同伴。奖励由通用宝箱发放。</summary>
[GlobalClass]
public partial class PressurePlateChestAccess : ChestAccessPolicy
{
    [Export] public PressurePlateRoom Room { get; set; } = null!;

    private bool Pending => WorldInteractionFocus.Valid(this) && CanProcess() && WorldInteractionFocus.Valid(Room)
        && WorldInteractionFocus.Valid(Room.Chest) && GetParent() == Room.Chest && Room.Chest.IsEnabled && Room.Chest.AccessPolicy == this
        && !Room.Chest.IsUnlocked && !Room.Chest.IsOpening && !Room.Chest.IsOpened;

    private bool ReadyToOpen => Pending && Room.AllLit;

    internal RewardChest? IndicatorTarget() =>
        Pending && Room.PlayerPresent && Room.PlateCount > 0 && Room.Chest.IsVisibleInTree() ? Room.Chest : null;

    public override long? CompanionWindow => ReadyToOpen ? 1L : null;
    public override bool CanUnlock(GameActor actor) => ReadyToOpen && Room.InRoom(actor)
        && actor is SamplePlayer { IsDeadOrDying: false, IsDowned: false, IsFalling: false, InCompanionFlight: false };
    public override bool CanActivateLocked(GameActor actor) => CanUnlock(actor);
    public override string GetLockedPrompt(GameActor actor) => CanUnlock(actor) ? "[{KEY}]" : "";
    public override void ActivateLocked(GameActor actor)
    {
        if (CanUnlock(actor)) Room.Chest.TryUnlockAndOpen(actor);
    }
}
