using Godot;

namespace Kuros.Fx;

/// <summary>单档碰撞表现相对于场景基础值的倍率。各次碰撞只读取，互不改写。</summary>
[GlobalClass]
public partial class ThrowContactTierProfile : Resource
{
    /// <summary>缩放光芯、放射笔触、碎屑及喷射范围。椭圆亮边的尺寸单独控制。</summary>
    [Export(PropertyHint.Range, "0.05,4,0.05")] public float SizeScale { get; set; } = 1f;
    /// <summary>沿碰撞表面延伸的长半径倍率，短半径保持不变。</summary>
    [Export(PropertyHint.Range, "0,4,0.05")] public float RimMajorRadiusScale { get; set; } = 1f;
    [Export(PropertyHint.Range, "0,4,0.05")] public float RimWidthScale { get; set; } = 1f;
    [Export(PropertyHint.Range, "0,4,0.05")] public float RayCountScale { get; set; } = 1f;
    [Export(PropertyHint.Range, "0,4,0.05")] public float ParticleCountScale { get; set; } = 1f;
    /// <summary>同时调整打击闪光和碎屑寿命。</summary>
    [Export(PropertyHint.Range, "0.05,4,0.05")] public float DurationScale { get; set; } = 1f;
}
