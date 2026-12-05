using System;
using System.Collections.Generic;
using Godot;
using Kuros.Items;

namespace Kuros.Fx;

/// <summary>等级决定数量与范围；原碎片的节点缩放、材质尺寸和随机区间保持不变。</summary>
public partial class DestroySmokeEffect : Node2D, IDestructionVisualEffect, IDestructionTierEffect
{
    [ExportGroup("Tier Profiles")]
    /// <summary>None读取家具原始ThrowTier；无家具档位的对象可显式指定。</summary>
    [Export] public ThrowableTier TierOverride { get; set; } = ThrowableTier.None;
    [Export] public ThrowableTier FallbackTier { get; set; } = ThrowableTier.Medium;
    [Export] public DestroySmokeTierProfile? SmallProfile { get; set; }
    [Export] public DestroySmokeTierProfile? MediumProfile { get; set; }
    [Export] public DestroySmokeTierProfile? LargeProfile { get; set; }
    public ThrowableTier ResolvedTier { get; private set; }

    [ExportGroup("Source Center")]
    [Export] public bool AutoFitSource { get; set; } = true;
    /// <summary>可选的手动分布范围；默认0使用等级配置，不影响数量或碎片大小。</summary>
    [Export] public Vector2 SizeOverride { get; set; }
    [Export] public Vector2 CenterOffset { get; set; }

    [ExportGroup("Debris")]
    [Export] public Node2D[] SelectedLitterParts { get; set; } = Array.Empty<Node2D>();
    [Export] public bool ShowDebris { get; set; } = true;
    [Export(PropertyHint.Range, "0,4,0.05")] public float BurstStrength { get; set; } = 1;

    [ExportGroup("Smoke")]
    [Export] public bool ShowLargeSmoke { get; set; } = true;
    [Export(PropertyHint.Range, "0,4,0.05")] public float SmokeSizeMultiplier { get; set; } = 1;
    [Export(PropertyHint.Range, "0,0.5,0.01")] public float SmokeDelay { get; set; } = .04f;

    [ExportGroup("Small Particles")]
    [Export] public bool ShowSparks { get; set; } = true;
    /// <summary>0使用等级配置；大于0时覆盖该次效果的数量。</summary>
    [Export(PropertyHint.Range, "0,16,1")] public int SparkCount { get; set; }
    [Export] public Vector2 SparkSizeRange { get; set; } = new(.8f, 2);
    [Export(PropertyHint.Range, "0,4,0.05")] public float SparkSizeMultiplier { get; set; } = 1;
    /// <summary>0使用等级配置；大于0时覆盖寿命。</summary>
    [Export(PropertyHint.Range, "0,2,0.01")] public float SparkLifetime { get; set; }
    [Export] public Color SparkColor { get; set; } = new(1, .94f, .8f, 1);

    [ExportGroup("Impact Flash")]
    [Export] public bool ShowImpactFlash { get; set; } = true;
    [Export(PropertyHint.Range, "0.03,0.5,0.01")] public float FlashDuration { get; set; } = .1f;
    [Export(PropertyHint.Range, "0,3,0.05")] public float FlashSizeMultiplier { get; set; } = 1;
    [ExportGroup("Lifetime")]
    [Export] public bool AutoFree { get; set; } = true;

    private Rect2? _sourceWorldBounds;
    private ThrowableTier _sourceTier;
    private readonly List<GpuParticles2D> _active = new();
    private readonly HashSet<GpuParticles2D> _finished = new();
    private readonly HashSet<GpuParticles2D> _registered = new();
    private GpuParticles2D? _smoke;
    private Sprite2D? _flash;
    private Vector2 _flashScale;
    private double _elapsed;
    private double _timeout;
    private bool _smokeStarted;
    private bool _playing;

    public override bool _Set(StringName property, Variant value)
    {
        // 旧嵌入场景的DisplayCount读取兼容；不再将种类数乘以各发射器数量。
        return property == "DisplayCount";
    }

