using Godot;
using Kuros.Scenes;

namespace Kuros.Systems.Stage;

[GlobalClass]
public partial class GridFloorConfig : Resource
{
    [Export(PropertyHint.Range, "3,31,2,or_greater")] public int Columns { get; set; } = 5;
    /// <summary>End 在最末列、第一行以外选择合法行，因此至少需要 2 行。</summary>
    [Export(PropertyHint.Range, "2,31,1,or_greater")] public int Rows { get; set; } = 5;
    /// <summary>所有占格模板，其中一个模板的 IsBaseTemplate 决定单格尺寸。</summary>
    [Export] public Godot.Collections.Array<PackedScene> RoomTemplates { get; set; } = new();
    [Export] public GridFloorWallSet? FloorWallSet { get; set; }
    [Export] public GridHiddenRoomSettings? HiddenRooms { get; set; }
    /// <summary>随机新增禁放格的数量下限（不含 BlockedCells）；生成成功时必须达到。</summary>
    [Export(PropertyHint.Range, "0,100,1,or_greater")] public int RandomBlockedMin { get; set; }
    /// <summary>随机新增禁放格的数量上限；与路线约束无交集时生成失败，不降低下限。</summary>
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
}
