using Godot;
using Kuros.Companions;
using Kuros.Systems.Stage;
using Kuros.UI;

namespace Kuros.Scenes;

public partial class GridRoomContent : Node2D
{
    /// <summary>与房间样板匹配的占格尺寸，X 为横向，Y 为纵向。</summary>
    [Export] public Vector2I Footprint { get; set; } = Vector2I.One;

    // 移除由楼层生成器提供、仅用于房间独立运行的骨架节点。
    [Export] public NodePath[] StandaloneNodes { get; set; } = System.Array.Empty<NodePath>();
    [Export] public Godot.Collections.Array<GridWallVisual> WallVisuals { get; set; } = new();
    /// <summary>只有显式登记的插槽才允许生成传送入口，不扫描或改动家具。</summary>
    [Export] public NodePath[] HiddenPortalAnchors { get; set; } = System.Array.Empty<NodePath>();
    [Export] public FloorMapConsole? MapConsole { get; set; }

#if TOOLS
    // 仅 F6 直接运行内容场景。派生挑战房有自己的 _Ready，试玩壳和楼层也有各自的墙体。
    public override void _Notification(int what)
    {
        if (what == NotificationReady && !Engine.IsEditorHint() && GetTree().CurrentScene == this)
            GridRoomWallPreview.Attach(this);
    }
#endif

    internal void BindFloorMap(RoomType? type, GridRoomTemplate room, CharacterBody2D player, StageTestMinimap map)
    {
        if (type == RoomType.Healing && IsInstanceValid(MapConsole) && IsAncestorOf(MapConsole)
            && RoomScope2D.TryResolve(MapConsole, out var scope) && scope != null && room.IsAncestorOf(scope))
            MapConsole.Bind(scope, player, map);
    }

    internal System.Collections.Generic.IEnumerable<HiddenPortalAnchor> GetHiddenPortalAnchors()
    {
        foreach (var path in HiddenPortalAnchors)
            if (GetNodeOrNull<HiddenPortalAnchor>(path) is { } anchor)
                yield return anchor;
    }

    internal void PrepareForGrid()
    {
        foreach (NodePath path in StandaloneNodes)
            GetNodeOrNull(path)?.Free();
    }
}
