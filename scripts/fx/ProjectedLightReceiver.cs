using Godot;

namespace Kuros.Fx;

/// <summary>放在物件落地点，显式指定接光精灵。跨越两个支点的物件可另设第二落点。</summary>
[GlobalClass]
public partial class ProjectedLightReceiver : Node2D
{
    [Export] public Sprite2D? Sprite { get; set; }
    [Export] public Node2D? SecondFoot { get; set; }

    internal void Collect(ProjectedReceiverMap map)
    {
        if (!IsVisibleInTree() || !IsInstanceValid(Sprite) || !Sprite!.IsInsideTree()
            || Sprite.GetWorld2D() != GetWorld2D()) return;
        var end = IsInstanceValid(SecondFoot) && SecondFoot!.IsInsideTree() && SecondFoot.GetWorld2D() == GetWorld2D()
            ? SecondFoot.GlobalPosition : GlobalPosition;
        map.Add(Sprite, GlobalPosition, end);
    }
}
