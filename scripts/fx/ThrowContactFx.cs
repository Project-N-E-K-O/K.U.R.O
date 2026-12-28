using Godot;
using Kuros.Items;
using System;

namespace Kuros.Fx;

/// <summary>可选的碰撞场景接口。在入树前接收本次投掷的有效档位。</summary>
public interface IThrowContactTierEffect
{
    void ConfigureThrowTier(ThrowableTier tier);
}

/// <summary>局部漫画打击。光芯、收尖笔触和弹道碎屑共享一次绘制，不生成物理体。</summary>
public partial class ThrowContactFx : Node2D, IThrowContactTierEffect
{
    [ExportGroup("Tier Profiles")]
    [Export] public ThrowContactTierProfile? SmallProfile { get; set; }
    [Export] public ThrowContactTierProfile? MediumProfile { get; set; }
    [Export] public ThrowContactTierProfile? LargeProfile { get; set; }
    public ThrowableTier ResolvedTier { get; private set; }

    [ExportGroup("Flash")]
    [Export(PropertyHint.Range, "0,2,0.005,suffix:s")] public float FlashDuration { get; set; }
    [Export(PropertyHint.Range, "0,1,0.01")] public float FlashFadeStart { get; set; }
    [Export] public float CoreSize { get; set; }

    [ExportGroup("Elliptical Rim")]
    /// <summary>沿碰撞法线的短半径，控制亮边向家具一侧弯入的深度。</summary>
    [Export(PropertyHint.Range, "0,256,1,or_greater,suffix:px")] public float RimMinorRadius { get; set; }
    /// <summary>沿碰撞表面的长半径，按投掷档位调整。</summary>
    [Export(PropertyHint.Range, "0,512,1,or_greater,suffix:px")] public float RimMajorRadius { get; set; }
    /// <summary>亮边从出现场景到开始淡出时的缩放区间。</summary>
    [Export] public Vector2 RimScaleRange { get; set; }
    [Export(PropertyHint.Range, "0,64,0.5,or_greater,suffix:px")] public float RimWidth { get; set; }
    [Export(PropertyHint.Range, "0,360,1")] public float RimDegrees { get; set; }

    [ExportGroup("Rays")]
    [Export(PropertyHint.Range, "0,24,1")] public int RayCount { get; set; }
    [Export(PropertyHint.Range, "0,360,1")] public float FanDegrees { get; set; }
    [Export] public Vector2 RayLengths { get; set; }
    [Export(PropertyHint.Range, "0,1,0.01")] public float RayInitialFraction { get; set; }
    [Export] public float RayOffset { get; set; }
    [Export] public float RayWidth { get; set; }

    [ExportGroup("Style")]
    [Export] public float OutlineWidth { get; set; }
    [Export] public Color Light { get; set; }
    [Export] public Color Accent { get; set; }
    [Export] public Color Ink { get; set; }

    [ExportGroup("Splinters")]
    [Export(PropertyHint.Range, "0,64,1")] public int ParticleCount { get; set; }
    [Export(PropertyHint.Range, "0,2,0.005,suffix:s")] public float ParticleLifetime { get; set; }
    [Export(PropertyHint.Range, "0,1,0.01")] public float ParticleFadeStart { get; set; }
    [Export] public Vector2 ParticleSpeeds { get; set; }
    [Export] public Vector2 ParticleSizes { get; set; }
    [Export(PropertyHint.Range, "0,360,1")] public float ParticleSpread { get; set; }
    [Export] public float Gravity { get; set; }
    [Export] public float Spin { get; set; }

    [ExportGroup("Normalized Silhouettes")]
    [Export] public Vector2[] Core { get; set; } = Array.Empty<Vector2>();
    [Export] public Vector2[] Stroke { get; set; } = Array.Empty<Vector2>();
    [Export] public Vector2[] Fleck { get; set; } = Array.Empty<Vector2>();

    private (float Angle, float Length)[] _rays = Array.Empty<(float, float)>();
    private (Vector2 Velocity, float Size, float Spin)[] _particles = Array.Empty<(Vector2, float, float)>();
    private Vector2[] _rim = Array.Empty<Vector2>();
    private float _sizeScale = 1f;
    private float _age;
    private Vector2 _gravity;

    public void ConfigureThrowTier(ThrowableTier tier) => ResolvedTier = tier;

