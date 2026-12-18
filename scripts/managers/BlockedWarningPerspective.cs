using Godot;

namespace Kuros.Managers;

/// <summary>空气墙阻挡警告的伪 3D 透视参数（pseudo_3d_card.gdshader：fov + 绕 Y/X 旋转）。</summary>
[GlobalClass]
public partial class BlockedWarningPerspective : Resource
{
    [Export(PropertyHint.Range, "1,179,1")] public float Fov { get; set; } = 10f;
    [Export(PropertyHint.Range, "-360,360,1")] public float RotYDegrees { get; set; }
    [Export(PropertyHint.Range, "-360,360,1")] public float RotXDegrees { get; set; }
    [Export(PropertyHint.Range, "0,1,0.01")] public float Inset { get; set; }
    [Export] public bool CullBackface { get; set; }
}
