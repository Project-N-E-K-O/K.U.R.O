using Godot;
using Kuros.Core.Interactions;
using Kuros.Fx;

namespace Kuros.Environments;

/// <summary>矩形翻板坑。开合只改变黑色笔迹与危险层，脚底判定和回岸沿用 FallRegion。</summary>
[Tool, GlobalClass]
public partial class InkTrapdoor : FallRegion
{
    [ExportGroup("Trapdoor")]
    private Vector2 _size = new(1200, 540);
    /// <summary>坑口的局部宽、高。原点在中心，绘制和物理范围共用此尺寸。</summary>
    [Export] public Vector2 PitSize
    {
        get => _size;
        set { _size = value.Max(Vector2.One); UpdateBounds(); }
    }

    private Vector4 _padding = new(600, 500, 600, 500);
    /// <summary>黄色检测区从坑边向左、上、右、下延伸的距离。复位点应留在黄区内。</summary>
    [Export] public Vector4 ActivationPadding
    {
        get => _padding;
        set { _padding = value.Max(Vector4.Zero); UpdateBounds(); }
    }

    private Vector2 _returnOffset = new(-300, 0);
    /// <summary>自带回岸点相对左边中点的偏移。负 X 在坑外。</summary>
    [Export] public Vector2 ReturnOffset
    {
        get => _returnOffset;
        set { _returnOffset = value; UpdateBounds(); }
    }

    [Export(PropertyHint.Range, "0.05,3,0.01,or_greater,suffix:s")]
    public float OpenSeconds { get; set; } = .36f;
    [Export(PropertyHint.Range, "0.05,3,0.01,or_greater,suffix:s")]
    public float CloseSeconds { get; set; } = .24f;
    [Export] public bool OpenOnReady { get; set; }

    [ExportGroup("Ink")]
    private float _width = 18, _ink = .025f;
    [Export(PropertyHint.Range, "1,64,1,or_greater,suffix:px")]
    public float StrokeWidth
    {
        get => _width;
        set { _width = Mathf.Max(1, value); QueueRedraw(); }
    }

    [Export(PropertyHint.Range, "0,0.08,0.001")]
    public float FrameIrregularity
    {
        get => _ink;
        set { _ink = Mathf.Clamp(value, 0, .08f); QueueRedraw(); }
    }

    /// <summary>四角延伸到边框闭合占开合动画的比例。</summary>
    [Export(PropertyHint.Range, "0.1,0.5,0.01")]
    public float FrameFraction { get; set; } = .32f;

    private float _preview = .35f;
    /// <summary>仅在编辑器中预览。0 收起，默认 0.35 显示完整边框，1 完全打开。</summary>
    [Export(PropertyHint.Range, "0,1,0.005")]
    public float PreviewProgress
    {
        get => _preview;
        set { _preview = Mathf.Clamp(value, 0, 1); QueueRedraw(); }
    }

    [ExportGroup("Bindings")]
    [Export] private CollisionShape2D ActivationShape { get; set; } = null!;
    [Export] private CollisionShape2D HazardShape { get; set; } = null!;
    [Export] private Marker2D ReturnMarker { get; set; } = null!;

    public float Progress { get; private set; }
    public bool IsOpen => _opening && Progress >= 1;
    public bool IsClosed => !_opening && Progress <= 0;
    public bool IsOpening => _opening && Progress < 1;
    private bool _opening;
    private FallHazardArea? _hazard;

    public override void _Ready()
    {
        SetPhysicsProcess(false);
        UpdateBounds();
        if (Engine.IsEditorHint()) return;
        // 子区的 Ready 会恢复默认红层。即使丢失绑定，也不能留下看不见的危险区。
        foreach (var node in FindChildren("*", nameof(Area2D), true, false))
            if (node is FallHazardArea area && area.Region == this) area.CollisionLayer = 0;
        if (!IsInstanceValid(HazardShape) || HazardShape.Shape is not RectangleShape2D
            || HazardShape.GetParent() is not FallHazardArea hazard || hazard.Region != this
            || !IsInstanceValid(ActivationShape) || ActivationShape.Shape is not RectangleShape2D
            || ActivationShape.GetParent() is not FallActivationArea wake || wake.Region != this)
        {
            GD.PushError($"{GetPath()} 需要绑定本场景的矩形检测区和坑面。");
            return;
        }
        _hazard = hazard;
        ProcessPhysicsPriority = 90;
        if (OpenOnReady) Open();
    }

    private void UpdateBounds()
    {
        if (!IsInsideTree()) return;
        if (IsInstanceValid(HazardShape) && HazardShape.Shape is RectangleShape2D red
            && FindRegion(HazardShape) == this)
            red.Size = PitSize;
        if (IsInstanceValid(ActivationShape) && ActivationShape.Shape is RectangleShape2D yellow
            && FindRegion(ActivationShape) == this)
        {
            var start = new Vector2(_padding.X, _padding.Y);
            var end = new Vector2(_padding.Z, _padding.W);
            yellow.Size = PitSize + start + end;
            ActivationShape.Position = (end - start) * .5f;
        }
        if (IsInstanceValid(ReturnMarker) && IsAncestorOf(ReturnMarker))
            ReturnMarker.Position = Vector2.Left * (PitSize.X / 2) + ReturnOffset;
        QueueRedraw();
    }

