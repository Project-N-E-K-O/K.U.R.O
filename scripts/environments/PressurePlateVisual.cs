using Godot;
using Kuros.Fx;

namespace Kuros.Environments;

/// <summary>各状态优先显示外部贴图，未配置时绘制占位踏面。</summary>
[Tool, GlobalClass]
public partial class PressurePlateVisual : Node2D
{
    private float _diameter = 510;
    /// <summary>占位踏面的直径，同时作为外部贴图的显示宽度。</summary>
    [Export(PropertyHint.Range, "1,2048,1,or_greater")]
    public float Diameter
    {
        get => _diameter;
        set { _diameter = value; QueueRedraw(); }
    }

    private float _perspective = 1f / 3f;
    /// <summary>纵向压缩比例。0 保持原始尺寸，越大越扁。已绘制透视的贴图可设为 0。</summary>
    [Export(PropertyHint.Range, "0,0.9,0.001")]
    public float Perspective
    {
        get => _perspective;
        set { _perspective = Mathf.Clamp(value, 0, .9f); QueueRedraw(); }
    }

    private Texture2D? _idleTexture, _pressedTexture;
    [Export] public Texture2D? IdleTexture
    {
        get => _idleTexture;
        set { _idleTexture = value; QueueRedraw(); }
    }
    [Export] public Texture2D? PressedTexture
    {
        get => _pressedTexture;
        set { _pressedTexture = value; QueueRedraw(); }
    }

    [ExportGroup("Placeholder")]
    private float _ink = .01f;
    [Export(PropertyHint.Range, "0,0.08,0.001")]
    public float FrameIrregularity
    {
        get => _ink;
        set { _ink = Mathf.Clamp(value, 0, .08f); _outline = null; QueueRedraw(); }
    }
    [Export(PropertyHint.Range, "0,1,0.01")] public float MorphSeconds { get; set; } = .26f;
    private Color _markerIdle = new("ff514b"), _markerPressed = new("56ff89");
    [Export] public Color MarkerIdle
    {
        get => _markerIdle;
        set { _markerIdle = value; QueueRedraw(); }
    }
    [Export] public Color MarkerPressed
    {
        get => _markerPressed;
        set { _markerPressed = value; QueueRedraw(); }
    }
    [Export(PropertyHint.Range, "0,2,0.05")] public float PulseSeconds { get; set; } = .45f;
    [Export] public Color IdleColor { get; set; } = new("ffcc76");
    [Export] public Color LitColor { get; set; } = new("61ffe4");

    private bool _pressed;
    private float _pulse;
    internal float Morph { get; private set; }
    private float TargetMorph => _pressed ? 1 : 0;

    public override void _Ready() => SetProcess(false);

    internal void ShowState(bool pressed)
    {
        _pulse = pressed && !_pressed && PressedTexture == null ? PulseSeconds : 0;
        _pressed = pressed;
        if (MorphSeconds <= 0 || (_pressed ? PressedTexture : IdleTexture) != null)
            Morph = TargetMorph;
        SetProcess(_pulse > 0 || Morph != TargetMorph);
        QueueRedraw();
    }

    public override void _Process(double delta)
    {
        _pulse = Mathf.Max(0, _pulse - (float)delta);
        Morph = MorphSeconds <= 0 ? TargetMorph : Mathf.MoveToward(Morph, TargetMorph, (float)delta / MorphSeconds);
        if (_pulse <= 0 && Morph == TargetMorph) SetProcess(false);
        QueueRedraw();
    }

    internal Vector2 ProjectedSize => new(Diameter, Diameter * (1 - Perspective));

    public override void _Draw()
    {
        if (Diameter <= 0) return;
        var projected = ProjectedSize;
        if ((_pressed ? PressedTexture : IdleTexture) is { } texture)
        {
            if (texture.GetWidth() <= 0) return;
            projected.Y *= (float)texture.GetHeight() / texture.GetWidth();
            DrawTextureRect(texture, new Rect2(-projected / 2, projected), false);
            return;
        }

        float t = Mathf.SmoothStep(0, 1, Morph);
        Color ink = new("302638"), rim = new("e8bb7b"), lamp = IdleColor.Lerp(LitColor, t);
        var scale = projected / 500;
        Disc(258, new Color("352a4077"), scale, 13);
        Disc(250, ink, scale);
        Disc(237, rim, scale, inner: true);
        Disc(221, new Color("514257"), scale);
        DrawSetTransform(Vector2.Zero, 0, scale);
        if (_pulse > 0 && PulseSeconds > 0)
        {
            float strength = _pulse / PulseSeconds;
            DrawArc(Vector2.Zero, 250 + 110 * (1 - strength), 0, Mathf.Tau, 72,
                new Color(lamp, strength), 18, true);
        }
        Disc(182, ink, scale);
        float lift = -20 * (1 - t);
        Disc(171, lamp, scale, lift);
        Disc(156, new Color("74454a").Lerp(new Color("16636a"), t), scale, lift, true);
        DrawSetTransform(Vector2.Down * lift * scale, 0, scale);
        DrawMarker(t, ink);
    }

    // 热重载后以顶点数据本身判断缓存是否存在，避免单独恢复就绪标记。
    private (Vector2[] Outer, Vector2[] Inner)? _outline;

    private void Disc(float radius, Color color, Vector2 scale, float y = 0, bool inner = false)
    {
        if (_ink == 0)
        {
            DrawSetTransform(Vector2.Down * y * scale, 0, scale);
            DrawCircle(Vector2.Zero, radius, color, true, -1, true);
            return;
        }
        var outline = _outline ??= InkProjection.BuildDiscOutline(_ink);
        DrawSetTransform(Vector2.Down * y * scale, 0, scale * radius);
        DrawColoredPolygon(inner ? outline.Inner : outline.Outer, color);
    }

    private readonly Vector2[] _petal = new Vector2[33];

    private void DrawMarker(float t, Color outline)
    {
        // 内角先向中心拉出，外尖随后收拢，曲边在中途鼓起再收回。
        float pull = 4 * t * (1 - t);
        float gap = 36 * (1 - t);
        float tip = Mathf.Lerp(119, 101, t) + 7 * pull;
        float core = gap * (1 - t);
        var start = new Vector2(tip, gap);
        var end = new Vector2(gap, tip);
        var bend = Vector2.One * (gap + (tip - gap) * (.26f + .2f * pull));
        var corner = Vector2.One * core;
        var color = MarkerIdle.Lerp(MarkerPressed, Mathf.SmoothStep(.2f, .8f, t));
        for (int quadrant = 0; quadrant < 4; quadrant++)
        {
            var sign = new Vector2((quadrant & 1) == 0 ? 1 : -1, quadrant < 2 ? 1 : -1);
            for (int i = 0; i <= 16; i++)
            {
                float u = i / 16f;
                var arc = start.Lerp(bend, u).Lerp(bend.Lerp(end, u), u);
                arc += Vector2.One * (95 * _ink * InkProjection.Drift(2 * u, quadrant) * u * (1 - u));
                _petal[i] = arc * sign;
            }
            for (int i = 1; i <= 8; i++)
            {
                float u = i / 8f;
                var side = end.Lerp(corner, u) + Vector2.Right * (32 * pull * u * (1 - u));
                _petal[16 + i] = side * sign;
                _petal[32 - i] = new Vector2(side.Y, side.X) * sign;
            }
            _petal[32] = _petal[0];
            DrawColoredPolygon(_petal, color);
            DrawPolyline(_petal, outline, 7, true);
        }
    }
}
