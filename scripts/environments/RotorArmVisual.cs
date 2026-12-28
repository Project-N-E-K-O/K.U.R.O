using Godot;
using Kuros.Fx;

namespace Kuros.Environments;

[Tool, GlobalClass]
public partial class RotorArmVisual : Node2D
{
    private float Radius = 700;

    [ExportGroup("Finish")]
    private Color _trim = new("d8a763"), _housing = new("435167"), _cap = new("ffe3a0");
    private Color _outlineColor = new("312838"), _inset = new("374051"), _capShadow = new("754f49");
    [Export] public Color Trim { get => _trim; set { _trim = value; QueueRedraw(); } }
    [Export] public Color Housing { get => _housing; set { _housing = value; QueueRedraw(); } }
    [Export] public Color Cap { get => _cap; set { _cap = value; QueueRedraw(); } }
    [Export] public Color OutlineColor { get => _outlineColor; set { _outlineColor = value; QueueRedraw(); } }
    [Export] public Color Inset { get => _inset; set { _inset = value; QueueRedraw(); } }
    [Export] public Color CapShadow { get => _capShadow; set { _capShadow = value; QueueRedraw(); } }

    private float _ink = .04f;
    private (Vector2[] Outer, Vector2[] Inner)? _outline;

    [ExportGroup("Ink")]
    [Export(PropertyHint.Range, "0,0.08,0.001")]
    public float FrameIrregularity
    {
        get => _ink;
        set { _ink = Mathf.Clamp(value, 0, .08f); _outline = null; QueueRedraw(); }
    }

    private void Disc(Vector2 p, float radius, Color color, bool inner = false)
    {
        if (_ink == 0 || radius < 40)
        {
            DrawCircle(p, radius, color, true, -1, true);
            return;
        }
        var outline = _outline ??= InkProjection.BuildDiscOutline(_ink);
        DrawSetTransform(p, 0, Vector2.One * radius);
        DrawColoredPolygon(inner ? outline.Inner : outline.Outer, color);
        DrawSetTransform(Vector2.Zero, 0);
    }

    private void Ring(Vector2 p, float radius, Color color, float width)
    {
        if (_ink == 0)
        {
            DrawArc(p, radius, 0, Mathf.Tau, 96, color, width, true);
            return;
        }
        var edge = (_outline ??= InkProjection.BuildDiscOutline(_ink)).Inner;
        var points = new Vector2[edge.Length + 1];
        for (int i = 0; i < edge.Length; i++) points[i] = p + edge[i] * radius;
        points[^1] = points[0];
        DrawPolyline(points, color, width, true);
    }

    // 在杆身局部坐标采样，导光条和底色共用笔迹，转动时不重新取样。
    private void Band(float from, float to, float y, Color color, float width)
    {
        if (_ink == 0)
        {
            DrawLine(new(from, y), new(to, y), color, width, y != 0);
            return;
        }
        int steps = Mathf.CeilToInt(Mathf.Abs(to - from) / 10);
        var points = new Vector2[2 * (steps + 1)];
        for (int i = 0; i <= steps; i++)
        {
            float x = Mathf.Lerp(from, to, (float)i / steps);
            float phase = x / 240;
            float drift = _ink * 180 * InkProjection.Drift(phase, 2);
            float half = width * (.5f + _ink * .32f * InkProjection.Pressure(phase, 2));
            points[i] = new(x, y + drift - half);
            points[points.Length - i - 1] = new(x, y + drift + half);
        }
        DrawColoredPolygon(points, color);
    }

    internal void SetRadius(float radius)
    {
        Radius = radius;
        QueueRedraw();
    }

    private bool _tracking, _ready;

    internal void SetIndicators(bool tracking, bool ready)
    {
        if (_tracking == tracking && _ready == ready) return;
        _tracking = tracking;
        _ready = ready;
        QueueRedraw();
    }

    public override void _Draw()
    {
        var ink = OutlineColor;
        bool active = _tracking || Engine.IsEditorHint();
        var red = active ? new Color("ff4b49") : new Color("94535a");
        var blue = _ready ? new Color("7dffba") : new Color("52deff");
        var center = Vector2.Zero;
        var dock = Vector2.Right * Radius;
        var lens = -dock;

        // 台面与两侧导光条。
        Band(-Radius, Radius, 0, ink, 398);
        Band(-Radius, Radius, 0, Trim, 374);
        Band(-Radius, Radius, 0, Housing, 352);
        Band(-Radius, Radius, 0, ink, 248);
        Band(-Radius, Radius, 0, Inset, 226);
        // 两侧灯带连成同一条红色警示线，蓝色只留给宝箱圆环。
        for (int side = -1; side <= 1; side += 2)
        {
            Band(-Radius, Radius, 148 * side, ink, 26);
            Band(-Radius, Radius, 148 * side, red, 11);
        }

        Disc(dock, 241, ink);
        Disc(dock, 230, Trim, inner: true);
        Disc(dock, 216, Housing);
        Ring(dock, 190, ink, 36);
        Ring(dock, 190, blue, _ready ? 27 : 13);
        if (_ready) Ring(dock, 263, new Color(blue, 0.65f), 15);

        Disc(lens, 200, ink);
        Disc(lens, 189, Trim, inner: true);
        Disc(lens, 174, Housing);
        Ring(lens, 141, ink, 16);
        Disc(lens, 115, new Color("742638"));
        Disc(lens, 91, red, inner: true);
        Disc(lens + new Vector2(-36, -22), 33, active ? new Color("fff7d5") : Trim);

        Disc(center, 222, ink);
        Disc(center, 211, Trim, inner: true);
        Disc(center, 199, Housing);
        Disc(center, 137, ink);
        Disc(center, 124, Trim, inner: true);
        Disc(center, 112, CapShadow);
        Disc(center, 102, Cap, inner: true);
    }
}
