using System;
using Godot;

namespace Kuros.Systems.Stage
{
    public enum RoomLayoutKind
    {
        Linear = 0,
        Grid = 1,
    }

    [Tool, GlobalClass]
    public partial class RoomDefinition : Resource
    {
        private RoomType _roomType;

        [Export] public string FloorTheme { get; set; } = "";
        [Export] public RoomLayoutKind LayoutKind { get; set; } = RoomLayoutKind.Linear;
        [Export] public RoomType RoomType
        {
            get => _roomType;
            set => _roomType = value.Normalize();
        }
        [Export] public string ElevatorPreviewName { get; set; } = "";
        [Export] public ChallengeKind ChallengeKind { get; set; }
        [Export] public Texture2D? ElevatorPreviewIcon { get; set; }
        [Export] public string[] RouteTags { get; set; } = System.Array.Empty<string>();
        [Export(PropertyHint.File, "*.tscn,*.scn")] public string ScenePath { get; set; } = "";

        // 只有普通网格房的位置限制使用这两个标签，其他路线标签仍由楼层筛选。
        internal bool AllowsGridPosition(bool onMainRoute)
        {
            bool main = Array.Exists(RouteTags, tag => string.Equals(tag, "Main", StringComparison.OrdinalIgnoreCase));
            bool branch = Array.Exists(RouteTags, tag => string.Equals(tag, "Branch", StringComparison.OrdinalIgnoreCase));
            if (!main && !branch) return true;
            return onMainRoute ? main : branch;
        }
    }
}
