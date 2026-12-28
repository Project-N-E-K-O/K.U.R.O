using Godot;

namespace Kuros.Environments;

/// <summary>只判定方位。实际可达距离由宝箱或同伴交互点提供。</summary>
[Tool, GlobalClass]
public partial class RotorRearSector : Node2D
{
    private float _halfAngle = 40;
    [Export(PropertyHint.Range, "5,90,1")]
    public float HalfAngle
    {
        get => _halfAngle;
        set { _halfAngle = Mathf.Clamp(value, 5, 90); QueueRedraw(); }
    }

    public bool Contains(Vector2 worldPoint)
    {
        var offset = ToLocal(worldPoint);
        return !offset.IsZeroApprox() && Mathf.Abs(offset.Angle()) <= Mathf.DegToRad(HalfAngle);
    }

    private float _previewRadius;

    internal void SetPreviewRadius(float radius)
    {
        _previewRadius = radius;
        QueueRedraw();
    }

    public override void _Draw()
    {
        if (!Engine.IsEditorHint()) return;
        float angle = Mathf.DegToRad(HalfAngle);
        var color = new Color("52deffaa");
        DrawLine(Vector2.Zero, Vector2.FromAngle(-angle) * _previewRadius, color, 5);
        DrawLine(Vector2.Zero, Vector2.FromAngle(angle) * _previewRadius, color, 5);
    }
}
