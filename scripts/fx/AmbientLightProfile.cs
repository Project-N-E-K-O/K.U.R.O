using Godot;

namespace Kuros.Fx;

/// <summary>楼层共用的环境光参数。每个房间独立持有暗幕材质和光图。</summary>
[Tool, GlobalClass]
public partial class AmbientLightProfile : Resource
{
    [Export] public Color DarkColor { get; set; } = new(.038f, .056f, .161f, .54f);
    /// <summary>静态光图每个像素覆盖的场景单位数。</summary>
    [Export(PropertyHint.Range, "4,64,1")] public int TexelSize { get; set; } = 14;
    [Export] public int CoverZIndex { get; set; } = 3;
}
