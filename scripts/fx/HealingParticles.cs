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
    [ExportGroup("Area")]
    [Export] public float Radius { get; set; }
    [Export] public bool ShowRing { get; set; }
    [Export] public Node2D? GroundRing { get; set; }
    [Export(PropertyHint.Range, "0.1,1,0.01")] public float DepthRatio { get; set; } = 1;
    [Export(PropertyHint.Range, "0,1000,1,or_greater")] public float ProjectionHeight { get; set; }
    [Export(PropertyHint.Range, "0,1,0.01")] public float BeamOpacity { get; set; } = .18f;
    [Export(PropertyHint.Range, "0.01,0.8,0.01")] public float TopFadeRatio { get; set; } = .22f;
    [Export] public Color Tint { get; set; } = new("35eb83");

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
        bool alive = false;
        for (int i = 0; i < _particles.Length; i++)
        {
            ref var p = ref _particles[i];
            p.Age += (float)delta / Mathf.Max(.2f, Lifetime);
            if (Loop && p.Age >= 1) ResetParticle(i, p.Age % 1);
            alive |= p.Age < 1;
        }
        if (alive) QueueRedraw();
        else QueueFree();
    }

    private readonly Vector2[] _quad = new Vector2[4];
    private readonly Color[] _colors = new Color[4];
    private readonly Vector2[] _tip = new Vector2[3];
    private readonly Color[] _tipColors = new Color[3];
    private readonly Vector2[] _edgePoints = new Vector2[3];
    private readonly Color[] _edgeColors = new Color[3];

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
            _tipColors[1] = _colors[1] = peak.Lerp(ground, fade);
            _colors[2] = ground;
            if (i > 0)
            {
                DrawPolygon(_tip, _tipColors);
                DrawPolygon(_quad, _colors);
            }
            if (i == 0 || i == steps)
            {
                _edgePoints[1] = shoulder;
                _edgePoints[2] = bottom;
                DrawPolylineColors(_edgePoints, _edgeColors, 2, true);
            }
            _tip[2] = _quad[0] = shoulder;
            _quad[3] = bottom;
            _tipColors[2] = _colors[0] = _colors[1];
            _colors[3] = ground;
        }
    }

    private void DrawGround()
    {
        if (!ShowRing || Radius <= 0) return;
        var layer = IsInstanceValid(GroundRing) ? GroundRing! : this;
        layer.DrawSetTransform(Vector2.Zero, 0, new Vector2(1, DepthRatio));
        layer.DrawCircle(Vector2.Zero, Radius, new Color(Tint, .09f));
        layer.DrawArc(Vector2.Zero, Radius, 0, Mathf.Tau, 96, new Color(Tint, .13f), 14, true);
        layer.DrawArc(Vector2.Zero, Radius, 0, Mathf.Tau, 96, new Color(Tint, .8f), 3, true);
        if (Radius > 6) layer.DrawArc(Vector2.Zero, Radius - 6, 0, Mathf.Tau, 96, new Color(Tint, .3f), 1, true);
        layer.DrawSetTransformMatrix(Transform2D.Identity);
    }

    private (float, float, Color, bool) _ringStyle;

    public override void _Draw()
    {
        if (!IsInstanceValid(GroundRing)) DrawGround();
        else if (_ringStyle != (Radius, DepthRatio, Tint, ShowRing))
        {
            _ringStyle = (Radius, DepthRatio, Tint, ShowRing);
            GroundRing!.QueueRedraw();
        }
        if (ProjectionHeight > 0 && Radius > 0) DrawProjection();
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
                DrawCircle(center, size * .095f, ink, true, -1, true);
                continue;
            }
            DrawCircle(center, size * .72f, new Color(ink, ink.A * .09f), true, -1, true);
            DrawBar(center, Vector2.Right * size * .35f, size * .30f, ink);
            DrawBar(center, Vector2.Down * size * .35f, size * .30f, ink);
        }
    }

    private void DrawBar(Vector2 center, Vector2 arm, float width, Color ink)
    {
        DrawLine(center - arm, center + arm, ink, width, true);
        DrawCircle(center - arm, width / 2, ink, true, -1, true);
        DrawCircle(center + arm, width / 2, ink, true, -1, true);
    }
}
