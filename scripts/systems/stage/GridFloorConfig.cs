using Godot;
using Kuros.Fx;
using Kuros.Scenes;

namespace Kuros.Systems.Stage;

public enum GridLayoutMode
{
    Free = 0,
    MainAndBranch = 1,
}

public enum GridBranchLargeRoomMode
{
    MergeExisting = 0,
    ExpandIntoEmpty = 1,
}

public enum GridExteriorBoundaryMode
{
    GridBounds = 0,
    RoomContour = 1,
}

[Tool, GlobalClass]
public partial class GridFloorConfig : Resource
{
    /// <summary>自由布局，或按主干和直连分支划分普通房间。</summary>
    [Export] public GridLayoutMode LayoutMode { get; set; } = GridLayoutMode.Free;
    /// <summary>仅主干分支布局生效。合并已有分支，或让单间分支占用相邻随机空格并保留原入口。</summary>
    [Export] public GridBranchLargeRoomMode BranchLargeRoomMode { get; set; }
    [Export(PropertyHint.Range, "3,31,2,or_greater")] public int Columns { get; set; } = 5;
    /// <summary>End 在最末列、第一行以外选择合法行，因此至少需要 2 行。</summary>
    [Export(PropertyHint.Range, "2,31,1,or_greater")] public int Rows { get; set; } = 5;
    /// <summary>所有占格模板，其中一个模板的 IsBaseTemplate 决定单格尺寸。</summary>
    [Export] public Godot.Collections.Array<PackedScene> RoomTemplates { get; set; } = new();
    /// <summary>按大房间模板独立控制合并概率与数量。未配置的模板沿用 100% 尝试、最多一间。</summary>
    [Export] public Godot.Collections.Array<GridLargeRoomRule> LargeRoomRules { get; set; } = new();
    [Export] public GridFloorWallSet? FloorWallSet { get; set; }
    /// <summary>留空时不装配环境暗幕。</summary>
    [Export] public AmbientLightProfile? AmbientLighting { get; set; }
    /// <summary>按网格四边或最终房间外轮廓选择外墙。手动禁放格保留专用墙面。</summary>
    [Export] public GridExteriorBoundaryMode ExteriorBoundaryMode { get; set; } = GridExteriorBoundaryMode.GridBounds;
    [Export] public GridHiddenRoomSettings? HiddenRooms { get; set; }
    /// <summary>基础布局随机留空下限，不含手动禁放格。分支扩展和隐藏房可继续占用这些空格。</summary>
    [Export(PropertyHint.Range, "0,100,1,or_greater")] public int RandomBlockedMin { get; set; }
    /// <summary>基础布局随机留空上限。与路线约束无交集时生成失败，不降低下限。</summary>
    [Export(PropertyHint.Range, "0,100,1,or_greater")] public int RandomBlockedMax { get; set; }
    /// <summary>Begin 到 End 的固定主路总占格数，包含首尾。End 根据奇偶性及距离选择末列的非首行；大房间按占格数计数；0 使用 Columns 格。</summary>
    [Export(PropertyHint.Range, "0,100,1,or_greater")] public int MainRouteRoomCount { get; set; }

    public override bool _Set(StringName property, Variant value)
    {
        // 旧资源的门洞下限转为固定房间数；已迁移的资源直接使用 MainRouteRoomCount。
        if (property == "MinimumRouteLength")
        {
            MainRouteRoomCount = FromLegacyMinimum(value.AsInt32(), Columns);
            return true;
        }
        return property == "DetourChance";
    }

    internal static int FromLegacyMinimum(int length, int columns)
    {
        if (length <= 0) return 0;
        int direct = columns - 1;
        int doors = Mathf.Max(length, direct);
        return doors + (doors - direct) % 2 + 1;
    }

    // 网格原点在左上角，共享边由西侧或北侧格登记。
    [Export] public Godot.Collections.Array<Vector2I> BlockedCells { get; set; } = new();
    [Export] public Godot.Collections.Array<Vector2I> ClosedEastEdges { get; set; } = new();
    [Export] public Godot.Collections.Array<Vector2I> ClosedSouthEdges { get; set; } = new();

    [ExportGroup("普通门洞")]
    /// <summary>东西墙每条共享格边沿上下方向最多连续开放的模块数。0 不限。</summary>
    [Export(PropertyHint.Range, "0,16,1,or_greater")] public int EastWestWallMaxOpenModules { get; set; }
    /// <summary>南北墙每条共享格边沿左右方向最多连续开放的模块数。0 不限。</summary>
    [Export(PropertyHint.Range, "0,16,1,or_greater")] public int NorthSouthWallMaxOpenModules { get; set; }
}
