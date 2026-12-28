using Godot;

namespace Kuros.Fx;

public interface IRadiusEffect
{
    float Radius { get; set; }
}

public interface IProjectedArea : IRadiusEffect
{
    float DepthRatio { get; set; }
    float ProjectionHeight { get; set; }
}

[GlobalClass]
public partial class HealingParticles : Node2D, IProjectedArea
{
    [Export] public bool Loop { get; set; }
    [Export] public Color ParticleColor { get; set; } = new("29ed78");
    [Export] public Vector2 Spread { get; set; } = new(115, 105);
    [Export] public Vector2 CrossSizeRange { get; set; } = new(18, 50);
    [Export(PropertyHint.Range, "0,80,1")] public int CrossCount { get; set; } = 8;
    [Export(PropertyHint.Range, "0.2,4,0.05")] public float Lifetime { get; set; } = 1.25f;
    [Export(PropertyHint.Range, "0,500,1")] public float Rise { get; set; } = 140;
    /// <summary>可选的独立粒子层，避免每帧重建静止的投影。</summary>
    [Export] public Node2D? ParticleLayer { get; set; }
    private float _radius, _depthRatio = 1, _height, _beamOpacity = .18f, _topFade = .22f;
    private bool _showRing;
    private Color _tint = new("35eb83");

    [ExportGroup("Area")]
    [Export] public float Radius { get => _radius; set => SetArea(ref _radius, value); }
    [Export] public bool ShowRing { get => _showRing; set => SetArea(ref _showRing, value); }
    [Export] public Node2D? GroundRing { get; set; }
    [Export(PropertyHint.Range, "0.1,1,0.01")]
    public float DepthRatio { get => _depthRatio; set => SetArea(ref _depthRatio, value); }
    [Export(PropertyHint.Range, "0,1000,1,or_greater")]
    public float ProjectionHeight { get => _height; set => SetArea(ref _height, value); }
    [Export(PropertyHint.Range, "0,1,0.01")]
    public float BeamOpacity { get => _beamOpacity; set => SetArea(ref _beamOpacity, value); }
    [Export(PropertyHint.Range, "0.01,0.8,0.01")]
    public float TopFadeRatio { get => _topFade; set => SetArea(ref _topFade, value); }
    [Export] public Color Tint { get => _tint; set => SetArea(ref _tint, value); }

    // 两层的连接点由实时高度决定。即使关掉粒子，也要在同一帧刷新。
    protected void SetArea<T>(ref T current, T value) where T : struct, System.IEquatable<T>
    {
        if (current.Equals(value)) return;
        current = value;
        QueueRedraw();
        if (IsInstanceValid(GroundRing)) GroundRing!.QueueRedraw();
    }

    private struct Particle
    {
        public Vector2 Start;
        public float Age, Size, Drift, Rise;
        public Color Color;
    }

    private Particle[] _particles = [];
    private readonly RandomNumberGenerator _random = new();
    public override void _Ready()
    {
        if (IsInstanceValid(GroundRing))
        {
            GroundRing!.Draw += DrawGround;
            GroundRing.QueueRedraw();
        }
        if (Engine.IsEditorHint()) { SetProcess(false); return; }
        if (IsInstanceValid(ParticleLayer)) ParticleLayer!.Draw += DrawParticles;
        _particles = new Particle[Mathf.Clamp(CrossCount, 0, 80) * 2];
        for (int i = 0; i < _particles.Length; i++)
        {
            float phase = i / (float)_particles.Length;
            ResetParticle(i, Loop ? phase : -phase * .28f);
        }
        if (_particles.Length == 0 && Loop) SetProcess(false);
    }

    private void ResetParticle(int index, float age)
    {
        ref var p = ref _particles[index];
        p.Age = age;
        p.Start = Vector2.FromAngle(_random.Randf() * Mathf.Tau) * Mathf.Sqrt(_random.Randf()) * (Radius > 0 ? Vector2.One * Radius : Spread);
        p.Size = _random.RandfRange(CrossSizeRange.X, CrossSizeRange.Y);
        p.Rise = Rise * _random.RandfRange(.65f, 1.15f);
        p.Drift = _random.RandfRange(-.4f, .4f) * p.Size;
        p.Color = ParticleColor.Lightened(_random.RandfRange(0, .36f));
    }

    public override void _Process(double delta)
    {
        // 无粒子的循环投影仍可由派生类驱动材质。
        if (Loop && _particles.Length == 0) return;
        bool alive = false;
        for (int i = 0; i < _particles.Length; i++)
        {
            ref var p = ref _particles[i];
            p.Age += (float)delta / Mathf.Max(.2f, Lifetime);
            if (Loop && p.Age >= 1) ResetParticle(i, p.Age % 1);
            alive |= p.Age < 1;
        }
        if (!alive) { QueueFree(); return; }
        if (IsInstanceValid(ParticleLayer)) ParticleLayer!.QueueRedraw();
        else QueueRedraw();
    }

    private readonly Vector2[] _quad = new Vector2[4];
    private readonly Vector2[] _quadUv = new Vector2[4];
    private readonly Color[] _colors = new Color[4];
    private readonly Vector2[] _tip = new Vector2[3];
    private readonly Vector2[] _tipUv = new Vector2[3];
    private readonly Color[] _tipColors = new Color[3];
    private readonly Vector2[] _edgePoints = new Vector2[3];
    private readonly Color[] _edgeColors = new Color[3];

    // 派生投影可替换轮廓笔触，沿用地面填色、切线和光锥渐变。
    protected virtual bool DrawStandardOutline => true;

