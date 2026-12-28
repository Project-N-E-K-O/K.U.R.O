using Godot;

namespace Kuros.Fx;

public partial class BoomInkTrace : FadeInOutDestroy
{
    [Export] public Texture2D? AlternateMask { get; set; }

    public override void _Ready()
    {
        if (AlternateMask != null && GD.Randf() < 0.5f) Texture = AlternateMask;
        // 透视材质用 UV 扩展顶点，只在投影后镜像采样，保持焦痕轮廓比例。
        bool mirror = GD.Randf() < 0.5f;
        if (Material is ShaderMaterial material && material.GetShaderParameter("use_front").VariantType == Variant.Type.Bool)
        {
            FlipH = false;
            material.SetShaderParameter("use_front", !mirror);
        }
        else
        {
            FlipH = mirror;
        }
        base._Ready();
    }
}