    public void ConfigureDestruction(Rect2 worldBounds)
    {
        if (worldBounds.Size.X > 0 && worldBounds.Size.Y > 0) _sourceWorldBounds = worldBounds.Abs();
    }
    public void ConfigureDestructionTier(ThrowableTier tier) => _sourceTier = tier;

    public override void _Ready()
    {
        foreach (var node in GetChildren())
            if (node is GpuParticles2D particles)
            {
                particles.Emitting = false;
                if (particles.ProcessMaterial != null)
                    particles.ProcessMaterial = (Material)particles.ProcessMaterial.Duplicate(true);
            }
        ConfigureAndPlay();
    }

    private DestroySmokeTierProfile ResolveProfile()
    {
        ResolvedTier = TierOverride != ThrowableTier.None ? TierOverride
            : _sourceTier != ThrowableTier.None ? _sourceTier : FallbackTier;
        if (ResolvedTier == ThrowableTier.Small)
            return SmallProfile ?? new DestroySmokeTierProfile { DebrisCount = 3, SmokeCount = 3,
                DebrisSpeedRange = new Vector2(420, 600), DebrisGravity = 1500, DebrisLifetime = 1,
                SmokeSpread = new Vector2(120, 90), SmokeSpeedRange = new Vector2(80, 150),
                SmokeLifetime = .35f, SmokeSpawnDuration = .02f, SmokeSizeRange = new Vector2(80, 130),
                SparkCount = 3, SparkSpread = new Vector2(70, 50), SparkSpeedRange = new Vector2(160, 240),
                SparkLifetime = .35f, FlashSize = 150 };
        if (ResolvedTier == ThrowableTier.Large)
            return LargeProfile ?? new DestroySmokeTierProfile { DebrisCount = 7, SmokeCount = 5,
                DebrisSpeedRange = new Vector2(620, 900), DebrisGravity = 1600, DebrisLifetime = 1.35f,
                SmokeSpread = new Vector2(390, 240), SmokeSpeedRange = new Vector2(140, 260),
                SmokeLifetime = .9f, SmokeSpawnDuration = .1f, SmokeSizeRange = new Vector2(150, 230),
                SparkCount = 7, SparkSpread = new Vector2(180, 120), SparkSpeedRange = new Vector2(240, 360),
                SparkLifetime = .45f, FlashSize = 300 };
        ResolvedTier = ThrowableTier.Medium;
        return MediumProfile ?? new DestroySmokeTierProfile();
    }

    private Vector2 ResolveCenter() => (AutoFitSource && _sourceWorldBounds.HasValue
        ? ToLocal(_sourceWorldBounds.Value.GetCenter()) : Vector2.Zero) + CenterOffset;

    private Vector2 ResolveSpread(Vector2 configured)
    {
        if (SizeOverride.X > 0 && SizeOverride.Y > 0) return SizeOverride;
        var size = configured.Abs();
        // 主体范围只提供横纵方向，不参与数量、尺寸和范围大小的连续计算。
        if (AutoFitSource && _sourceWorldBounds is { } bounds && bounds.Size.Y > bounds.Size.X * 1.3f)
            size = new Vector2(size.Y, size.X);
        return size;
    }

