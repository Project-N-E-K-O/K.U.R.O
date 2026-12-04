using Godot;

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
