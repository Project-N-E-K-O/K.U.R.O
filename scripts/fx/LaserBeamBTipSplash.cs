using Godot;

namespace Kuros.Fx;

/// <summary>A/B 共用的 Liquid 末端溅射，跟随实际视觉长度，从指定渲染节点读取配色。</summary>
[Tool]
public partial class LaserBeamBTipSplash : Node2D
{
    [Export(PropertyHint.Range, "0.1,5,0.05")] public float SplashScale { get; set; } = 1f;
    /// <summary>相对溅射根节点的颜色来源。支持 Shader 的 core_color/coil_color 或 Sprite 的调制色。</summary>
    [Export] public NodePath CoreColorPath { get; set; } = new("../Beam");
    [Export] public NodePath AccentColorPath { get; set; } = new("../CoilFront");

    private LaserBeamVisualBase? _beam;
    private GpuParticles2D _liquid = null!;
    private GpuParticles2D _sparks = null!;
    private ShaderMaterial? _coreMaterial;
    private ShaderMaterial? _accentMaterial;
    private CanvasItem? _coreSource;
    private CanvasItem? _accentSource;
    private Gradient _liquidColors = null!;
    private Gradient _sparkColors = null!;
    private (Color Core, Color Coil)? _palette;

    public override void _Ready()
    {
        for (Node? ancestor = GetParent(); ancestor != null; ancestor = ancestor.GetParent())
            if (ancestor is LaserBeamVisualBase beam) { _beam = beam; break; }
        _liquid = GetNode<GpuParticles2D>("Liquid");
        _sparks = GetNode<GpuParticles2D>("Sparks");
        _liquidColors = CopyParticleMaterial(_liquid);
        _sparkColors = CopyParticleMaterial(_sparks);
        if (_beam != null)
            ProcessPriority = _beam.ProcessPriority + 2;
        _coreSource = CoreColorPath.IsEmpty ? null : GetNodeOrNull<CanvasItem>(CoreColorPath);
        _accentSource = AccentColorPath.IsEmpty ? null : GetNodeOrNull<CanvasItem>(AccentColorPath);
        _coreMaterial = FindColorMaterial(_coreSource, "core_color");
        _accentMaterial = FindColorMaterial(_accentSource, "coil_color");
        UpdateSplash();
    }

    public override void _Process(double delta) => UpdateSplash();

    private void UpdateSplash()
    {
        UpdatePalette();
        float strength = 1f;
        if (_beam != null && GodotObject.IsInstanceValid(_beam))
        {
            // 位于 Visual 的局部空间，天然包含抬高偏移、左右朝向与瞄准倾角。
            Position = new Vector2(Mathf.Max(_beam.CurrentLength, 0f), 0f);
            if (!Engine.IsEditorHint())
            {
                float phase = _beam.BeamPhaseElapsed;
                float fadeStart = _beam.GrowDuration + _beam.BeamDuration;
                if (phase < 0f || _beam.CurrentLength <= 0f || _beam.IsQueuedForDeletion()) strength = 0f;
                else
                {
                    if (_beam.WidthFollowsGrow && _beam.GrowDuration > 0f)
                        strength = Mathf.Clamp(phase / _beam.GrowDuration, 0f, 1f);
                    if (phase >= fadeStart)
                        strength *= _beam.FadeDuration > 0f
                            ? 1f - Mathf.Clamp((phase - fadeStart) / _beam.FadeDuration, 0f, 1f)
                            : 0f;
                }
            }
        }

        Scale = Vector2.One * Mathf.Max(SplashScale, 0.1f);
        Modulate = new Color(1f, 1f, 1f, strength);
        SetEmission(_liquid, strength);
        SetEmission(_sparks, strength);
    }

    private void UpdatePalette()
    {
        if (_coreSource == null || _accentSource == null) return;
        var core = ReadColor(_coreSource, _coreMaterial, "core_color");
        var coil = ReadColor(_accentSource, _accentMaterial, "coil_color");
        if (_palette == (core, coil)) return;
        _palette = (core, coil);
        var hot = core.Lerp(new Color(1f, 0.98f, 0.86f), 0.85f);
        _liquidColors.SetColor(0, hot);
        _liquidColors.SetColor(1, new Color(core.R, core.G, core.B, 0.85f));
        _liquidColors.SetColor(2, new Color(coil.R, coil.G, coil.B, 0f));
        _sparkColors.SetColor(0, hot);
        _sparkColors.SetColor(1, core.Lerp(coil, 0.4f));
        _sparkColors.SetColor(2, new Color(coil.R, coil.G, coil.B, 0f));
    }

    private static ShaderMaterial? FindColorMaterial(CanvasItem? source, string parameter)
    {
        if (source?.Material is not ShaderMaterial material || material.Shader == null) return null;
        foreach (var uniform in material.Shader.GetShaderUniformList())
            if (uniform.AsGodotDictionary()["name"].AsString() == parameter)
                return material;
        return null;
    }

    private static Color ReadColor(CanvasItem source, ShaderMaterial? material, string parameter)
    {
        var color = (material?.GetShaderParameter(parameter).AsColor() ?? Colors.White)
            * source.Modulate * source.SelfModulate;
        // HDR 光晕保留色相，避免把强度倍率重复灌入每一颗粒子。
        float peak = Mathf.Max(1f, Mathf.Max(color.R, Mathf.Max(color.G, color.B)));
        return new Color(color.R / peak, color.G / peak, color.B / peak, Mathf.Clamp(color.A, 0f, 1f));
    }

    private static Gradient CopyParticleMaterial(GpuParticles2D particles)
    {
        var material = (ParticleProcessMaterial)particles.ProcessMaterial.Duplicate(true);
        particles.ProcessMaterial = material;
        return ((GradientTexture1D)material.ColorRamp).Gradient;
    }

    private static void SetEmission(GpuParticles2D particles, float strength)
    {
        particles.AmountRatio = Mathf.Clamp(strength, 0f, 1f);
        bool emitting = strength > 0.001f;
        if (particles.Emitting == emitting) return;
        particles.Emitting = emitting;
        if (emitting) particles.Restart();
    }
}
