using Godot;
using Kuros.Fx;

namespace Kuros.Environments;

/// <summary>舞台前沿的手绘号牌。原点为牌面中心，厚度向后延伸。</summary>
[Tool, GlobalClass]
public partial class MusicStageNumberVisual : Node2D
{
    private int _preview = 1, _number;
    private float _diameter = 300, _perspective = .12f, _thickness = 32, _ink = .035f;
    private (Vector2[] Outer, Vector2[] Inner)? _outline;

    /// <summary>仅在编辑器显示，不参与出题或验码。</summary>
    [Export(PropertyHint.Range, "1,4,1")]
    public int PreviewNumber
    {
        get => _preview;
        set { _preview = Mathf.Clamp(value, 1, MusicCodeRoom.DigitCount); QueueRedraw(); }
    }

    [Export(PropertyHint.Range, "1,1024,1,or_greater")]
    public float Diameter
    {
        get => _diameter;
        set { _diameter = Mathf.Max(1, value); QueueRedraw(); }
    }

    /// <summary>与踏板相同，0 为正圆，0.5 将牌面和数字的高度压到一半。</summary>
    [Export(PropertyHint.Range, "0,0.9,0.001")]
    public float Perspective
    {
        get => _perspective;
        set { _perspective = Mathf.Clamp(value, 0, .9f); QueueRedraw(); }
    }

    /// <summary>顶面露出的局部像素高度。设为 0 时只画正面。</summary>
    [Export(PropertyHint.Range, "0,160,1,or_greater")]
    public float Thickness
    {
        get => _thickness;
        set { _thickness = Mathf.Max(0, value); QueueRedraw(); }
    }

    [Export(PropertyHint.Range, "0,0.08,0.001")]
    public float FrameIrregularity
    {
        get => _ink;
        set { _ink = Mathf.Clamp(value, 0, .08f); _outline = null; QueueRedraw(); }
    }

    internal Vector2 ProjectedSize => new(Diameter, Diameter * (1 - Perspective));
    internal int DisplayedNumber => Engine.IsEditorHint() ? PreviewNumber : _number;

    internal void ShowNumber(int number)
    {
        _number = number;
        QueueRedraw();
    }

    public override void _Draw()
    {
        if (DisplayedNumber == 0) return;
        var outline = _outline ??= InkProjection.BuildDiscOutline(_ink);
        var axes = ProjectedSize / 2;
        var ink = new Color("241b2b");
        var gold = new Color("f5c675");

        // 在相同的上下轮廓之间连接两侧，正面覆盖后缘，避免把背面线画到数字上。
        void Layer(Vector2[] edge, float radius, Color color, float depth = 0)
        {
            var size = axes * radius;
            DrawSetTransform(Vector2.Zero, 0, size);
            if (depth <= 0) { DrawColoredPolygon(edge, color); return; }
            int half = edge.Length / 2;
            var side = new Vector2[edge.Length + 2];
            for (int i = 0; i <= half; i++)
            {
                side[i] = edge[i];
                side[half + 1 + i] = edge[(half + i) % edge.Length] - new Vector2(0, depth / size.Y);
            }
            DrawColoredPolygon(side, color);
        }

        if (Thickness > 0)
        {
            Layer(outline.Outer, 1, ink, Thickness);
            Layer(outline.Inner, .93f, new Color("bc8055"), Thickness);
        }
        Layer(outline.Outer, 1, ink);
        Layer(outline.Inner, .93f, gold);
        Layer(outline.Outer, .83f, new Color("3c2b41"));
        DrawSetTransform(Vector2.Zero, 0, axes / 100);
        InkDigits.Draw(this, DisplayedNumber, new Color("fff1c3"));
    }
}
