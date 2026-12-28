using Godot;
using Kuros.Environments;
using Kuros.Items.World;
using Kuros.Scenes;
using Kuros.Systems.Stage;
using Kuros.UI;
using System.Linq;
using System.Threading.Tasks;

public partial class PitChallengeProbe
{
    private async Task CheckPlateGrid()
    {
        // 只覆盖这次试玩的候选，墙体、模板、相机与房间范围仍由网格生成器装配。
        var stage = GD.Load<PackedScene>("res://scenes/Stage_test.tscn").Instantiate<StageTest>();
        stage.FloorTheme = "B";
        stage.FloorWallSet = GD.Load<GridFloorWallSet>("res://resources/stages/floor_b_wall_set.tres");
        var catalog = GD.Load<RoomCatalog>("res://resources/stages/hotel_room_catalog.tres");
        var definition = catalog.Rooms.Single(d => d.ScenePath == "res://scenes/newlevels/B_challenge_03.tscn");
        Check(definition.FloorTheme == "B" && definition.LayoutKind == RoomLayoutKind.Grid
            && definition.RoomType == RoomType.Challenge && definition.ChallengeKind == ChallengeKind.Puzzle,
            "official B03 catalog entry is a grid puzzle");
        stage.RoomContentScenes = new() { GD.Load<PackedScene>(definition.ScenePath) };
        stage.HiddenRoomCount = 0;
        stage.LayoutSeed = 4959;
        stage.EnableBattleHUD = false;
        var world = stage.GetNode<Node2D>("World");
        var player = world.GetNode<SamplePlayer>("MainCharacter");
        var map = stage.GetNode<StageTestMinimap>("HUD/Minimap");
        AddChild(stage);
        await Frames(430);

        var lobby = world.FindChildren("*", "", true, false).OfType<PressurePlateRoom>().SingleOrDefault();
        Check(lobby != null && lobby.Footprint == new Vector2I(2, 1) && lobby.PlateCount == 2
            && lobby.GetParent() is GridRoomTemplate, "B grid mounts one horizontal double lobby");
        var template = (GridRoomTemplate)lobby!.GetParent();
        var scope = lobby.Scope;
        var anchor = lobby.GetHiddenPortalAnchors().Single();
        Check(scope.Contains(anchor.GlobalPosition) && scope.Contains(anchor.GetArrivalPosition())
            && anchor.GetNodeOrNull<Marker2D>(anchor.ArrivalPointPath) != null,
            "official B03 retains its registered portal and return marker");
        Check(scope.GetParent() == template && RoomScope2D.TryResolveMember(lobby.Chest, out var owner)
            && owner == scope && lobby.Plates.All(p => RoomScope2D.TryResolveMember(p, out var room) && room == scope),
            "grid chest and both plates use the template scope");
        var floor = template.GlobalTransform * template.GetWalkableBounds(scope.Bounds);
        var walls = world.GetNode<StaticBody2D>("Walls").GetChildren().OfType<CollisionShape2D>().ToArray();
        Check(walls.Length > 0 && walls.All(w => !floor.Intersects(w.GlobalTransform * w.Shape.GetRect())),
            "generated walls clear the lobby floor including its internal seam");

        var start = player.GlobalPosition;
        Check(RoomScope2D.TryResolveMember(player, out var origin) && origin != null && origin != scope,
            "grid player starts outside the pressure room");
        var cellSize = scope.Bounds.Size / (Vector2)lobby.Footprint;
        var left = (Vector2I)(world.ToLocal(scope.ToGlobal(scope.Bounds.Position)) / cellSize).Round();
        var plates = lobby.Plates.OrderBy(p => p.GlobalPosition.X).ToArray();
        for (int i = 0; i < plates.Length; i++)
        {
            var plate = plates[i];
            player.GlobalPosition = plate.GlobalPosition;
            await Frames(6);
            var cell = (Vector2I)(world.ToLocal(player.GlobalPosition) / cellSize).Floor();
            Check(cell == left + Vector2I.Right * i && RoomScope2D.TryResolveMember(player, out var current) && current == scope
                && plate.Lit && lobby.LitCount == 1 && !lobby.Chest.TryUnlockAndOpen(player),
                $"grid player presses only the occupied plate in cell {cell}");
            Check(map.HasVisited(left) && map.HasVisited(left + Vector2I.Right),
                "entering the lobby reveals both cells together");
        }

        player.GlobalPosition = start;
        await Frames(6);
        Check(lobby.LitCount == 0, "leaving the lobby releases the last player contact");
        var furniture = lobby.FindChildren("*", "", true, false).OfType<RigidBodyWorldItemEntity>()
            .Where(item => item.CanRidePlatform && item.ItemDefinition?.IsFurniture == true);
        foreach (var (plate, item) in lobby.Plates.Zip(furniture.ToArray()))
            item.GlobalPosition += plate.GlobalPosition - item.PlatformGroundPosition;
        await Frames(6);
        Check(lobby.AllLit && !lobby.Chest.TryUnlockAndOpen(player),
            "furniture holds both plates but another room cannot claim the chest");
        player.GlobalPosition = lobby.Chest.GlobalPosition + Vector2.Down * 125;
        await Frames(6);
        Check(lobby.Chest.CanInteract(player) && lobby.Chest.AccessPolicy!.CanUnlock(player),
            "returning to the mounted lobby allows opening without resetting furniture");

        var completion = lobby.GetChildren().OfType<RoomCompletionController>().Single();
        Check(!completion.IsCompleted && lobby.Chest.TryUnlockAndOpen(player), "grid chest accepts a fully pressed puzzle");
        await Until(() => completion.IsCompleted && lobby.Chest.IsOpened);
        Check(!lobby.Chest.TryUnlockAndOpen(player), "opening completes B03 exactly once");
        stage.QueueFree();
        await Frames(6);
        Check(!IsInstanceValid(stage) && !IsInstanceValid(template) && !IsInstanceValid(scope)
            && !IsInstanceValid(lobby) && !IsInstanceValid(walls[0]), "grid unload frees lobby, scope and walls");
    }
}
