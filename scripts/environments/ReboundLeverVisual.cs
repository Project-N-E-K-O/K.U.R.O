using Godot;
using Kuros.Core.Interactions;

namespace Kuros.Environments;

/// <summary>预览与运行时使用同一套图形，拉杆的实际角度直接取自剩余时间。</summary>
[Tool]
public partial class ReboundLeverVisual : Node2D, ICommandHighlight
{
    [Export] public Color HighlightColor { get; set; } = Colors.White;
    [Export(PropertyHint.Range, "0,64,1,or_greater")] public float HighlightWidth { get; set; } = 12;
    private bool _highlighted;

    public void SetCommandHighlighted(bool highlighted)
    {
        _highlighted = highlighted;
        QueueRedraw();
    }

    private static readonly Color Ink = new("211a23"), Gold = new("d79745"), Light = new("ffdf87");
    private float _fraction;
    private bool _done;
    public override void _Ready() => SetProcess(!Engine.IsEditorHint());

    public override void _Process(double delta)
    {
        if (GetParent() is not ReboundLever lever || (_fraction == lever.Fraction && _done == !lever.IsEnabled)) return;
        _fraction = lever.Fraction;
        _done = !lever.IsEnabled;
        QueueRedraw();
    }

    private void Disc(Vector2 center, float radius, Color color)
    {
        DrawCircle(center, radius, color, true, -1, true);
    }

    public override void _Draw()
    {
        var accent = _done ? new Color("a9aeae") : _fraction > 0 ? new Color("61ffdf") : new Color("ffbe54");
        DrawSetTransform(new Vector2(0, -5), 0, new Vector2(1, 0.32f));
        Disc(Vector2.Zero, 163, new Color(0.13f, 0.08f, 0.15f, 0.22f));
        DrawSetTransform(Vector2.Zero);
        Vector2 pivot = new(0,-128);
        Vector2 knob = pivot + Vector2.Right.Rotated(Mathf.Lerp(-2.19f, -0.3f, _fraction)) * 152;
        if (_highlighted && !_done && HighlightWidth > 0)
        {
            DrawBase(HighlightColor, HighlightWidth);
            DrawArc(pivot, 83, -2.19f, -0.3f, 26, HighlightColor, 21 + 2 * HighlightWidth, true);
            DrawLine(pivot, knob, HighlightColor, 38 + 2 * HighlightWidth, true);
            Disc(knob, 51 + HighlightWidth, HighlightColor);
        }
        DrawBase(Ink, 0);
        DrawLine(new(-51,-52), new(51,-52), Ink, 16, true);
        DrawLine(new(-45,-52), new(45,-52), accent, 8, true);
        Disc(pivot, 56, Ink);
        Disc(pivot, 48, Gold);
        Disc(pivot, 38, new Color("554959"));
        DrawArc(pivot, 83, -2.19f, -0.3f, 26, Ink, 21, true);
        DrawArc(pivot, 83, -2.19f, -0.3f, 26, accent, 10, true);
        DrawLine(pivot, knob, Ink, 38, true);
        DrawLine(pivot, knob, new Color("bdbccc"), 23, true);
        DrawLine(pivot + new Vector2(-5,-4), knob + new Vector2(-5,-4), Colors.White, 6, true);
        Disc(pivot, 22, Ink);
        Disc(pivot, 14, Light);
        Disc(knob, 51, Ink);
        Disc(knob, 42, _done ? new Color("8f9195") : new Color("b53242"));
        Disc(knob + new Vector2(-4,-7), 34, _done ? new Color("b9bbc0") : new Color("f35e56"));
        Disc(knob + new Vector2(-15,-20), 10, new Color("fff1d5"));
    }

    private void DrawBase(Color edge, float margin)
    {
        void Panel(Vector2[] points, Color fill)
        {
            float stroke = 8 + 2 * margin;
            DrawColoredPolygon(points, margin > 0 ? edge : fill);
            DrawPolyline(points, edge, stroke, true);
            DrawLine(points[^1], points[0], edge, stroke, true);
        }
        Panel([new(-125,-82), new(121,-82), new(138,-32), new(133,0), new(110,15), new(-112,15), new(-137,0), new(-140,-29)], Gold);
        Panel([new(-121,-99), new(120,-98), new(136,-35), new(117,-19), new(-118,-18), new(-138,-32)], Light);
        Panel([new(-75,-185), new(73,-184), new(91,-50), new(71,-37), new(-76,-36), new(-91,-48)], new Color("aaa09b"));
        Panel([new(-75,-185), new(73,-184), new(82,-78), new(64,-64), new(-64,-63), new(-80,-77)], new Color("fff1d5"));
    }
}
