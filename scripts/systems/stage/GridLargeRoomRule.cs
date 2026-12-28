using Godot;

namespace Kuros.Systems.Stage;

[Tool, GlobalClass]
public partial class GridLargeRoomRule : Resource
{
    /// <summary>引用同一楼层 RoomTemplates 中的一个非基础模板。</summary>
    [Export] public PackedScene? Template { get; set; }
    /// <summary>每份楼层方案抽取一次。抽中后仍须满足占格、门宽和主路限制。</summary>
    [Export(PropertyHint.Range, "0,100,1,suffix:%")] public int ChancePercent { get; set; } = 50;
    /// <summary>抽中后最多合并的房间数。0 禁用，每次合并都重新检查合法位置。</summary>
    [Export(PropertyHint.Range, "0,100,1,or_greater")] public int MaxCount { get; set; } = 1;
}
