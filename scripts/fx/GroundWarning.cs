using Godot;

namespace Kuros.Fx;

/// <summary>地面预警，局部正 X 为前方。只显示调用方传入的范围和进度，不计时、不判伤。</summary>
[Tool, GlobalClass]
public partial class GroundWarning : Node2D
{
    public enum ShapeKind { Sector, Rectangle, Circle, Path }

    private ShapeKind _kind;
    private float _radius = 600, _angle = 70, _progress, _width = 10, _opacity = .22f, _ink = .65f;
    private Vector2 _size = new(1100, 600), _bend = new(480, -180), _end = new(1000, -250);
    private Color _tint = new("ff1224");
    private float _depth = .7f, _frontIrregularity;
    private bool _projectOutline = true;
    private static readonly StringName Charge = "charge";

    [Export] public ShapeKind Kind
    {
        get => _kind;
        set
        {
            if (_kind == value) return;
            _kind = value;
            if (Engine.IsEditorHint()) NotifyPropertyListChanged();
            QueueRedraw();
        }
    }

    [Export(PropertyHint.Range, "1,4000,1,or_greater,suffix:px")]
    public float Radius { get => _radius; set { _radius = Mathf.Max(1, value); QueueRedraw(); } }
    /// <summary>完整开角。以局部正 X 为角平分线。</summary>
    [Export(PropertyHint.Range, "1,180,1,degrees")]
    public float AngleDegrees { get => _angle; set { _angle = Mathf.Clamp(value, 1, 180); QueueRedraw(); } }
    /// <summary>矩形从左边中点起算，X 为长度，Y 为全宽。</summary>
    [Export] public Vector2 Size { get => _size; set { _size = value.Max(Vector2.One); QueueRedraw(); } }
    [Export] public Vector2 Bend { get => _bend; set { _bend = value; QueueRedraw(); } }
    [Export] public Vector2 EndPoint { get => _end; set { _end = value; QueueRedraw(); } }

    /// <summary>地面纵向半径与横向半径的比例。矩形与路径按真实锚点裁剪内层扩散。</summary>
    [Export(PropertyHint.Range, "0.1,1,0.01")]
    public float DepthRatio { get => _depth; set { _depth = Mathf.Clamp(value, .1f, 1); QueueRedraw(); } }

    /// <summary>已有地面命中轮廓时关闭，避免二次压缩，内部扩散仍使用纵深比。</summary>
    [Export] public bool ProjectOutline { get => _projectOutline; set { _projectOutline = value; QueueRedraw(); } }

    /// <summary>内部扩散前沿的起伏和底纹强度。0 保留平滑扩散，始终不改变固定外框。</summary>
    [Export(PropertyHint.Range, "0,1,0.01")]
    public float FrontIrregularity
    {
        get => _frontIrregularity;
        set { _frontIrregularity = Mathf.Clamp(value, 0, 1); QueueRedraw(); }
    }

    /// <summary>从 0 到 1 向外扩散一次并淡出，外框不随进度收缩。保持进度时画面静止。</summary>
    [Export(PropertyHint.Range, "0,1,0.001")]
    public float Progress
    {
        get => _progress;
        set
        {
            _progress = Mathf.Clamp(value, 0, 1);
            if (IsInsideTree()) SetInstanceShaderParameter(Charge, _progress);
        }
    }

    [ExportGroup("Ink")]
    [Export] public Color Tint { get => _tint; set { _tint = value; QueueRedraw(); } }
    [Export(PropertyHint.Range, "0,1,0.01")]
    public float FillOpacity { get => _opacity; set { _opacity = value; QueueRedraw(); } }
    [Export(PropertyHint.Range, "1,40,0.5,suffix:px")]
    public float StrokeWidth { get => _width; set { _width = Mathf.Max(1, value); QueueRedraw(); } }
    [Export(PropertyHint.Range, "0,1,0.01")]
    public float Irregularity { get => _ink; set { _ink = value; QueueRedraw(); } }

    public override void _ValidateProperty(Godot.Collections.Dictionary property)
    {
        bool show = property["name"].AsString() switch
        {
            nameof(Radius) or nameof(ProjectOutline) => Kind is ShapeKind.Sector or ShapeKind.Circle,
            nameof(AngleDegrees) => Kind == ShapeKind.Sector,
            nameof(Size) => Kind == ShapeKind.Rectangle,
            nameof(Bend) or nameof(EndPoint) => Kind == ShapeKind.Path,
            _ => true
        };
        if (!show) property["usage"] = (int)PropertyUsageFlags.Storage;
    }

    public override void _Draw()
    {
        float half = Mathf.DegToRad(AngleDegrees * .5f);
        float outlineDepth = ProjectOutline ? DepthRatio : 1;
        float y = Radius * Mathf.Sin(half) * outlineDepth;
        Rect2 rect = Kind switch
        {
            ShapeKind.Rectangle => new Rect2(0, -Size.Y / 2, Size.X, Size.Y),
            ShapeKind.Circle => new Rect2(-Radius, -Radius * outlineDepth, 2 * Radius, 2 * Radius * outlineDepth),
            ShapeKind.Path => new Rect2(Vector2.Zero, Vector2.Zero).Expand(Bend).Expand(EndPoint).Grow(StrokeWidth * 3),
            _ => new Rect2(0, -y, Radius, 2 * y)
        };
        // 几何和笔触只在参数改变时提交。各实例共用材质，动画帧只更新 charge。
        SetInstanceShaderParameter("area", new Vector4((int)Kind, Radius, Mathf.Sin(half), Mathf.Cos(half)));
        SetInstanceShaderParameter("frame", new Vector4(rect.Position.X, rect.Position.Y, rect.Size.X, rect.Size.Y));
        SetInstanceShaderParameter("path_points", new Vector4(Bend.X, Bend.Y, EndPoint.X, EndPoint.Y));
        SetInstanceShaderParameter("brush", new Vector3(StrokeWidth, Irregularity, FillOpacity));
        SetInstanceShaderParameter("depth_ratio", new Vector2(DepthRatio, outlineDepth));
        SetInstanceShaderParameter("front_irregularity", FrontIrregularity);
        SetInstanceShaderParameter(Charge, Progress);
        DrawPolygon([rect.Position, new(rect.End.X, rect.Position.Y), rect.End, new(rect.Position.X, rect.End.Y)],
            [Tint], [Vector2.Zero, Vector2.Right, Vector2.One, Vector2.Down]);
    }
}