    // 椭圆参数点 (a cos θ, b sin θ) 的切线经过 (0, -h) 时，sin θ = -b/h。
    internal bool TryGetTangentAngle(out float angle)
    {
        float depth = Radius * DepthRatio;
        angle = 0;
        if (depth <= 0 || ProjectionHeight <= depth) return false;
        angle = -Mathf.Asin(depth / ProjectionHeight);
        return true;
    }

    private void DrawProjection()
    {
        if (!TryGetTangentAngle(out float start)) return;
        float depth = Radius * DepthRatio;
        float fade = Mathf.Clamp(TopFadeRatio, .01f, .8f);
        float opacity = BeamOpacity * Mathf.SmoothStep(0, fade * ProjectionHeight, ProjectionHeight - depth);
        var source = Vector2.Up * ProjectionHeight;
        _tip[0] = _edgePoints[0] = source;
        // 只有锥面填色带有 UV.y = 2 标记。UV.x 在椭圆上缘为 0，在光源为 1。
        float span = Mathf.Max(ProjectionHeight - depth, .001f);
        _tipUv[0] = new Vector2(1, 2);
        _tipColors[0] = new Color(Tint.Lightened(.55f), 0);
        _edgeColors[0] = new Color(Tint, 0);
        _edgeColors[1] = _edgeColors[2] = new Color(Tint, opacity * 2);

        // 从右切点沿前侧长弧走到左切点。顶部三角扇和下方光幕共用渐变交界。
        const int steps = 64;
        for (int i = 0; i <= steps; i++)
        {
            float t = (float)i / steps;
            float angle = Mathf.Lerp(start, Mathf.Pi - start, t);
            var bottom = new Vector2(Radius * Mathf.Cos(angle), depth * Mathf.Sin(angle));
            var shoulder = source.Lerp(bottom, fade);
            float edge = Mathf.Pow(Mathf.Abs(Mathf.Cos(Mathf.Pi * t)), 10);
            var peak = new Color(Tint.Lightened(.55f), opacity * (1.25f + edge));
            var ground = new Color(Tint, opacity * (.18f + edge));
            _tip[1] = _quad[1] = shoulder;
            _quad[2] = bottom;
            _tipUv[1] = _quadUv[1] = new Vector2((-shoulder.Y - depth) / span, 2);
            _quadUv[2] = new Vector2((-bottom.Y - depth) / span, 2);
            _tipColors[1] = _colors[1] = peak.Lerp(ground, fade);
            _colors[2] = ground;
            if (i > 0)
            {
                DrawPolygon(_tip, _tipColors, _tipUv);
                DrawPolygon(_quad, _colors, _quadUv);
            }
            if (DrawStandardOutline && (i == 0 || i == steps))
            {
                _edgePoints[1] = shoulder;
                _edgePoints[2] = bottom;
                DrawPolylineColors(_edgePoints, _edgeColors, 2, true);
            }
            _tip[2] = _quad[0] = shoulder;
            _quad[3] = bottom;
            _tipUv[2] = _quadUv[0] = _tipUv[1];
            _quadUv[3] = _quadUv[2];
            _tipColors[2] = _colors[0] = _colors[1];
            _colors[3] = ground;
        }
    }

    protected virtual void DrawGround()
    {
        if (!ShowRing || Radius <= 0) return;
        var layer = IsInstanceValid(GroundRing) ? GroundRing! : this;
        layer.DrawSetTransform(Vector2.Zero, 0, new Vector2(1, DepthRatio));
        layer.DrawCircle(Vector2.Zero, Radius, new Color(Tint, .09f));
        layer.DrawArc(Vector2.Zero, Radius, 0, Mathf.Tau, 96, new Color(Tint, .13f), 14, true);
        if (DrawStandardOutline)
        {
            layer.DrawArc(Vector2.Zero, Radius, 0, Mathf.Tau, 96, new Color(Tint, .8f), 3, true);
            if (Radius > 6) layer.DrawArc(Vector2.Zero, Radius - 6, 0, Mathf.Tau, 96, new Color(Tint, .3f), 1, true);
        }
        layer.DrawSetTransformMatrix(Transform2D.Identity);
    }

    public override void _Draw()
    {
        if (!IsInstanceValid(GroundRing)) DrawGround();
        if (ProjectionHeight > 0 && Radius > 0) DrawProjection();
        if (!IsInstanceValid(ParticleLayer)) DrawParticles();
    }

    private void DrawParticles()
    {
        var layer = IsInstanceValid(ParticleLayer) ? ParticleLayer! : this;
        for (int i = 0; i < _particles.Length; i++)
        {
            ref var p = ref _particles[i];
            float t = p.Age;
            if (t <= 0 || t >= 1) continue;
            float opacity = Mathf.SmoothStep(0, .18f, t) * (1 - Mathf.SmoothStep(.57f, 1, t));
            Vector2 center = new Vector2(p.Start.X, p.Start.Y * DepthRatio)
                + new Vector2(p.Drift * Mathf.Sin(t * Mathf.Pi), -p.Rise * t);
            float size = p.Size * (.65f + .35f * opacity);
            var ink = new Color(p.Color, opacity * p.Color.A);
            if (i % 2 == 1)
            {
                layer.DrawCircle(center, size * .095f, ink, true, -1, true);
                continue;
            }
            layer.DrawCircle(center, size * .72f, new Color(ink, ink.A * .09f), true, -1, true);
            DrawBar(layer, center, Vector2.Right * size * .35f, size * .30f, ink);
            DrawBar(layer, center, Vector2.Down * size * .35f, size * .30f, ink);
        }
    }

    private static void DrawBar(Node2D layer, Vector2 center, Vector2 arm, float width, Color ink)
    {
        layer.DrawLine(center - arm, center + arm, ink, width, true);
        layer.DrawCircle(center - arm, width / 2, ink, true, -1, true);
        layer.DrawCircle(center + arm, width / 2, ink, true, -1, true);
    }
}
