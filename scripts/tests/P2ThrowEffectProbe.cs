using System.Linq;
using System.Threading.Tasks;
using Godot;
using Kuros.Fx;
using Kuros.Items;
using Kuros.Items.World;
using Kuros.Systems.Inventory;

public partial class P2TaskProbe
{
    private async Task CheckSupportBoomerang(SamplePlayer player, InventoryContainer bar)
    {
        var item = GD.Load<ItemDefinition>("res://resources/items/Weapon_Throw_Boomerang.tres");
        var duplicate = new InventoryItemStack(item, 1) { ThrowCooldownRemaining = item.ThrowWeaponCooldown };
        var source = new InventoryItemStack(item, 1);
        var direction = player.FacingRight ? Vector2.Left : Vector2.Right;
        float range = ThrowWeaponLauncher.SupportRange(player, source);
        var origin = player.GlobalPosition + Vector2.Up * range;
        var target = origin + direction * (range / 4);
        var spawned = new System.Collections.Generic.List<Node>();
        void Capture(Node node)
        {
            if (node is RigidBodyWorldItemEntity copy && copy.IsDisposableCopy && copy.LastDroppedBy == player
                || node is BoomerangAttackEffect effect && effect.Attacker == player)
                spawned.Add(node);
        }

        BoomerangAttackEffect Launch()
        {
            int start = spawned.Count;
            GetTree().NodeAdded += Capture;
            try
            {
                Check(ThrowWeaponLauncher.LaunchForSupport(player, 2, source, origin, target),
                    "support launches the exact instant-effect weapon");
            }
            finally { GetTree().NodeAdded -= Capture; }
            var shot = spawned.Skip(start).OfType<BoomerangAttackEffect>().Single();
            Check(shot.GlobalPosition.IsEqualApprox(origin) && shot.Attacker == player
                && source.ThrowCooldownRemaining == item.ThrowWeaponCooldown && source.Quantity == 1,
                "boomerang starts at companion ground position with player credit and original stack cooldown");
            return shot;
        }

        try
        {
            bar.SetStack(1, duplicate);
            bar.SetStack(2, source);
            var shot = Launch();
            await Frames(2);
            Check((shot.GlobalPosition - origin).Dot(direction) > 0 && Mathf.IsEqualApprox(shot.GlobalPosition.Y, origin.Y),
                "boomerang travels horizontally opposite the player's facing");
            await Until(() => (shot.GlobalPosition - target).Dot(direction) > 0);
            Check(source.IsThrowOnCooldown && duplicate.IsThrowOnCooldown,
                "instant effect flies beyond the near target without shortening weapon range");
            shot.Duration = 0; // 走真实到期回收，避免等待整段回程。
            await Until(() => !GodotObject.IsInstanceValid(shot));
            Check(!source.IsThrowOnCooldown && duplicate.IsThrowOnCooldown && bar.GetStack(2) == source,
                "boomerang resets only the source stack, not the first identical weapon");

            var second = Launch();
            var replacement = new InventoryItemStack(item, 1) { ThrowCooldownRemaining = item.ThrowWeaponCooldown };
            bar.SetStack(2, replacement);
            second.Duration = 0;
            await Until(() => !GodotObject.IsInstanceValid(second));
            Check(duplicate.IsThrowOnCooldown && replacement.IsThrowOnCooldown
                && player.InventoryComponent!.SelectedQuickBarSlot == 0,
                "replacing the source during flight cannot reset another weapon's cooldown or change selection");
        }
        finally
        {
            foreach (var node in spawned)
                if (GodotObject.IsInstanceValid(node) && !node.IsQueuedForDeletion()) node.QueueFree();
            bar.SetStack(1, null);
            bar.SetStack(2, null);
            await Frames();
        }
    }
}
