using Godot;
using System.Linq;

namespace Kuros.Effects;

/// <summary>在局部坐标中环绕的星星。由持有者控制显示时机和挂点。</summary>
[GlobalClass]
public partial class StunStars : StunVisualEffect
{
    [Export] public Vector2 OrbitRadius { get; set; } = new(215, 48);
    [Export(PropertyHint.Range, "0.1,5,0.05")] public float OrbitSeconds { get; set; } = 1.1f;

    private Sprite2D[] _stars = System.Array.Empty<Sprite2D>();
    private float _phase;

    public override void _Ready()
    {
        _stars = GetChildren().OfType<Sprite2D>().ToArray();
        Stop();
    }

    public override void _ExitTree() => Stop();

    public override void Play()
    {
        _phase = 0;
        UpdateOrbit();
        Show();
        SetPhysicsProcess(true);
    }

    public override void Stop()
    {
        SetPhysicsProcess(false);
        Hide();
    }

    public override void _PhysicsProcess(double delta)
    {
        _phase += (float)delta * Mathf.Tau / Mathf.Max(.1f, OrbitSeconds);
        UpdateOrbit();
    }

    private void UpdateOrbit()
    {
        for (int i = 0; i < _stars.Length; i++)
            _stars[i].Position = OrbitRadius * Vector2.FromAngle(_phase + i * Mathf.Tau / _stars.Length);
    }
}
