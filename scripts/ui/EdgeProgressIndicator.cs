using Godot;
using Kuros.Fx;

namespace Kuros.UI;

/// <summary>在独立 CanvasLayer 上绘制进度和指向。目标、时间和结束条件由调用方维护。</summary>
[Tool]
public abstract partial class EdgeProgressIndicator : Node2D
{
    [Export] public Vector2 EdgeInset { get; set; } = new(64, 64);
    [Export(PropertyHint.Range, "0.5,2,0.05")] public float GaugeScale { get; set; } = 1;
    [Export] public Color Background { get; set; } = new("302432");
    [Export] public Color Track { get; set; } = new("665969");
    [ExportGroup("Ink")]
    [Export(PropertyHint.Range, "0,0.08,0.001")]
    public float FrameIrregularity
    {
        get => _ink;
        set { _ink = Mathf.Clamp(value, 0, .08f); _outlineReady = false; QueueRedraw(); }
    }
    private float _ink = .055f;
    private Vector2 _arrow;
    internal float Progress { get; private set; }
    internal bool Offscreen => !_arrow.IsZeroApprox();
    protected internal Color Accent { get; private set; }

    protected void Present(Node2D target, float fraction, Color accent, Vector2? onscreenOffset = null)
    {
        if (!IsInstanceValid(target) || !target.IsInsideTree() || target.IsQueuedForDeletion()
            || target.GetViewport() != GetViewport())
        {
            Hide();
            return;
        }
        var screen = GetViewportRect();
        if (!screen.HasArea()) { Hide(); return; }
        var point = target.GetGlobalTransformWithCanvas().Origin;
        var center = screen.GetCenter();
        var half = screen.Size * .5f;
        float size = Mathf.Min(GaugeScale, Mathf.Min(half.X, half.Y) / 100f);
        var safe = half - EdgeInset.Clamp(Vector2.One * (50 * size), half * .65f);
        _arrow = Vector2.Zero;
        if (!screen.HasPoint(point))
        {
            // 从屏幕中心向目标作射线，与安全边界相交。
            var ray = point - center;
            Position = center + ray / Mathf.Max(Mathf.Abs(ray.X) / safe.X, Mathf.Abs(ray.Y) / safe.Y);
            _arrow = ray.Normalized();
        }
        else
        {
            if (onscreenOffset is not { } offset) { Hide(); return; }
            Position = (point + offset * size).Clamp(center - safe, center + safe);
        }
        Scale = Vector2.One * size;
        Progress = Mathf.Clamp(fraction, 0, 1);
        Accent = accent;
        Show();
        QueueRedraw();
    }

    protected abstract (float Fraction, Color Color) PreviewStyle();
    protected abstract void DrawSymbol();

    public override void _Draw()
    {
        if (Engine.IsEditorHint())
        {
            (Progress, Accent) = PreviewStyle();
            _arrow = Vector2.Down;
        }
        DrawFrame(Background);
        if (Offscreen) DrawPointer();
        DrawSymbol();
    }

    private const int Steps = 128;
    private readonly Vector2[] _rim = new Vector2[Steps];
    private readonly Vector2[] _ring = new Vector2[Steps + 1];
    private bool _outlineReady;

    private void DrawFrame(Color ink)
    {
        if (_ink == 0)
        {
            DrawCircle(Vector2.Zero, 33, ink, true, -1, true);
            DrawArc(Vector2.Zero, 27, 0, Mathf.Tau, 64, Track, 5, true);
            if (Progress > 0)
                DrawArc(Vector2.Zero, 27, -Mathf.Pi / 2, Mathf.Tau * Progress - Mathf.Pi / 2, 64, Accent, 5, true);
            return;
        }
        if (!_outlineReady)
        {
            for (int i = 0; i < Steps; i++)
            {
                float angle = Mathf.Tau * i / Steps - Mathf.Pi / 2;
                var dir = Vector2.FromAngle(angle);
                float drift = 42 * _ink * InkProjection.Drift(angle, 1);
                _rim[i] = dir * (33 + drift + 24 * _ink * InkProjection.Pressure(angle, 1));
                _ring[i] = dir * (27 + drift);
            }
            _ring[Steps] = _ring[0];
            _outlineReady = true;
        }
        DrawColoredPolygon(_rim, ink);
        DrawPolyline(_ring, Track, 5, true);
        if (Progress > 0)
        {
            int count = Mathf.CeilToInt(Progress * Steps);
            var arc = _ring[..(count + 1)];
            arc[count] = arc[count - 1].Lerp(arc[count], Progress * Steps - count + 1);
            DrawPolyline(arc, Accent, 5, true);
        }
    }

    // 小图案使用固定的局部笔迹，镜头移动和计时刷新不会重抽线条。
    protected float Stroke => Mathf.Sqrt(_ink / .08f);

    private void DrawPointer()
    {
        float k = Stroke;
        var side = _arrow.Orthogonal();
        Vector2 P(float x, float y) => side * x + _arrow * y;
        if (_ink == 0)
        {
            DrawColoredPolygon([P(-8, 35), P(8, 35), P(0, 48)], Accent);
            return;
        }
        DrawColoredPolygon([
            P(-8 - k, 35 + k), P(-3, 35 - k), P(3, 35 + .6f * k), P(8 + 2*k, 35 - k),
            P(5 - k, 40), P(3 + k, 44), P(-2*k, 48), P(-4 - k, 42), P(-6 + k, 38)
        ], Accent);
    }

}
