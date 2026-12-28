using Godot;

namespace Kuros.Scenes;

[Tool, GlobalClass]
public partial class GridHiddenRoomSettings : Resource
{
    // 内容来源与主题由上层统一筛选；此资源只定义隐藏房生成策略。
    /// <summary>最多从随机留空格追加的隐藏房数量；手动禁放格始终保留。</summary>
    [Export(PropertyHint.Range, "0,100,1,or_greater")] public int MaxRooms { get; set; } = 1;
    /// <summary>先筛选有效方案，再按权重抽取。空列表兼容原有的可破坏隔断入口。</summary>
    [Export] public Godot.Collections.Array<GridHiddenAccessProfile> AccessProfiles { get; set; } = new();

    [ExportGroup("Default Destructible Walls")]
    [Export] public PackedScene? HorizontalWallScene { get; set; }
    [Export] public PackedScene? VerticalWallScene { get; set; }
}
