using Godot;
using System.Collections.Generic;

namespace Kuros.Fx;

/// <summary>光锥与椭圆共用的手绘描边。在投影局部空间采样，平移时复用画布上的三角带。</summary>
[Tool, GlobalClass]
public partial class InkProjection : HealingParticles
{
    private float _irregularity = .055f, _ringWidth = 8, _sideWidth = 5, _breaks = 1, _retrace = .85f;
    private int _seed;
    private bool _randomizeStrokeSeed;
    // 笔触使用独立随机流，不消耗难度、掉落或同伴游走的随机数。
    private static readonly System.Random StrokeRandom = new();
    internal static int RollStrokeOffset() => StrokeRandom.Next(1, int.MaxValue);
    internal int? StrokeOffset { private get; set; }
    internal long EffectiveStrokeSeed => (long)StrokeSeed + (RandomizeStrokeSeed ? StrokeOffset ?? 0 : 0);
    // 大种子先用双精度取余，保留相邻手动种子的差异。
    private float SeedPhase => (float)Mathf.PosMod(EffectiveStrokeSeed * 2.399963d, System.Math.Tau);

    [ExportGroup("Ink")]
    /// <summary>非零时仅调节轮廓起伏和笔压，断笔和回笔独立。0 恢复原始规则描边。</summary>
    [Export(PropertyHint.Range, "0,0.08,0.001")]
    public float FrameIrregularity { get => _irregularity; set => SetArea(ref _irregularity, value); }
    [Export(PropertyHint.Range, "1,20,0.25")]
    public float RingWidth { get => _ringWidth; set => SetArea(ref _ringWidth, value); }
    [Export(PropertyHint.Range, "1,16,0.25")]
    public float SideWidth { get => _sideWidth; set => SetArea(ref _sideWidth, value); }
    /// <summary>切点附近的断笔长度。0 保留连续的主线。</summary>
    [Export(PropertyHint.Range, "0,1,0.01")]
    public float CornerBreak { get => _breaks; set => SetArea(ref _breaks, value); }
    /// <summary>偏离主线的短回笔，0 关闭。</summary>
    [Export(PropertyHint.Range, "0,1,0.01")]
    public float Retrace { get => _retrace; set => SetArea(ref _retrace, value); }
    [Export] public int StrokeSeed { get => _seed; set => SetArea(ref _seed, value); }
    /// <summary>运行时在固定种子上叠加一次随机偏移。编辑器始终预览固定种子。</summary>
    [Export] public bool RandomizeStrokeSeed
    {
        get => _randomizeStrokeSeed;
        set => SetArea(ref _randomizeStrokeSeed, value);
    }

    [ExportGroup("Projection Motion")]
    /// <summary>手绘换帧间隔（秒），0 停止换帧。不会重抽基础种子。</summary>
    [Export(PropertyHint.Range, "0,1,0.01,or_greater")] public float StrokeFrameSeconds { get; set; } = .15f;
    /// <summary>局部像素。只微调笔迹和笔压，0 关闭。</summary>
    [Export(PropertyHint.Range, "0,2.5,0.05")] public float StrokeMotionPixels { get; set; }
    /// <summary>光锥上部的明暗变化频率，0 关闭。</summary>
    [Export(PropertyHint.Range, "0,18,0.5")] public float FlickerHz { get; set; } = 11;
    /// <summary>锥面透明度的相对变化上限，0 关闭。地面和粒子不参与。</summary>
    [Export(PropertyHint.Range, "0,0.15,0.005")] public float FlickerStrength { get; set; }

    private static readonly StringName MotionParameter = "projection_motion";
    private ShaderMaterial? _motionMaterial;
    private double _elapsed;
    private Vector4 _motion;

    public override void _Ready()
    {
        // 独立特效每次施放创建新实例，长期存在的机关可在入树前传入已有偏移。
        if (!Engine.IsEditorHint()) StrokeOffset ??= RollStrokeOffset();
        base._Ready();
        if (Engine.IsEditorHint() || Material is not ShaderMaterial { Shader: not null } material) return;
        if (!material.ResourceLocalToScene) Material = material = (ShaderMaterial)material.Duplicate();
        _motionMaterial = material;
        SetProcess(true);
    }