    public override void _Ready()
    {
        var profile = ResolvedTier switch
        {
            ThrowableTier.Small => SmallProfile,
            ThrowableTier.Medium => MediumProfile,
            ThrowableTier.Large => LargeProfile,
            _ => null
        };
        // 只在新建的碰撞实例上应用一次。无档或未配置时直接使用场景基础值。
        if (profile != null)
        {
            _sizeScale = profile.SizeScale > 0 ? profile.SizeScale : 1f;
            Scale *= _sizeScale;
            RimMajorRadius *= profile.RimMajorRadiusScale;
            RimWidth *= profile.RimWidthScale;
            RayCount = Mathf.RoundToInt(RayCount * profile.RayCountScale);
            ParticleCount = Mathf.RoundToInt(ParticleCount * profile.ParticleCountScale);
            FlashDuration *= profile.DurationScale;
            ParticleLifetime *= profile.DurationScale;
        }

        if (RimMinorRadius > 0 && RimMajorRadius > 0 && RimWidth > 0 && RimDegrees > 0)
        {
            // 局部 +X 指向反弹侧，Y 平行于碰撞面。缓存中心线，描边在椭圆成形之后绘制。
            _rim = new Vector2[49];
            float half = Mathf.DegToRad(RimDegrees) * .5f;
            for (int i = 0; i < _rim.Length; i++)
            {
                float a = Mathf.Lerp(-half, half, (float)i / (_rim.Length - 1));
                _rim[i] = new Vector2(RimMinorRadius * (1 - Mathf.Cos(a)), RimMajorRadius * Mathf.Sin(a));
            }
        }

        var rng = new RandomNumberGenerator();
        _rays = new (float, float)[Math.Max(0, RayCount)];
        for (int i = 0; i < _rays.Length; i++)
        {
            float u = RayCount == 1 ? .5f : (float)i / (RayCount - 1);
            _rays[i] = (Mathf.DegToRad((u - .5f) * FanDegrees), rng.RandfRange(RayLengths.X, RayLengths.Y));
        }
        _gravity = GlobalTransform.AffineInverse().BasisXform(Vector2.Down * Gravity);
        _particles = new (Vector2, float, float)[Math.Max(0, ParticleCount)];
        for (int i = 0; i < _particles.Length; i++)
        {
            float angle = Mathf.DegToRad(ParticleSpread * ((i + rng.Randf()) / ParticleCount - .5f));
            _particles[i] = (Vector2.FromAngle(angle) * rng.RandfRange(ParticleSpeeds.X, ParticleSpeeds.Y),
                rng.RandfRange(ParticleSizes.X, ParticleSizes.Y), rng.RandfRange(-Spin, Spin));
        }
    }

    public override void _Process(double delta)
    {
        _age += (float)delta;
        if (_age >= FlashDuration && (_particles.Length == 0 || _age >= ParticleLifetime)) QueueFree();
        else QueueRedraw();
    }

    public override void _Draw()
    {
        if (_age < FlashDuration)
        {
            float t = _age / FlashDuration;
            float open = 1 - (1 - t) * (1 - t);
            float fade = Opacity(t, FlashFadeStart);
            if (_rim.Length > 0)
            {
                // 抵消光芯、笔触和碎屑的档位缩放，保留场景变换及亮边自身的扩张动画。
                float expand = FlashFadeStart > 0 ? Mathf.SmoothStep(0, FlashFadeStart, t) : 1;
                float growth = Mathf.Lerp(RimScaleRange.X, RimScaleRange.Y, expand);
                DrawSetTransform(Vector2.Left * (.5f * RimWidth / _sizeScale), 0, Vector2.One * (growth / _sizeScale));
                if (OutlineWidth > 0 && Ink.A > 0)
                    DrawPolyline(_rim, new Color(Ink, Ink.A * fade), RimWidth + OutlineWidth, true);
                DrawPolyline(_rim, new Color(Light, Light.A * fade), RimWidth, true);
            }
            foreach (var (angle, length) in _rays)
            {
                float start = open * open * length;
                float end = Mathf.Lerp(length * RayInitialFraction, length, open);
                Vector2 size = new(end - start, RayWidth * (1 - t));
                var axis = Vector2.FromAngle(angle);
                Paint(Stroke, axis * (start + RayOffset), angle, size, Light, fade);
            }
            Paint(Core, Vector2.Zero, 0, Vector2.One * CoreSize * (1 - t), Light, fade);
        }
        if (_age >= ParticleLifetime) return;
        float life = _age / ParticleLifetime;
        float opacity = Opacity(life, ParticleFadeStart);
        for (int i = 0; i < _particles.Length; i++)
        {
            var (velocity, size, spin) = _particles[i];
            Vector2 pos = velocity * _age + _gravity * (.5f * _age * _age);
            Paint(Fleck, pos, velocity.Angle() + spin * _age, Vector2.One * size * (1 - life * life),
                i % 2 == 0 ? Accent : Light, opacity);
        }
    }

    private static float Opacity(float progress, float fadeStart)
        => progress <= fadeStart ? 1 : 1 - Mathf.SmoothStep(fadeStart, 1, progress);

    private void Paint(Vector2[] shape, Vector2 center, float angle, Vector2 size, Color color, float opacity)
    {
        if (shape.Length < 3 || size.X <= 0 || size.Y <= 0 || opacity <= 0) return;
        if (OutlineWidth > 0 && Ink.A > 0)
        {
            DrawSetTransformMatrix(new Transform2D(angle, size + Vector2.One * (OutlineWidth * opacity), 0, center));
            DrawColoredPolygon(shape, new Color(Ink, Ink.A * opacity));
        }
        DrawSetTransformMatrix(new Transform2D(angle, size, 0, center));
        DrawColoredPolygon(shape, new Color(color, color.A * opacity));
    }
}
