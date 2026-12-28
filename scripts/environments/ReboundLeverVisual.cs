using Godot;
using Kuros.Utils;

namespace Kuros.Environments;

/// <summary>底座与杆身共用轴心，杆身从原画角度按剩余时间转动。</summary>
[Tool]
public partial class ReboundLeverVisual : Node2D
{
    [Export] public Sprite2D? Arm { get; set; }
    [Export] public Sprite2D? Base { get; set; }
    [Export] public ProximityOutlineHighlight? OutlineEffect { get; set; }
    [Export(PropertyHint.Range, "-180,180,1")] public float TravelDegrees { get; set; }
    private bool _active;
    private float _restDegrees;

    public override void _EnterTree()
    {
        if (!Engine.IsEditorHint() && GetParent() is ReboundLever lever) lever.Pressed += OnPressed;
    }

    public override void _ExitTree()
    {
        if (GetParent() is ReboundLever lever) lever.Pressed -= OnPressed;
    }

    // 激活回调返回前更新把头上的操作点，不能等到下一次渲染帧。
    private void OnPressed() => RotateArm(1);

    private void RotateArm(float fraction)
    {
        if (Arm != null) Arm.RotationDegrees = _restDegrees + TravelDegrees * fraction;
    }

    public override void _Ready()
    {
        SetProcess(!Engine.IsEditorHint());
        _restDegrees = Arm?.RotationDegrees ?? 0;
    }

    public override void _Process(double delta)
    {
        if (GetParent() is not ReboundLever lever) return;
        RotateArm(lever.Fraction);
        OutlineEffect?.SetFeedbackEnabled(lever.IsEnabled);
        if (_active == lever.WindowOpen) return;
        _active = lever.WindowOpen;
        if (Base?.Material is ShaderMaterial state)
            state.SetShaderParameter("active_window", _active);
    }
}
