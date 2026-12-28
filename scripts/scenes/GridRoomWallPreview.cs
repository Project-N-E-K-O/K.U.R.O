using System.Collections.Generic;
using System.Linq;
using Godot;
using Kuros.Fx;
using Kuros.Systems.Stage;
using WallSide = Kuros.Scenes.GridWallVisual.WallSide;

namespace Kuros.Scenes;

/// <summary>编辑中的单房和独立 F6 共用三面外墙。只生成临时美术，不参与楼层装配。</summary>
[Tool]
public partial class GridRoomWallPreview : Node2D
{
    [Export] public RoomCatalog? Catalog { get; set; }
    [Export] public Godot.Collections.Dictionary<string, GridFloorConfig> Floors { get; set; } = new();

    internal static GridRoomWallPreview? Attach(Node? room)
    {
        if (room is not Node2D || string.IsNullOrEmpty(room.SceneFilePath)) return null;
        // 编辑器内玩法脚本是占位对象，只读导出属性，不运行房间玩法。
        var footprint = room.Get(nameof(GridRoomContent.Footprint));
        if (footprint.VariantType != Variant.Type.Vector2I) return null;
        var scene = GD.Load<PackedScene>("res://scenes/environments/GridRoomWallPreview.tscn");
        if (scene == null) return null;
        var preview = scene.Instantiate<GridRoomWallPreview>();
        if (!preview.Build(room, footprint.AsVector2I()))
        {
            preview.Free();
            return null;
        }

        // 不设置 Owner，保存和另存房间时均不打包临时子树。
        room.AddChild(preview, false, InternalMode.Back);
        return preview;
    }

    private bool Build(Node room, Vector2I footprint)
    {
        var definition = Catalog?.Rooms.FirstOrDefault(d => d != null && d.LayoutKind == RoomLayoutKind.Grid &&
            d.ScenePath == room.SceneFilePath && (d.RoomType.IsRandomMiddle() || d.RoomType == RoomType.Hidden));
        if (definition == null || !Floors.TryGetValue(definition.FloorTheme, out var grid) || grid == null)
            return false;

        if (!TryMeasure(grid, footprint, out var area, out var floor))
        {
            GD.PushWarning($"[GridRoomWallPreview] {room.SceneFilePath} 未找到与 {footprint} 匹配的唯一房间样板。");
            return false;
        }

        var visuals = room.Get(nameof(GridRoomContent.WallVisuals));
        var overrides = visuals.VariantType == Variant.Type.Array ? visuals.AsGodotArray<GridWallVisual>() : null;
        // 正式外墙沿基础格逐段装配，跨格房间只取最外侧，不画内部格线。
        var width = Vector2.Right * area.Size.X;
        var height = Vector2.Down * area.Size.Y;
        var margin = floor.Position - area.Position;
        DrawEdge(WallSide.North, area.Position, width, Vector2.Down * margin.Y, footprint.X);
        DrawEdge(WallSide.West, area.Position, height, Vector2.Right * margin.X, footprint.Y);
        DrawEdge(WallSide.East, area.Position + width, height, Vector2.Left * (area.End.X - floor.End.X), footprint.Y);
        if (GetChildCount() == 0) return false;
        // F6 与整层共用同一套灯光；编辑器仍按原亮度摆放家具。
        if (!Engine.IsEditorHint() && grid.AmbientLighting is { } profile && room is Node2D owner)
        {
            var lighting = new AmbientLighting2D { Name = "AmbientLighting", Profile = profile };
            owner.AddChild(lighting, false, InternalMode.Back);
            lighting.AddRoom(owner, area);
        }
        return true;

        void DrawEdge(WallSide side, Vector2 start, Vector2 length, Vector2 inset, int count)
        {
            var art = GridWallVisual.Resolve(overrides, grid.FloorWallSet, side, GridWallVisual.BoundaryKind.Exterior);
            var span = length / count;
            for (int i = 0; i < count; i++)
            {
                var origin = start + span * i;
                var center = GridWallRenderer.GetBounds(origin, span, inset).GetCenter();
                GridWallRenderer.Draw(this, origin, span, inset, art, exteriorCenter: center);
            }
        }
    }

    private static bool TryMeasure(GridFloorConfig grid, Vector2I footprint, out Rect2 area, out Rect2 floor)
    {
        area = floor = default;
        var cellSize = Vector2.Zero;
        var candidates = new List<(Rect2 Area, Rect2 Floor)>();
        foreach (var scene in grid.RoomTemplates.Distinct())
        {
            if (scene == null || !scene.CanInstantiate()) continue;
            var instance = scene.Instantiate();
            try
            {
                if (instance is not GridRoomTemplate template || !template.HasPositiveWallDepths ||
                    !template.TryGetAreaSize(out var center, out var size)) continue;
                if (template.IsBaseTemplate)
                {
                    if (cellSize != Vector2.Zero) return false;
                    cellSize = size;
                }
                var bounds = new Rect2(center - size * 0.5f, size);
                candidates.Add((bounds, template.GetWalkableBounds(bounds)));
            }
            finally { instance.Free(); }
        }
        if (cellSize == Vector2.Zero) return false;
        foreach (var candidate in candidates)
        {
            if (!GridRoomTemplate.TryGetFootprint(candidate.Area.Size, cellSize, out var cells) || cells != footprint) continue;
            if (area.HasArea()) return false;
            (area, floor) = candidate;
        }
        return floor.HasArea();
    }
}
