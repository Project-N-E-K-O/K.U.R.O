using Godot;
using Kuros.Controllers;
using Kuros.Items.World;
using Kuros.Managers;
using System.Linq;
using System.Threading.Tasks;

public partial class MultiLeverProbe
{
    private (Vector2 Inside, Vector2 Outside) SouthDoor()
    {
        var scope = Room.Scope;
        var edge = new Vector2(scope.Bounds.GetCenter().X, scope.Bounds.End.Y);
        return (scope.ToGlobal(edge + Vector2.Up * 245), scope.ToGlobal(edge + Vector2.Down * 290));
    }

    private void CheckNoEncounter()
    {
        Check(!Room.FindChildren("*", "", true, false).Any(n => n is WaveSpawnManager or EnemySpawnManager or BattleArena)
            && !GetTree().GetNodesInGroup("enemies").OfType<Node2D>().Any(e => Room.Scope.Contains(e.GlobalPosition)),
            _sample + " has no enemy spawners, battle barriers or enemies");
    }

    private async Task LeaveAndReturn()
    {
        bool opened = Room.Chest.IsOpened;
        var levers = Room.Access.Levers.ToArray();
        var furniture = Room.GetChildren().OfType<RigidBodyWorldItemEntity>().ToArray();
        furniture[0].RequestDestroy();
        await Until(() => !IsInstanceValid(furniture[0]));
        // 先深入房内，避免只在门口往返而跳过可能存在的入场触发区。
        Player.GlobalPosition = Room.LeftLever.GlobalPosition + Vector2.Down * 100;
        await Frames(8);
        CheckNoEncounter();
        var (inside, outside) = SouthDoor();
        Player.GlobalPosition = inside;
        await Frames(2);
        Player.MoveAndCollide(outside - Player.GlobalPosition);
        Check(!Room.Scope.Contains(Player.GlobalPosition) && Room.Chest.IsOpened == opened,
            "the south exit stays open without changing the chest");
        await Frames(3);
        Player.MoveAndCollide(inside - Player.GlobalPosition);
        Check(Room.Scope.Contains(Player.GlobalPosition), "the player can walk back through the same entrance");
        Player.GlobalPosition = Room.LeftLever.GlobalPosition + Vector2.Down * 100;
        await Frames(8);
        CheckNoEncounter();
        Check(Room.Chest.IsOpened == opened && Room.Access.Levers.SequenceEqual(levers)
            && Room.GetChildren().OfType<RigidBodyWorldItemEntity>().All(furniture.Skip(1).Contains),
            "re-entry preserves the chest, lever layout and destroyed furniture");
    }
}