    public override void _Process(double delta)
    {
        base._Process(delta);
        if (_motionMaterial == null || IsQueuedForDeletion()) return;
        _elapsed += delta;
        float phase = SeedPhase;
        var pose = Vector2.Zero;
        if (StrokeFrameSeconds > 0 && StrokeMotionPixels > 0 && !DrawStandardOutline)
        {
            // 三张相近的线稿轮换，各实例按原种子错开换帧时间。
            int frame = (int)(System.Math.Floor(_elapsed / StrokeFrameSeconds + phase / Mathf.Tau) % 3);
            pose = Vector2.FromAngle(phase + frame * (Mathf.Tau / 3)) * Mathf.Min(StrokeMotionPixels, 2.5f);
        }
        var light = Vector2.Zero;
        if (FlickerHz > 0 && FlickerStrength > 0 && ProjectionHeight > Radius * DepthRatio)
        {
            // 低帧率下淡出微闪，防止采样不足时变成缓慢的大幅明暗跳变。
            float gain = Mathf.Min(FlickerStrength, .15f) * (1 - Mathf.SmoothStep(.32f, .5f, (float)delta * FlickerHz));
            float angle = phase + (float)(_elapsed * FlickerHz % 1) * Mathf.Tau;
            light = Vector2.FromAngle(angle) * gain;
        }
        var motion = new Vector4(pose.X, pose.Y, light.X, light.Y);
        if (_motion == motion) return;
        _motion = motion;
        _motionMaterial.SetShaderParameter(MotionParameter, motion);
    }

    protected override bool DrawStandardOutline => FrameIrregularity <= 0 || RingWidth <= 0 || SideWidth <= 0
        || Material is not ShaderMaterial { Shader: not null }
        || (IsInstanceValid(GroundRing) && !GroundRing!.UseParentMaterial);

    // 和小地图一样，长笔的弯曲、短距离的拖笔、笔压用不同频率。环上均为整周期。
    internal static float Drift(float a, float seed)
    {
        float bend = Mathf.Sin(3 * a + seed) + .52f * Mathf.Sin(7 * a - 2 * seed);
        float drag = Mathf.Sin(17 * a + bend + seed) * Mathf.Sin(6 * a - seed);
        return .43f * bend + .31f * drag + .09f * Mathf.Sin(51 * a + 4 * seed);
    }

    internal static float Pressure(float a, float seed) =>
        .36f * Mathf.Sin(4 * a + seed) + .28f * Mathf.Sin(9 * a - seed)
        + .17f * Mathf.Sin(21 * a + 2 * seed) + .09f * Mathf.Sin(63 * a + seed);

    internal static (Vector2[] Outer, Vector2[] Inner) BuildDiscOutline(float ink)
    {
        const int steps = 160;
        var outer = new Vector2[steps];
        var inner = new Vector2[steps];
        // 各圈共享同一条笔迹，内外沿的笔压差只改变描边宽度。
        for (int i = 0; i < steps; i++)
        {
            float a = Mathf.Tau * i / steps;
            var dir = Vector2.FromAngle(a);
            float r = 1 + ink * Drift(a, 1);
            inner[i] = dir * r;
            outer[i] = dir * (r + .55f * ink * Pressure(a, 1));
        }
        return (outer, inner);
    }

    public override void _Draw()
    {
        base._Draw();
        DrawInk(this, !IsInstanceValid(GroundRing) && ShowRing, true);
    }

    protected override void DrawGround()
    {
        base.DrawGround();
        if (ShowRing && IsInstanceValid(GroundRing)) DrawInk(GroundRing!, true, false);
    }

    private void DrawInk(Node2D layer, bool ring, bool sides)
    {
        if (DrawStandardOutline || Radius <= 0 || DepthRatio <= 0) return;
        bool cone = TryGetTangentAngle(out float angle);
        if (!ring && !(sides && cone)) return;
        var ink = new Strokes();
        float seed = SeedPhase;
        float amount = Mathf.Clamp(FrameIrregularity / .08f, 0, 1);
        float size = Mathf.Min(1, Radius * DepthRatio / (4 * Mathf.Max(RingWidth, SideWidth)));
        float width = RingWidth * size;
        var axes = new Vector2(Radius, Radius * DepthRatio);
        // 起降经过椭圆切线临界点时，让缺口与回笔跟随锥面一起淡入淡出。
        float fade = Mathf.Clamp(TopFadeRatio, .01f, .8f);
        float contact = cone ? Mathf.SmoothStep(0, fade * ProjectionHeight, ProjectionHeight - axes.Y) : 0;
        if (sides && cone)
        {
            var source = Vector2.Up * ProjectionHeight;
            var foot = Vector2.FromAngle(angle) * axes;
            float alpha = Mathf.Clamp(BeamOpacity * 2.35f, 0, 1) * contact;
            DrawSide(ink, source, foot, 1, seed, amount, size, fade, alpha);
            DrawSide(ink, source, foot, -1, seed + 2.1f, amount, size, fade, alpha);
        }

        if (ring)
        {
            // 从右切点起笔。两侧缺口错开，前沿稍粗，保留一整圈低亮度柔光作为判定参照。
            float right = angle - .30f + .07f * Mathf.Sin(seed);
            float left = Mathf.Pi - angle - .24f + .06f * Mathf.Cos(seed);
            for (int i = 0; i <= 256; i++)
            {
                float a = i * (Mathf.Tau / 256);
                float d = Mathf.Min(Mathf.Abs(Mathf.AngleDifference(a, right)),
                    Mathf.Abs(Mathf.AngleDifference(a, left)));
                float taper = Mathf.Lerp(1, BreakTaper(d, .055f, .16f), contact);
                float pressure = 1 + amount * (Pressure(a, seed) + .30f * Mathf.Sin(a));
                var p = Vector2.FromAngle(a);
                var normal = (p / axes).Normalized();
                float offset = amount * width * Drift(a, seed);
                ink.Add(i, p * axes + normal * offset, normal, width * pressure * taper, Tint);
            }
            if (cone && Retrace > 0)
            {
                ReturnStroke(ink, axes, right, -.40f, width, seed, amount, contact);
                ReturnStroke(ink, axes, left, .45f, width, seed, amount, contact);
            }
        }
        ink.Draw(layer.GetCanvasItem());
    }