    private void ConfigureAndPlay()
    {
        _elapsed = 0; _timeout = 0;
        _active.Clear(); _finished.Clear(); SetProcess(true);
        var profile = ResolveProfile();
        var center = ResolveCenter();
        var debrisLaunchArea = ResolveSpread(profile.DebrisLaunchArea);
        var smokeSpread = ResolveSpread(profile.SmokeSpread);
        var pool = new List<GpuParticles2D>();
        foreach (var node in SelectedLitterParts)
            if (node is GpuParticles2D particles && GodotObject.IsInstanceValid(particles) && !pool.Contains(particles)) pool.Add(particles);
        var counts = new int[pool.Count];
        int debrisTotal = ShowDebris ? Mathf.Max(0, profile.DebrisCount) : 0;
        if (pool.Count > 0)
            for (int i = 0; i < debrisTotal; i++) counts[(int)(GD.Randi() % (uint)pool.Count)]++;
        for (int i = 0; i < pool.Count; i++)
        {
            var p = pool[i];
            var material = Prepare(p, center, debrisLaunchArea, counts[i], profile.DebrisLifetime);
            if (material != null)
            {
                // LocalCoords=false 时初速度仍经过发射器变换，先抵消原Scale=10。
                // 保留碎片视觉大小，同时让初速度以世界像素/秒配置。
                var localUp = p.GlobalTransform.BasisXformInv(Vector2.Up).Normalized();
                float velocityScale = Mathf.Max(p.GlobalTransform.BasisXform(localUp).Length(), .001f);
                material.Direction = new Vector3(localUp.X, localUp.Y, 0);
                material.Spread = Mathf.Clamp(profile.DebrisSpreadAngle, 0, 85);
                float minSpeed = Mathf.Max(0, Mathf.Min(profile.DebrisSpeedRange.X, profile.DebrisSpeedRange.Y));
                float maxSpeed = Mathf.Max(minSpeed, Mathf.Max(profile.DebrisSpeedRange.X, profile.DebrisSpeedRange.Y));
                material.InitialVelocityMin = minSpeed * BurstStrength / velocityScale;
                material.InitialVelocityMax = maxSpeed * BurstStrength / velocityScale;
                material.Gravity = new Vector3(0, Mathf.Max(1, profile.DebrisGravity), 0);
                material.DampingMin = 0; material.DampingMax = 0;
                // 不覆写节点Scale、ScaleMin/Max、ScaleCurve及随机旋转。
            }
        }

        _smoke = GetNodeOrNull<GpuParticles2D>("LargeSmoke");
        if (_smoke != null)
        {
            _smoke.Scale = Vector2.One;
            var material = Prepare(_smoke, center, smokeSpread, ShowLargeSmoke ? profile.SmokeCount : 0, profile.SmokeLifetime);
            if (material != null)
            {
                float width = Mathf.Max(_smoke.Texture?.GetWidth() ?? 1, 1);
                material.ScaleMin = profile.SmokeSizeRange.X * SmokeSizeMultiplier / width;
                material.ScaleMax = profile.SmokeSizeRange.Y * SmokeSizeMultiplier / width;
                // 用径向速度保证每团烟都向外散开，不因随机方向又挤回中心。
                material.InitialVelocityMin = 0; material.InitialVelocityMax = 0;
                material.RadialVelocityMin = Mathf.Max(0, profile.SmokeSpeedRange.X) * BurstStrength;
                material.RadialVelocityMax = Mathf.Max(material.RadialVelocityMin, profile.SmokeSpeedRange.Y * BurstStrength);
                material.Gravity = new Vector3(0, -35, 0);
                material.DampingMin = 20; material.DampingMax = 35;
                _smoke.Explosiveness = (float)Math.Clamp(1 - profile.SmokeSpawnDuration / _smoke.Lifetime, 0, 1);
            }
        }
        var sparks = GetNodeOrNull<GpuParticles2D>("Sparks");
        if (sparks != null)
        {
            int sparkCount = SparkCount > 0 ? SparkCount : profile.SparkCount;
            float sparkLifetime = SparkLifetime > 0 ? SparkLifetime : profile.SparkLifetime;
            var material = Prepare(sparks, center, ResolveSpread(profile.SparkSpread), ShowSparks ? sparkCount : 0, sparkLifetime);
            if (material != null)
            {
                material.ScaleMin = Mathf.Max(0, Mathf.Min(SparkSizeRange.X, SparkSizeRange.Y)) * SparkSizeMultiplier;
                material.ScaleMax = Mathf.Max(material.ScaleMin, Mathf.Max(SparkSizeRange.X, SparkSizeRange.Y) * SparkSizeMultiplier);
                // 初速度受发射器Scale放大；径向速度直接在世界空间计算，并仍能沿速度对齐条状贴图。
                material.InitialVelocityMin = 0; material.InitialVelocityMax = 0;
                material.RadialVelocityMin = Mathf.Max(0, profile.SparkSpeedRange.X) * BurstStrength;
                material.RadialVelocityMax = Mathf.Max(material.RadialVelocityMin, profile.SparkSpeedRange.Y * BurstStrength);
                material.Gravity = Vector3.Zero;
                material.DampingMin = 0; material.DampingMax = 0;
                material.Color = SparkColor;
            }
        }
        _flash = GetNodeOrNull<Sprite2D>("ImpactFlash");
        if (_flash?.Texture != null)
        {
            _flash.Position = center;
            _flashScale = Vector2.One * (profile.FlashSize * FlashSizeMultiplier / Mathf.Max(_flash.Texture.GetWidth(), 1));
            _flash.Scale = _flashScale * .65f; _flash.Rotation = (float)GD.RandRange(-.25, .25);
            _flash.Visible = ShowImpactFlash && FlashSizeMultiplier > 0;
        }
        _timeout = Mathf.Max(.1f, FlashDuration);
        foreach (var p in _active)
        {
            if (_registered.Add(p)) p.Finished += () => _finished.Add(p);
            double delay = p == _smoke ? Mathf.Max(0, SmokeDelay) : 0;
            double spawnDuration = p == _smoke ? Mathf.Max(0, profile.SmokeSpawnDuration) : 0;
            _timeout = Math.Max(_timeout, delay + spawnDuration + p.Lifetime / Mathf.Max(.01f, p.SpeedScale) + .2);
            if (p != _smoke || SmokeDelay <= 0) { p.Emitting = true; p.Restart(); }
        }
        _smokeStarted = SmokeDelay <= 0; _playing = true;
    }

