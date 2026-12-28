using Godot;
using Kuros.Environments;
using Kuros.Scenes;
using System.Linq;
using System.Threading.Tasks;

public partial class PitChallengeProbe
{
    private async Task CheckRail()
    {
        var access = (RailTargetAccess)Trial.Chest.AccessPolicy!;
        var carriage = (FallMovingPlatform)access.Target.GetParent();
        Check(Trial.Room.Footprint == Vector2I.One && !Trial.Chest.AllowCompanionOpen
            && access.ReturnGate.IsInGroup("flight_passable") && !Trial.Chest.IsUnlocked,
            "one rail enemy guards a player-only chest behind a flyable divider");
        var start = access.Target.GlobalPosition;
        var offset = access.Target.Position;
        await Views("rail");
        Check(access.Target.GlobalPosition.DistanceTo(start) > 90 && access.Target.Position.IsEqualApprox(offset)
            && carriage.TravelOffset.X == 0 && carriage.TravelOffset.Y != 0,
            "the enemy travels exactly once with the vertical carriage");

        if (!Rendered)
        {
            Player.GlobalPosition = access.ReturnGate.GlobalPosition + Vector2.Left * 420;
            await Frames(5);
            Input.ActionPress("move_right");
            try
            {
                await Frames(30);
                await Tap("dash");
                await Frames(45);
            }
            finally { Input.ActionRelease("move_right"); }
            Check(Player.GlobalPosition.X < access.ReturnGate.GlobalPosition.X && !Trial.Chest.IsUnlocked,
                "walking and dashing cannot pass the closed gate");
            await Until(() => Mathf.Abs(access.Target.GlobalPosition.Y - Player.GlobalPosition.Y) < 100, 480);
            Input.ActionPress("attack");
            try { await Frames(58); }
            finally { Input.ActionRelease("attack"); }
            Check(access.Target.CurrentHealth == access.Target.MaxHealth && !Trial.Chest.IsUnlocked,
                "bare fists from the wrong side cannot reach the enemy");
            var other = GD.Load<PackedScene>(Trial.Room.SceneFilePath).Instantiate<GridRoomContent>();
            other.Position = Vector2.Right * Trial.Scope.Bounds.Size.X * 2;
            other.Rotation = .15f;
            other.Name = "SecondOffice";
            AddChild(other);
            await Frames(4);
            var second = other.FindChildren("*", "", true, false).OfType<RailTargetAccess>().Single();
            second.Target.KillForced();
            await Until(() => second.GetParent<RewardChest>().IsUnlocked);
            Check(!Trial.Chest.IsUnlocked && access.ReturnGate.Visible && !second.ReturnGate.Visible,
                "another rotated office opens only its own gate and chest");
            other.QueueFree();
            access.Target.QueueFree();
            await Frames(6);
            Check(!Trial.Chest.IsUnlocked && access.ReturnGate.Visible, "removing a target without death cannot win");
        }

        await Reset();
        await CheckRailThrow();
        await Reset();
        await CheckRailWeapon();
        await Reset();
        await CheckRailFlight();
        Save("rail-cleared");
        await Reset();
    }
}