    // 缩短提笔区间而非缩减笔压，避免中等强度只将主线画细却始终不断开。
    private float BreakTaper(float distance, float gap, float shoulder) => CornerBreak <= 0
        ? 1 : Mathf.SmoothStep(gap * CornerBreak, shoulder * CornerBreak, distance);

    private void ReturnStroke(Strokes ink, Vector2 axes, float joint, float span, float width,
        float seed, float amount, float contact)
    {
        for (int i = 0; i <= 28; i++)
        {
            float t = i / 28f;
            float a = joint + span * (t - .28f);
            var p = Vector2.FromAngle(a);
            var normal = (p / axes).Normalized();
            float offset = width * (amount * Drift(a, seed) + contact * Mathf.Lerp(-1.34f, .21f, t));
            float w = width * Retrace * contact * .93f * Mathf.Sin(Mathf.Pi * t) * (1.3f - t);
            ink.Add(i, p * axes + normal * offset, normal, w, Tint);
        }
    }

    private void DrawSide(Strokes ink, Vector2 source, Vector2 foot, int side, float seed,
        float amount, float size, float fade, float alpha)
    {
        var path = foot * new Vector2(side, 1) - source;
        var normal = path.Orthogonal().Normalized() * side;
        float width = SideWidth * size;
        // 极细的锥边也在环的尺度上收笔，避免整段提笔落在两个采样点之间。
        float jointWidth = Mathf.Max(width, RingWidth * size * .5f);
        float end = Mathf.Min(.04f, jointWidth / path.Length());
        float pause = 1 - end * (side > 0 ? 9 : 15);
        int steps = Mathf.Clamp(Mathf.CeilToInt(1 / end), 224, 512);
        for (int i = 0; i <= steps; i++)
        {
            float t = i / (float)steps;
            float a = t * 5;
            float d = Mathf.Abs(t - pause) / end;
            float taper = BreakTaper(d, 1.4f, 5.5f);
            float offset = width * amount * Drift(a, seed) * Mathf.SmoothStep(0, .1f, t);
            float pressure = 1 + amount * (Pressure(a, seed) + .45f * Mathf.SmoothStep(.91f, 1, t));
            var color = new Color(Tint, alpha * Mathf.Min(1, t / fade));
            ink.Add(i, source + path * t + normal * offset, normal, width * pressure * taper, color);
        }
        if (Retrace <= 0) return;
        for (int i = 0; i <= 32; i++)
        {
            float t = i / 32f;
            float u = Mathf.Lerp(Mathf.Max(0, pause - end * 12), 1 + end * 4, t);
            float offset = width * amount * Drift(5 * u, seed) + jointWidth * Mathf.Lerp(2.13f, .41f, t);
            float w = Mathf.Lerp(width, jointWidth, .4f) * Retrace * .9f * Mathf.Sin(Mathf.Pi * t);
            ink.Add(i, source + path * u + normal * offset, normal, w, new Color(Tint, alpha));
        }
    }

    // 一次提交各段。UV 存储有符号横向距离和负值编码的半宽，供专用材质抗锯齿。
    private sealed class Strokes
    {
        private readonly List<Vector2> _points = new(), _uv = new();
        private readonly List<Color> _colors = new();
        private readonly List<int> _indices = new();

        public void Add(int i, Vector2 point, Vector2 normal, float width, Color color)
        {
            float half = Mathf.Max(0, width * .5f);
            float edge = half + 4;
            int n = _points.Count;
            _points.Add(point - normal * edge);
            _points.Add(point + normal * edge);
            _uv.Add(new Vector2(-edge, -1 - half));
            _uv.Add(new Vector2(edge, -1 - half));
            _colors.Add(color);
            _colors.Add(color);
            if (i == 0) return;
            _indices.Add(n - 2); _indices.Add(n - 1); _indices.Add(n);
            _indices.Add(n); _indices.Add(n - 1); _indices.Add(n + 1);
        }

        public void Draw(Rid canvas)
        {
            if (_indices.Count > 0)
                RenderingServer.CanvasItemAddTriangleArray(canvas, _indices.ToArray(), _points.ToArray(),
                    _colors.ToArray(), _uv.ToArray());
        }
    }
}
