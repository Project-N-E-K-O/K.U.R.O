using Godot;

namespace Kuros.Fx;

/// <summary>Beam B 的纯视觉蓄力：跟随生成挂点，生命周期由攻击阶段绑定控制。</summary>
[Tool]
public partial class LaserBeamBWarming : FollowAndDestroy
{
    [ExportCategory("Charge")]
    /// <summary>读取该光束场景的 Beam、Spot 材质配色，不将光束实例加入场景树。</summary>
    [Export] public PackedScene? BeamScene { get; set; }
    [Export(PropertyHint.Range, "0.05,10,0.05")] public float ChargeDuration { get; set; } = 1f;
    [Export] public Vector2 SpotSize { get; set; } = new(250f, 250f);

    private ColorRect _glow = null!;
    private ColorRect _spot = null!;
    private ShaderMaterial _glowMaterial = null!;
    private ShaderMaterial _spotMaterial = null!;
    private float _elapsed;

    public override void _Ready()
    {
        if (!Engine.IsEditorHint()) base._Ready();
        _glow = GetNode<ColorRect>("SpotGlow");
        _spot = GetNode<ColorRect>("Spotlight");
        _glowMaterial = CopyMaterial(_glow);
        _spotMaterial = CopyMaterial(_spot);
        ReadBeamPalette();
        UpdateAppearance(0f);
    }

    public override void _Process(double delta)
    {
        if (!Engine.IsEditorHint())
        {
            base._Process(delta);
            if (IsQueuedForDeletion()) return;
        }

        _elapsed += (float)delta * ActionRate;
        float duration = Mathf.Max(ChargeDuration, 0.05f);
        // 编辑器循环展示蓄力；实战充满后持续脉动，直至 Warmup 结束或攻击被打断。
        float time = Engine.IsEditorHint() ? _elapsed % (duration + 0.45f) : _elapsed;
        UpdateAppearance(Mathf.Clamp(time / duration, 0f, 1f));
    }

    private void UpdateAppearance(float progress)
    {
        SetCenteredSize(_glow, SpotSize * Mathf.Lerp(0.65f, 1.5f, progress));
        SetCenteredSize(_spot, SpotSize * Mathf.Lerp(0.22f, 0.95f, progress));
        _glowMaterial.SetShaderParameter("age", _elapsed);
        _glowMaterial.SetShaderParameter("fade", Mathf.Lerp(0.18f, 0.65f, progress));
        _spotMaterial.SetShaderParameter("age", _elapsed);
        _spotMaterial.SetShaderParameter("fade", Mathf.Lerp(0.3f, 1f, progress));
    }

    private void ReadBeamPalette()
    {
        if (BeamScene == null) return;
        var beam = BeamScene.Instantiate();
        try
        {
            var visualPath = (beam as LaserBeamVisualBase)?.VisualPath ?? new NodePath("Visual");
            var visual = beam.GetNodeOrNull<Node2D>(visualPath);
            if (visual?.GetNodeOrNull<ColorRect>("Beam")?.Material is ShaderMaterial core)
                _glowMaterial.SetShaderParameter("core_color", core.GetShaderParameter("core_color"));
            if (visual?.GetNodeOrNull<ColorRect>("Spot")?.Material is ShaderMaterial spot)
                _spotMaterial.SetShaderParameter("core_color", spot.GetShaderParameter("core_color"));
        }
        finally { beam.Free(); }
    }

    private static ShaderMaterial CopyMaterial(ColorRect rect)
    {
        var copy = (ShaderMaterial)rect.Material.Duplicate();
        rect.Material = copy;
        return copy;
    }

    private static void SetCenteredSize(ColorRect rect, Vector2 size)
    {
        rect.Size = new Vector2(Mathf.Max(size.X, 1f), Mathf.Max(size.Y, 1f));
        rect.Position = -rect.Size * 0.5f;
    }
}
