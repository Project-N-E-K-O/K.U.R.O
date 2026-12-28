using Godot;

namespace Kuros.UI;

/// <summary>蓄力光柱在画面外时，沿用屏边计时框提示来向。入镜后交给原光柱。</summary>
public partial class OverloadWarning : EdgeProgressIndicator
{
    private static readonly Color Alert = new("ffac48");

    internal void ShowCharge(Node2D source, float progress) => Present(source, progress, Alert);
    protected override (float Fraction, Color Color) PreviewStyle() => (.7f, Alert);

    protected override void DrawSymbol()
    {
        DrawColoredPolygon([new(-4, -16), new(4, -16), new(2, 5), new(-2, 5)], Accent);
        DrawCircle(new Vector2(0, 13), 3.5f, Accent, true, -1, true);
    }
}
