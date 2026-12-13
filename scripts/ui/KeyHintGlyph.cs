using Godot;

namespace Kuros.UI;

/// <summary>镂空字形的黑色遮罩。鼠标图形由线条绘制，不额外维护贴图。</summary>
[Tool]
public partial class KeyHintGlyph : Control
{
    public const float DefaultStrokeRatio = .045f;
    // 正式组件、预览检查器和滑块共用，调整范围时不再各自保留上限。
    public const float MaxStrokeRatio = .3f;
    public const string StrokeRatioRange = "0,0.3,0.005";
    public string KeyText { get; set; } = "E";
    public Font GlyphFont { get; set; } = null!;
    public int FontSize { get; set; } = 32;
    public int MouseButtonIndex { get; set; }
    /// <summary>额外镂空描边相对于字形字号的比例；0 保留字体原始笔画。</summary>
    public float GlyphStrokeRatio { get; set; } = DefaultStrokeRatio;

    public override void _Draw()
    {
        float strokeRatio = Mathf.Clamp(GlyphStrokeRatio, 0, MaxStrokeRatio);
        if (MouseButtonIndex == 0)
        {
            Vector2 textSize = GlyphFont.GetStringSize(KeyText, HorizontalAlignment.Left, -1, FontSize);
            Vector2 baseline = new((Size.X - textSize.X) * .5f,
                (Size.Y - GlyphFont.GetHeight(FontSize)) * .5f + GlyphFont.GetAscent(FontSize));
            int outlinePixels = Mathf.Max(0, Mathf.RoundToInt(FontSize * strokeRatio));
            if (outlinePixels > 0)
                DrawStringOutline(GlyphFont, baseline, KeyText, HorizontalAlignment.Left, -1, FontSize,
                    outlinePixels, Colors.Black);
            DrawString(GlyphFont, baseline, KeyText, HorizontalAlignment.Left, -1, FontSize, Colors.Black);
            return;
        }
        Vector2 center = Size * .5f;
        float w = Size.Y * .23f, h = Size.Y * .31f;
        var outline = new Vector2[25];
        for (int i = 0; i < outline.Length; i++)
        {
            float angle = Mathf.Tau * i / (outline.Length - 1);
            outline[i] = center + new Vector2(Mathf.Cos(angle) * w, Mathf.Sin(angle) * h);
        }
        // 鼠标线条本身就是镂空主体，不能照搬字体的外扩像素量，否则会吞没按键区域。
        // 全参数范围约为原线宽的 0.73–1.63 倍，保留未按下按钮的白色区域。
        float strokeScale = strokeRatio <= DefaultStrokeRatio
            ? Mathf.Lerp(.73f, 1, strokeRatio / DefaultStrokeRatio)
            : Mathf.Lerp(1, 1.63f, (strokeRatio - DefaultStrokeRatio) / (MaxStrokeRatio - DefaultStrokeRatio));
        float outlineWidth = Mathf.Max(1, Size.Y * .035f * strokeScale);
        float dividerWidth = Mathf.Max(1, Size.Y / 30f * strokeScale);
        DrawPolyline(outline, Colors.Black, outlineWidth, true);
        DrawLine(center + new Vector2(0, -h), center + new Vector2(0, 0), Colors.Black, dividerWidth, true);
        DrawLine(center + new Vector2(-w, 0), center + new Vector2(w, 0), Colors.Black, dividerWidth, true);
        if (MouseButtonIndex is 1 or 2)
        {
            float sign = MouseButtonIndex == 1 ? -1 : 1;
            // 留白与按键标记随图标尺寸缩放，小字号也能区分左右键。
            float gap = Size.Y / 30f, inset = Size.Y / 15f;
            DrawColoredPolygon(new[] { center + new Vector2(sign * gap, -h + inset),
                center + new Vector2(sign * (w - inset), -h * .55f),
                center + new Vector2(sign * (w - inset * .75f), -inset), center + new Vector2(sign * gap, -inset) }, Colors.Black);
        }
        else DrawCircle(center + new Vector2(0, -h * .48f), Size.Y * .055f, Colors.Black);
    }
}
