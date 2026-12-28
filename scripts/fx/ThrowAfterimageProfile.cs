using Godot;

namespace Kuros.Fx;

/// <summary>一档家具残影的采样间隔、显示上限与淡出参数。多次出手只读共享配置。</summary>
[GlobalClass]
public partial class ThrowAfterimageProfile : Resource
{
    [Export(PropertyHint.Range, "0,16,1")] public int MaxCount { get; set; }
    [Export(PropertyHint.Range, "1,500,1,or_greater,suffix:px")] public float Spacing { get; set; } = 1f;
    [Export(PropertyHint.Range, "0,1,0.005,suffix:s")] public float Lifetime { get; set; }
    [Export(PropertyHint.Range, "0,1,0.01")] public float StartAlpha { get; set; }
    [Export(PropertyHint.Range, "0,2000,1,or_greater,suffix:px")] public float MaxLength { get; set; }
}
