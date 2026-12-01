using System.Collections.Generic;
using Godot;

namespace Kuros.Fx;

/// <summary>纯视觉。保存世界坐标轨迹，沿轨迹绘制主光、前后螺旋与逐点渐隐拖尾。</summary>
[Tool]
public partial class EnemyBulletBVisual : Node2D
{
    [ExportGroup("Trail")]
    [Export(PropertyHint.Range, "0.02,2,0.01")] public float TrailDuration { get; set; } = 0.16f;
    [Export(PropertyHint.Range, "4,256,1")] public int MaxTrailPoints { get; set; } = 64;
    /// <summary>拖尾绘制区域的最小宽度，实际范围还会自动包住主束、螺旋及光晕。</summary>
    [Export(PropertyHint.Range, "1,1000,1,or_greater")] public float TrailWidth { get; set; } = 80f;

    [ExportGroup("Appearance")]
    [Export(PropertyHint.Range, "1,500,1,or_greater")] public float BeamWidth { get; set; } = 18f;
    [Export(PropertyHint.Range, "1,100,1,or_greater")] public float CoilWidth { get; set; } = 4f;
    [Export] public Vector2 SpotSize { get; set; } = new(100f, 90f);
    [Export] public Color CoreColor { get; set; } = new(1f, 0.392f, 0.259f, 1f);
    [Export] public Color CoilColor { get; set; } = new(0.761f, 0.475f, 0.220f, 1f);

    [ExportGroup("Helix")]
    [Export(PropertyHint.Range, "-12,12,0.1")] public float CoilRotationsPerSecond { get; set; } = 6f;
    [Export(PropertyHint.Range, "20,600,1")] public float CoilPitch { get; set; } = 110f;
    [Export(PropertyHint.Range, "0,500,1,or_greater")] public float CoilRadius { get; set; } = 18f;

    private readonly List<(Vector2 Position, float Time)> _history = new();
    private Line2D[] _lines = null!;
    private ShaderMaterial[] _materials = null!;
    private ColorRect _spot = null!;
    private ShaderMaterial _spotMaterial = null!;
    private Gradient _gradient = null!;
    private float _time;
    private float _visualAge;
    private float _renderWidth;
    private (float BeamWidth, float CoilWidth, Vector2 SpotSize, float TrailWidth, Color CoreColor,
        Color CoilColor, float Radius, float Pitch, float Speed)? _appliedAppearance;

    public override void _Ready()
    {
        _lines = [
            GetNode<Line2D>("Trail/CoilBack"),
            GetNode<Line2D>("Trail/Beam"),
            GetNode<Line2D>("Trail/CoilFront")
        ];
        _materials = System.Array.ConvertAll(_lines, line => (ShaderMaterial)line.Material);
        _spot = GetNode<ColorRect>("Spot");
        _spotMaterial = (ShaderMaterial)_spot.Material;
        ApplyAppearance();
        if (Engine.IsEditorHint()) return;

        _gradient = new Gradient();
        foreach (var line in _lines)
        {
            line.Gradient = _gradient;
            line.ClearPoints();
        }
    }

    private void ApplyAppearance()
    {
        var appearance = (BeamWidth, CoilWidth, SpotSize, TrailWidth, CoreColor, CoilColor,
            CoilRadius, CoilPitch, CoilRotationsPerSecond);
        if (_appliedAppearance == appearance) return;
        _appliedAppearance = appearance;

        float beamWidth = Mathf.Max(BeamWidth, 1f);
        float coilWidth = Mathf.Max(CoilWidth, 1f);
        float radius = Mathf.Max(CoilRadius, 0f);
        float pitch = Mathf.Max(CoilPitch, 1f);
        float slope = Mathf.Tau * radius / pitch;
        float halfWidth = Mathf.Max(beamWidth * 3.7f, radius + coilWidth * 5.2f * Mathf.Sqrt(1f + slope * slope));
        _renderWidth = Mathf.Max(TrailWidth, halfWidth * 2f);
        foreach (var line in _lines) line.Width = _renderWidth;
        foreach (var material in _materials)
        {
            material.SetShaderParameter("core_width", beamWidth);
            material.SetShaderParameter("coil_width", coilWidth);
            material.SetShaderParameter("core_color", CoreColor);
            material.SetShaderParameter("coil_color", CoilColor);
            material.SetShaderParameter("coil_speed", CoilRotationsPerSecond);
            material.SetShaderParameter("coil_pitch", pitch);
            material.SetShaderParameter("coil_radius", radius);
        }
        _spotMaterial.SetShaderParameter("core_color", CoreColor);
        _spot.Size = new Vector2(Mathf.Max(SpotSize.X, 1f), Mathf.Max(SpotSize.Y, 1f));
        _spot.Position = -_spot.Size * 0.5f;
        _spot.PivotOffset = _spot.Size * 0.5f;
    }

    internal void Begin()
    {
        _history.Add((GlobalPosition, _time));
        Show();
    }

    internal void SetDirection(Vector2 direction) => _spot.Rotation = direction.Angle();

    internal void StopEmitting() => _spot.Hide();

    internal void Advance(float delta, bool emitting)
    {
        _time += delta;
        if (emitting) _history.Add((GlobalPosition, _time));
        while (_history.Count > 0 &&
               (_time - _history[0].Time >= Mathf.Max(TrailDuration, 0.01f) ||
                _history.Count > Mathf.Max(MaxTrailPoints, 4)))
            _history.RemoveAt(0);
    }

    public override void _Process(double delta)
    {
        ApplyAppearance();
        if (Engine.IsEditorHint())
        {
            float length = 0f;
            var points = _lines[0].Points;
            for (int i = 1; i < points.Length; i++)
                length += points[i].DistanceTo(points[i - 1]);
            foreach (var material in _materials)
            {
                material.SetShaderParameter("age", -1f);
                material.SetShaderParameter("beam_size", new Vector2(Mathf.Max(length, 1f), _renderWidth));
            }
            _spotMaterial.SetShaderParameter("age", -1f);
            return;
        }
        _visualAge += (float)delta;
        foreach (var material in _materials)
            material.SetShaderParameter("age", _visualAge);
        _spotMaterial.SetShaderParameter("age", _visualAge);
        DrawTrail();
    }

    private void DrawTrail()
    {
        int count = _history.Count;
        if (count < 2)
        {
            foreach (var line in _lines) line.ClearPoints();
            return;
        }

        var points = new Vector2[count];
        var colors = new Color[count];
        var offsets = new float[count];
        float length = 0f;
        for (int i = 0; i < count; i++)
        {
            points[i] = _lines[0].ToLocal(_history[i].Position);
            if (i > 0) length += points[i].DistanceTo(points[i - 1]);
            offsets[i] = length;
            float alpha = Mathf.Clamp(1f - (_time - _history[i].Time) / Mathf.Max(TrailDuration, 0.01f), 0f, 1f);
            colors[i] = new Color(1f, 1f, 1f, alpha);
        }
        for (int i = 0; i < count; i++)
            offsets[i] = length > 0f ? offsets[i] / length : i / (float)(count - 1);

        _gradient.Offsets = offsets;
        _gradient.Colors = colors;
        foreach (var line in _lines) line.Points = points;
        foreach (var material in _materials)
            material.SetShaderParameter("beam_size", new Vector2(Mathf.Max(length, 1f), _renderWidth));
    }
}
