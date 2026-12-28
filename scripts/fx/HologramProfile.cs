using Godot;

namespace Kuros.Fx;

/// <summary>共用的全息着色和时间参数。动态着色器参数由各实例的合成材质维护。</summary>
[GlobalClass]
public partial class HologramProfile : Resource
{
    [Export] public ShaderMaterial Surface { get; set; } = null!;
    [Export] public ShaderMaterial Composite { get; set; } = null!;
    // 仅在新实例的骨架尚未提供有效轮廓时使用。
    [Export] public Rect2 FallbackScanBounds { get; set; } = new(-470, -1350, 940, 1405);
    [Export(PropertyHint.Range, "0,2,0.01")] public float RevealSeconds { get; set; } = .3f;
    [Export(PropertyHint.Range, "0,2,0.01")] public float HitSeconds { get; set; } = .22f;
    [Export(PropertyHint.Range, "0,3,0.01")] public float HitInterval { get; set; } = .35f;
    [Export(PropertyHint.Range, "0,64,0.5")] public float SeparationPixels { get; set; } = 15;
    [Export(PropertyHint.Range, "0.1,12,0.1")] public float WarningStartHz { get; set; } = 1.5f;
    [Export(PropertyHint.Range, "0.1,12,0.1")] public float WarningEndHz { get; set; } = 5.5f;
    [Export(PropertyHint.Range, "0.1,12,0.1")] public float UrgentStartHz { get; set; } = 6f;
    [Export(PropertyHint.Range, "0.1,12,0.1")] public float UrgentEndHz { get; set; } = 8f;
}
