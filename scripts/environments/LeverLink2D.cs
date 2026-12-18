using Godot;

namespace Kuros.Environments;

/// <summary>在地面提示通路，按两个实际锚点绘制。倒计时与拉杆共用同一份游戏时间。</summary>
[Tool]
public partial class LeverLink2D : Node2D
{
    [Export] public Node2D? Lever { get; set; }
    [Export] public Node2D? Chest { get; set; }
    [Export] public Vector2 GaugeOffset { get; set; } = new(205, -260);
    [Export(PropertyHint.Range,"40,400,1")] public float ArrowSpacing { get; set; } = 155;
    private Vector2 _start, _end;
    private float _remaining = -1;
    private bool _held;
    private bool _finished;

    public override void _Process(double delta)
    {
        if (!IsInstanceValid(Lever) || !IsInstanceValid(Chest)) return;
        var lever = Lever as ReboundLever;
        var a = ToLocal(Lever!.GlobalPosition);
        var b = ToLocal(Chest!.GlobalPosition);
        float remaining = lever?.Remaining ?? 0;
        bool held = lever?.Held == true;
        bool finished = lever?.IsEnabled == false;
        if (!Engine.IsEditorHint() && _start == a && _end == b && _remaining == remaining && _held == held && _finished == finished) return;
        _start = a;
        _end = b;
        _remaining = remaining;
        _held = held;
        _finished = finished;
        QueueRedraw();
    }

    public override void _Draw()
    {
        if (_remaining < 0) return;
        bool open = _remaining > 0;
        Color ink = new("352835");
        Color lamp = _finished ? new("b2b9b2") : !open ? new("ffdb83") :
            (Lever as ReboundLever)?.IsWarning == true ? new("ff7362") : new("59ffe0");
        Vector2 forward = _start.DirectionTo(_end);
        Vector2 wing = forward.Orthogonal() * 28;
        Color carpet = new("475664");
        Color trim = new("eabd77");
        DrawLine(_start, _end, ink, 125, true);
        DrawLine(_start, _end, trim, 114, true);
        DrawLine(_start, _end, carpet, 99, true);
        foreach (Vector2 anchor in new[] { _start, _end })
        {
            DrawSetTransform(anchor, 0, new Vector2(1, 0.65f));
            DrawCircle(Vector2.Zero, 231, ink, true, -1, true);
            DrawCircle(Vector2.Zero, 224, trim, true, -1, true);
            DrawCircle(Vector2.Zero, 211, carpet, true, -1, true);
            DrawArc(Vector2.Zero, 194, 0, Mathf.Tau, 80, trim, 4, true);
            for (int j = 0; j < 8; j++)
            {
                Vector2 stud = Vector2.Right.Rotated(j * Mathf.Tau / 8) * 194;
                DrawCircle(stud, 14, ink, true, -1, true);
                DrawCircle(stud, 9, lamp, true, -1, true);
            }
            DrawSetTransform(Vector2.Zero);
        }
        int n = Mathf.Max(1, Mathf.FloorToInt(_start.DistanceTo(_end) / Mathf.Max(ArrowSpacing, 40)));
        for (int i = 2; i < n - 1; i++)
        {
            Vector2 p = _start.Lerp(_end, i / (float)n);
            Vector2[] mark = [p + wing, p + forward * 31, p - wing];
            DrawPolyline(mark, new Color(ink, open ? 0.83f : 0.45f), 24, true);
            DrawPolyline(mark, new Color(lamp, open ? 1 : 0.7f), 11, true);
        }
        if (_finished) return;
        Vector2 center = _end + GaugeOffset;
        DrawCircle(center, 88, ink, true, -1, true);
        DrawArc(center, 72, 0, Mathf.Tau, 64, new Color("665969"), 13, true);
        float fraction = (Lever as ReboundLever)?.Fraction ?? 0;
        if (open)
            DrawArc(center, 72, -Mathf.Pi/2, Mathf.Tau * fraction - Mathf.Pi/2, 64, lamp, 13, true);
        if (!open)
        {
            DrawArc(center + new Vector2(0,-8), 22, Mathf.Pi, Mathf.Tau, 20, lamp, 10, true);
            DrawRect(new Rect2(center - new Vector2(32,10), new Vector2(64,46)), lamp);
            DrawCircle(center + new Vector2(0,10), 8, ink);
        }
        else if (_held)
        {
            DrawRect(new Rect2(center + new Vector2(-26,-27), new Vector2(16,54)), lamp);
            DrawRect(new Rect2(center + new Vector2(10,-27), new Vector2(16,54)), lamp);
        }
        else
        {
            string seconds = (Mathf.Ceil(_remaining * 10) / 10).ToString("0.0", System.Globalization.CultureInfo.InvariantCulture);
            DrawString(ThemeDB.FallbackFont, center + new Vector2(-76,18), seconds, HorizontalAlignment.Center, 152, 50, lamp);
        }
    }
}
