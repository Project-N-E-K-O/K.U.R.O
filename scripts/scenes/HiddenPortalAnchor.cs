using Godot;

namespace Kuros.Scenes;

/// <summary>房间作者提供的位置插槽。装置中心和玩家落点相互独立。</summary>
[GlobalClass]
public partial class HiddenPortalAnchor : Marker2D
{
    [Export] public string AnchorTag { get; set; } = "hidden_teleport";
    [Export] public NodePath ArrivalPointPath { get; set; } = new("ArrivalPoint");

    internal Vector2 GetArrivalPosition() => GetNodeOrNull<Marker2D>(ArrivalPointPath)?.GlobalPosition
        ?? ToGlobal(new Vector2(0, 700));
}
