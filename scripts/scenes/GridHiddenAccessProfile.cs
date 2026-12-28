using Godot;

namespace Kuros.Scenes;

public enum HiddenConnectionKind { Doorway, Teleport }
public enum HiddenUnlockKind { Destroy, Interact, Mechanism }

/// <summary>
/// 隐藏房的进入规则，与房间内容分别配置。
/// 当前支持 Doorway + Destroy、Teleport + Interact/Mechanism；机关完成后调用传送门 Unlock()。
/// </summary>
[Tool, GlobalClass]
public partial class GridHiddenAccessProfile : Resource
{
    [Export] public HiddenConnectionKind Connection { get; set; } = HiddenConnectionKind.Doorway;
    [Export] public HiddenUnlockKind Unlock { get; set; } = HiddenUnlockKind.Destroy;
    [Export(PropertyHint.Range, "0,100,0.1,or_greater")] public float Weight { get; set; } = 1f;

    [ExportGroup("Teleport")]
    [Export] public PackedScene? PortalScene { get; set; }
    [Export] public string AnchorTag { get; set; } = "hidden_teleport";

    [ExportGroup("Doorway")]
    /// <summary>留空时使用 GridHiddenRoomSettings 中的默认可破坏隔断。</summary>
    [Export] public PackedScene? HorizontalWallScene { get; set; }
    [Export] public PackedScene? VerticalWallScene { get; set; }
}
