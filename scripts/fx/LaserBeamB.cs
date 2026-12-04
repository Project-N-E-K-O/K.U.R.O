using Godot;

namespace Kuros.Fx;

/// <summary>继承 Beam A 的完整攻击流程，通过 Shader 绘制主束、螺旋与光点。</summary>
[Tool]
public partial class LaserBeamB : LaserBeamA
{
    [ExportGroup("Appearance")]
    [Export(PropertyHint.Range, "1,100,1,or_greater")] public float CoilWidth { get; set; } = 6f;
    [Export] public Vector2 SpotSize { get; set; } = new(128f, 114f);

    [ExportGroup("Helix")]
    [Export(PropertyHint.Range, "-12,12,0.1")] public float CoilRotationsPerSecond { get; set; } = 6f;
    [Export(PropertyHint.Range, "20,600,1")] public float CoilPitch { get; set; } = 142f;
    [Export(PropertyHint.Range, "0,500,1,or_greater")] public float CoilRadius { get; set; } = 26f;

    private ColorRect[] _layers = null!;
    private ShaderMaterial[] _materials = null!;
    private ColorRect? _spot;
    private ShaderMaterial _spotMaterial = null!;
    private float _widthFactor;
    private (float BeamWidth, float CoilWidth, Vector2 SpotSize, float Radius, float Pitch, float Speed)? _appliedAppearance;

    protected override bool HasSpotlight => _spot != null && IsInstanceValid(_spot);

    public override void _Ready()
    {
        if (Engine.IsEditorHint())
        {
            _visual = GetNodeOrNull<Node2D>(VisualPath);
            InitializeVisuals();
            return;
        }
        base._Ready();
    }

    protected override bool InitializeVisuals()
    {
        _layers = [
            _visual!.GetNode<ColorRect>("CoilBack"),
            _visual.GetNode<ColorRect>("Beam"),
            _visual.GetNode<ColorRect>("CoilFront")
        ];
        _materials = System.Array.ConvertAll(_layers, layer => (ShaderMaterial)layer.Material);
        _spot = _visual.GetNode<ColorRect>("Spot");
        _spotMaterial = (ShaderMaterial)_spot.Material;
        foreach (var material in _materials) material.SetShaderParameter("fade", 1f);
        ApplyAppearance();
        SetBeamVisualLength(0f);
        return true;
    }

    public override void _Process(double delta)
    {
        ApplyAppearance();
        if (Engine.IsEditorHint())
        {
            _currentLength = Mathf.Max(MaxLength, 1f);
            UpdateBeamAppearance(1f);
            SetBeamFade(1f);
            UpdateSpotlightAppearance(1f, false);
            SetVisualAge(-1f);
            return;
        }

        base._Process(delta);
        SetVisualAge(_elapsed);
    }

    private void ApplyAppearance()
    {
        var appearance = (BeamWidth, CoilWidth, SpotSize, CoilRadius, CoilPitch, CoilRotationsPerSecond);
        if (_appliedAppearance == appearance) return;
        _appliedAppearance = appearance;

        float beamWidth = Mathf.Max(BeamWidth, 1f);
        float coilWidth = Mathf.Max(CoilWidth, 1f);
        float radius = Mathf.Max(CoilRadius, 0f);
        float pitch = Mathf.Max(CoilPitch, 1f);
        float slope = Mathf.Tau * radius / pitch;
        float halfHeight = Mathf.Max(beamWidth * 3.7f, radius + coilWidth * 5.2f * Mathf.Sqrt(1f + slope * slope));
        for (int i = 0; i < _layers.Length; i++)
        {
            var layer = _layers[i];
            layer.Position = new Vector2(0f, -halfHeight);
            layer.Size = new Vector2(layer.Size.X, halfHeight * 2f);
            var material = _materials[i];
            material.SetShaderParameter("beam_size", layer.Size);
            material.SetShaderParameter("coil_speed", CoilRotationsPerSecond);
            material.SetShaderParameter("coil_pitch", pitch);
        }
        if (HasSpotlight)
        {
            _spot!.Size = new Vector2(Mathf.Max(SpotSize.X, 1f), Mathf.Max(SpotSize.Y, 1f));
            _spot.Position = -_spot.Size * 0.5f;
            _spot.PivotOffset = _spot.Size * 0.5f;
        }
    }

    protected override void UpdateBeamAppearance(float widthFactor)
    {
        _widthFactor = widthFactor;
        foreach (var material in _materials)
        {
            material.SetShaderParameter("core_width", Mathf.Max(BeamWidth, 1f) * widthFactor);
            material.SetShaderParameter("coil_width", Mathf.Max(CoilWidth, 1f) * widthFactor);
            material.SetShaderParameter("coil_radius", Mathf.Max(CoilRadius, 0f) * widthFactor);
        }
        SetBeamVisualLength(_currentLength);
    }

    protected override void SetBeamVisualLength(float length)
    {
        for (int i = 0; i < _layers.Length; i++)
        {
            var layer = _layers[i];
            layer.Visible = length > 0f && _widthFactor > 0f;
            layer.Size = new Vector2(length, layer.Size.Y);
            _materials[i].SetShaderParameter("beam_size", layer.Size);
        }
    }

    protected override void SetBeamFade(float alpha)
    {
        foreach (var material in _materials) material.SetShaderParameter("fade", alpha);
    }

    protected override void UpdateSpotlightAppearance(float alpha, bool finished)
    {
        _spotMaterial.SetShaderParameter("fade", alpha);
        if (!finished || !HasSpotlight) return;
        _spot!.QueueFree();
        _spot = null;
    }

    private void SetVisualAge(float age)
    {
        foreach (var material in _materials) material.SetShaderParameter("age", age);
        _spotMaterial.SetShaderParameter("age", age);
    }
}