    /// <summary>完整门板的占地。未展开时也可以用作触发范围。</summary>
    public bool ContainsPoint(Vector2 worldPoint) =>
        new Rect2(-PitSize / 2, PitSize).HasPoint(ToLocal(worldPoint));

    public void Open() => SetTarget(true);
    public void Close() => SetTarget(false);

    private void SetTarget(bool open)
    {
        if (_opening == open || !IsInstanceValid(_hazard) || !IsInsideTree()) return;
        _opening = open;
        if (!open) _hazard!.CollisionLayer = 0;
        SetPhysicsProcess(true);
    }

    public override void _PhysicsProcess(double delta)
    {
        if (WorldInteractionFocus.Suspended(this)) return;
        float seconds = _opening ? OpenSeconds : CloseSeconds;
        Progress = Mathf.MoveToward(Progress, _opening ? 1 : 0, (float)delta / Mathf.Max(.05f, seconds));
        if (IsOpen || IsClosed)
        {
            if (IsInstanceValid(_hazard)) _hazard!.CollisionLayer = IsOpen ? FallHazardArea.Layer : 0;
            SetPhysicsProcess(false);
        }
        QueueRedraw();
    }

    public override void _Draw()
    {
        float t = Engine.IsEditorHint() ? PreviewProgress : Progress;
        if (t <= 0) return;
        var half = PitSize / 2;
        if (t >= 1)
        {
            DrawRect(new Rect2(-half, PitSize), Colors.Black);
            return;
        }
        float pen = Mathf.Min(StrokeWidth, Mathf.Min(half.X, half.Y) * .25f);
        float frameEnd = Mathf.Clamp(FrameFraction, .1f, .5f);
        float frame = Mathf.Min(t / frameEnd, 1);
        for (int side = -1; side <= 1; side += 2)
        {
            DrawEdge(half.X, half.Y, side, pen, false, frame);
            DrawEdge(half.Y, half.X, side, pen, true, frame);
        }
        if (frame < 1) return;
        t = (t - frameEnd) / (1 - frameEnd);
        float join = Mathf.SmoothStep(.06f, .42f, t);
        if (join <= 0) return;
        if (join < 1)
        {
            float gap = half.X * (1 - join);
            DrawBand(-half.X, -gap, pen, 0, -1);
            DrawBand(gap, half.X, pen, 0, 1);
        }
        else DrawBand(-half.X, half.X, pen, Mathf.SmoothStep(.52f, 1, t), 0);
    }

    private void DrawEdge(float radius, float distance, int side, float pen, bool vertical, float frame)
    {
        // 顺时针的笔先行，逆时针的笔追上。两端总长度只随进度变化。
        if (frame >= 1)
        {
            DrawEdgeStroke(-radius, radius, distance, side, pen, vertical);
            return;
        }
        float lead = (vertical ? side : -side) * .72f * frame * (1 - frame);
        DrawEdgeStroke(-radius, -radius + radius * (frame + lead), distance, side, pen, vertical);
        DrawEdgeStroke(radius - radius * (frame - lead), radius, distance, side, pen, vertical);
    }

    private void DrawEdgeStroke(float from, float to, float distance, int side, float pen, bool vertical)
    {
        if (to - from < .01f) return;
        int n = Segments(to - from);
        var points = new Vector2[n + 3];
        Vector2 Point(float x, float y) => vertical ? new(y * side, x) : new(x, y * side);
        points[0] = Point(from, distance);
        points[1] = Point(to, distance);
        for (int i = 0; i <= n; i++)
        {
            float x = Mathf.Lerp(to, from, (float)i / n);
            float seed = side + (vertical ? 4 : 0);
            float pressure = InkProjection.Pressure(x / 250, seed);
            points[i + 2] = Point(x, distance - pen * (1 + _ink * 9 * pressure));
        }
        DrawColoredPolygon(points, Colors.Black);
    }

    // 笔迹按坑口局部坐标固定。两笔接合后共享同一条曲线，展开时仅上下沿移动。
    private void DrawBand(float from, float to, float pen, float spread, int tip)
    {
        if (to - from < .01f) return;
        int n = Segments(to - from);
        var points = new Vector2[(n + 1) * 2];
        for (int i = 0; i <= n; i++)
        {
            float x = Mathf.Lerp(from, to, (float)i / n);
            float a = x / 290;
            float drift = _ink * Mathf.Min(210, pen * 10) * InkProjection.Drift(a, 2);
            float width = pen * (.56f + _ink * 4.5f * InkProjection.Pressure(a, 2));
            float y = drift * (1 - spread);
            float r = Mathf.Lerp(width, PitSize.Y / 2, spread);
            points[i] = new(x, y - r);
            points[^(i + 1)] = new(x, y + r);
            if ((tip < 0 && i == n) || (tip > 0 && i == 0))
                DrawCircle(new Vector2(x, y), Mathf.Min(r, to - from), Colors.Black, true, -1, true);
        }
        DrawColoredPolygon(points, Colors.Black);
    }

    private static int Segments(float length) => Mathf.Clamp(Mathf.CeilToInt(length / 12), 1, 384);
}
