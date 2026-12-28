using Godot;

namespace Kuros.Scenes;

[Tool]
public partial class GridRoomTemplate : Node2D
{
    private float _northWallDepth = 650f;
    private float _southWallDepth = 125f;
    private float _westWallDepth = 125f;
    private float _eastWallDepth = 125f;

    /// <summary>以此模板的 AreaSize 作为楼层单格尺寸。</summary>
    [Export] public bool IsBaseTemplate { get; set; }

    [ExportGroup("Wall Depths")]
    [Export(PropertyHint.Range, "1,3250,1,or_greater,suffix:px")]
    public float NorthWallDepth
    {
        get => _northWallDepth;
        set { _northWallDepth = value; QueueRedraw(); }
    }

    [Export(PropertyHint.Range, "1,3250,1,or_greater,suffix:px")]
    public float SouthWallDepth
    {
        get => _southWallDepth;
        set { _southWallDepth = value; QueueRedraw(); }
    }

    [Export(PropertyHint.Range, "1,5750,1,or_greater,suffix:px")]
    public float WestWallDepth
    {
        get => _westWallDepth;
        set { _westWallDepth = value; QueueRedraw(); }
    }

    [Export(PropertyHint.Range, "1,5750,1,or_greater,suffix:px")]
    public float EastWallDepth
    {
        get => _eastWallDepth;
        set { _eastWallDepth = value; QueueRedraw(); }
    }

    [ExportGroup("Endpoint Doors")]
    /// <summary>Begin 东门的起止 Y，以房间北边界为原点，单位为像素。零向量开放两房共同可通行的整段。</summary>
    [Export] public Vector2 BeginEastDoorSpan { get; set; }
    /// <summary>End 西门的起止 Y，以房间北边界为原点，单位为像素。零向量开放两房共同可通行的整段。</summary>
    [Export] public Vector2 EndWestDoorSpan { get; set; }

    internal bool HasPositiveWallDepths =>
        NorthWallDepth > 0f && SouthWallDepth > 0f && WestWallDepth > 0f && EastWallDepth > 0f;

    internal bool TryGetAreaSize(out Vector2 center, out Vector2 size)
    {
        center = size = Vector2.Zero;
        var area = GetNodeOrNull<Area2D>("AreaSize");
        var shape = area?.GetNodeOrNull<CollisionShape2D>("CollisionShape2D");
        if (area == null || shape?.Shape is not RectangleShape2D rect) return false;
        center = area.Position + shape.Position;
        size = rect.Size;
        return size.X > 0f && size.Y > 0f;
    }

    internal static bool TryGetFootprint(Vector2 size, Vector2 cellSize, out Vector2I footprint)
    {
        var ratio = size / cellSize;
        footprint = (Vector2I)ratio.Round();
        return footprint.X > 0 && footprint.Y > 0 && ratio.IsEqualApprox((Vector2)footprint);
    }

    internal Rect2 GetWalkableBounds(Rect2 roomBounds)
    {
        var topLeft = new Vector2(WestWallDepth, NorthWallDepth);
        var bottomRight = new Vector2(EastWallDepth, SouthWallDepth);
        return new Rect2(roomBounds.Position + topLeft, roomBounds.Size - topLeft - bottomRight);
    }

    public override void _Draw()
    {
        if (!Engine.IsEditorHint()) return;

        if (!TryGetAreaSize(out var center, out var size)) return;
        var roomBounds = new Rect2(center - size * 0.5f, size);
        DrawRect(roomBounds, new Color("#69a9d9"), filled: false, width: -1f);
        Rect2 walkable = GetWalkableBounds(roomBounds);
        if (walkable.HasArea())
            DrawRect(walkable, new Color("#edb26b"), filled: false, width: -1f);
    }
}
