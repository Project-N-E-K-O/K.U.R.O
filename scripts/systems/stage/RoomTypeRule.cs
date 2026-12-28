using Godot;

namespace Kuros.Systems.Stage;

[GlobalClass]
public partial class RoomTypeRule : Resource
{
    [Export] public RoomType RoomType { get; set; } = RoomType.Combat;
    /// <summary>线性路线使用房型权重。网格使用倍率，1 保留主路按场景数、支路按房型等权的抽取方式。</summary>
    [Export(PropertyHint.Range, "0,100,0.1")] public float Weight { get; set; } = 1;
    /// <summary>最少房间数。网格主路和支路合计，0 允许不出现。</summary>
    [Export(PropertyHint.Range, "0,64,1")] public int MinCount { get; set; }
    /// <summary>最多房间数。网格主路和支路合计，-1 表示不额外限制，0 表示禁止。</summary>
    [Export(PropertyHint.Range, "-1,64,1")] public int MaxCount { get; set; } = -1;
    /// <summary>连续缺席多少个有该类型候选的普通楼层后保底；0 禁用。</summary>
    [Export(PropertyHint.Range, "0,100,1")] public int GuaranteeAfter { get; set; }
}
