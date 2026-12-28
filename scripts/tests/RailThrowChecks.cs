using Godot;
using Kuros.Companions;
using Kuros.Core;
using Kuros.Core.Events;
using Kuros.Environments;
using Kuros.Items.World;
using System.Linq;
using System.Threading.Tasks;

public partial class PitChallengeProbe
{
    private async Task CheckRailWeapon()
    {
        var access = (RailTargetAccess)Trial.Chest.AccessPolicy!;
        var enemy = access.Target;
        int slot = Trial.TrialWeaponSlot;
        var action = InputActions.QuickSlot(slot);
        Input.ParseInputEvent(new InputEventAction { Action = action, Pressed = true });
        await Frames(2);
        Input.ParseInputEvent(new InputEventAction { Action = action, Pressed = false });
        await Frames(10);
        Check(slot >= 0 && Player.LeftHandSlotIndex == slot, "select the trial throw weapon");
        var stack = Player.InventoryComponent!.GetSelectedQuickBarStack()!;
        Player.GlobalPosition = access.ReturnGate.GlobalPosition + Vector2.Left * 510;
        await Tap("move_right");
        await Frames(10);
        float Gap() => Mathf.Abs(enemy.GlobalPosition.Y - Player.GlobalPosition.Y);
        await Until(() => Gap() > 830, 480);
        await Tap("throw");
        await Until(() => stack.IsThrowOnCooldown, 60);
        await Until(() => !stack.IsThrowOnCooldown, 180);
        Check(enemy.CurrentHealth == enemy.MaxHealth && !Trial.Chest.IsUnlocked && access.ReturnGate.Visible,
            "missing and catching the boomerang resets its cooldown without unlocking");
        bool lethal = false;
        enemy.DamageTakenDetailed += (_, source, attacker) =>
        {
            if (attacker == Player && source == DamageSource.ThrowImpact && enemy.CurrentHealth == 0) lethal = true;
        };
        await Until(() => Gap() < 140, 480);
        await Tap("throw");
        await Until(() => stack.IsThrowOnCooldown, 60);
        await Frames(10);
        Save("rail-weapon");
        await Until(() => Trial.Chest.IsUnlocked, 180);
        Check(lethal && !Trial.Chest.IsOpening && !Trial.Chest.IsOpened && !access.ReturnGate.Visible,
            "the player's returning weapon defeats the assigned enemy from across the partition");
        var handle = Trial.Chest.GetChildren().OfType<CompanionChestTarget>().Single();
        Check(Trial.EquipCracking() && Trial.Companion.Tasks!.Cracking != null
            && !Trial.Companion.Tasks.TryCommand(P2TaskKind.OpenChest, target: handle),
            "even with cracking the companion cannot take over the unlocked chest");
        await Run("move_left", () => Trial.Chest.CanInteract(Player), 300);
        await Open();
    }

    private async Task CheckRailThrow()
    {
        var platform = Trial.Room.FindChildren("*", "", true, false).OfType<FallMovingPlatform>().Single();
        var enemy = platform.FindChildren("*", "", true, false).OfType<SampleEnemy>().Single();
        var chair = Trial.Room.GetNode<RigidBodyWorldItemEntity>("LaunchChair");
        var item = chair.ItemDefinition!;
        var inventory = Player.InventoryComponent!;
        Player.GlobalPosition = chair.PlatformGroundPosition + Vector2.Left * 210;
        await Frames(8);
        await Tap("take_up");
        await Until(() => inventory.HasFurnitureItem, 90);
        await Frames(35);
        Check(inventory.FurnitureSlotStack?.Item == item && !IsInstanceValid(chair),
            "the player picks up the actual office chair");

        float range = item.GetEffectiveThrowDistance();
        float Distance() => enemy.GlobalPosition.X - Player.GlobalPosition.X;
        await Run("move_back", () => Player.GlobalPosition.Y >= Trial.Chest.GlobalPosition.Y);
        await Run("move_right", () => Distance() <= range, 350);
        Input.ActionPress("move_right");
        try { await Frames(15); }
        finally { Input.ActionRelease("move_right"); }
        await Frames(5);
        Check(Distance() > 0 && Distance() <= range && Player.FacingRight && !Trial.Chest.IsUnlocked,
            "the moving guard is within chair range from the near side");

        // 对准敌人即将经过的地面行，给起手动画和家具飞行留出时间。
        float RowGap() => Mathf.Abs(enemy.GlobalPosition.Y - Player.GlobalPosition.Y);
        await Until(() => RowGap() > platform.Speed * .9f, 300);
        await Until(() => RowGap() <= platform.Speed * .55f, 540);
        bool lethalThrow = false;
        enemy.DamageTakenDetailed += (_, source, attacker) =>
        {
            if (attacker == Player && source == DamageSource.ThrowImpact && enemy.CurrentHealth == 0)
                lethalThrow = true;
        };
        await Tap("throw");
        await Until(() => !inventory.HasFurnitureItem, 90);
        await Frames(6);
        Check(!Trial.Chest.IsUnlocked && enemy.CurrentHealth > 0, "releasing the chair does not unlock the chest");
        Save("rail-throw");
        await Until(() => Trial.Chest.IsUnlocked, 240);
        Check(lethalThrow && !Trial.Chest.IsOpened && !Trial.Chest.CanInteract(Player),
            "a lethal player throw unlocks the distant chest without opening it");
        await Run("move_left", () => Trial.Chest.CanInteract(Player), 330);
        await Open();
    }
}