    public void ReRandomizeDisplay()
    {
        if (IsNodeReady()) ConfigureAndPlay();
    }

    private ParticleProcessMaterial? Prepare(GpuParticles2D p, Vector2 center, Vector2 spread, int amount, float lifetime)
    {
        p.Emitting = false; p.Visible = amount > 0; p.Position = center;
        p.OneShot = true; p.Explosiveness = 1; p.Preprocess = 0;
        p.Lifetime = Mathf.Max(.05f, lifetime); p.Amount = Mathf.Max(1, amount); p.LocalCoords = false;
        var localSpread = spread / new Vector2(Mathf.Max(Mathf.Abs(p.Scale.X), .001f), Mathf.Max(Mathf.Abs(p.Scale.Y), .001f));
        p.VisibilityRect = new Rect2(-localSpread * .5f, localSpread).Grow(600);
        if (amount <= 0) return null;
        _active.Add(p);
        if (p.ProcessMaterial is not ParticleProcessMaterial material) return null;
        material.EmissionShape = ParticleProcessMaterial.EmissionShapeEnum.Box;
        material.EmissionBoxExtents = new Vector3(localSpread.X * .5f, localSpread.Y * .5f, 0);
        return material;
    }

    public override void _Process(double delta)
    {
        if (!_playing) return;
        _elapsed += delta;
        if (!_smokeStarted && _elapsed >= SmokeDelay)
        {
            _smokeStarted = true;
            if (_smoke != null && _active.Contains(_smoke)) { _smoke.Emitting = true; _smoke.Restart(); }
        }
        if (_flash != null && _flash.Visible)
        {
            float t = Mathf.Clamp((float)_elapsed / Mathf.Max(.01f, FlashDuration), 0, 1);
            _flash.Scale = _flashScale * Mathf.Lerp(.65f, 1.12f, t);
            _flash.Modulate = new Color(1, 1, 1, (1 - t) * .85f);
            if (t >= 1) _flash.Visible = false;
        }
        if (_elapsed < FlashDuration) return;
        bool done = _finished.Count == _active.Count && (_smokeStarted || !_active.Contains(_smoke!));
        if (!done && _elapsed < _timeout) return;
        _playing = false;
        if (AutoFree) QueueFree(); else SetProcess(false);
    }
}
