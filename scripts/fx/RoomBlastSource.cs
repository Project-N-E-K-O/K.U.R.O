using Godot;
using Kuros.Core;
using Kuros.Scenes;

namespace Kuros.Fx;

/// <summary>房间机关的伤害来源。延迟爆炸只认发射时绑定的玩家及所在房间。</summary>
internal partial class RoomBlastSource : GameActor
{
    internal RoomScope2D? Scope { get; init; }
    internal GameActor? Player { get; init; }
    internal bool Cancelled { get; set; }

    internal bool Contains(Node2D? target) => !Cancelled && IsInsideTree()
        && IsInstanceValid(Scope) && Scope!.IsInsideTree() && !Scope.IsQueuedForDeletion()
        && IsInstanceValid(target) && target!.IsInsideTree() && !target.IsQueuedForDeletion()
        && target.GetWorld2D() == Scope.GetWorld2D() && Scope.Contains(target.GlobalPosition);

    internal bool Active => Contains(Player) && Player!.IsVisibleInTree() && Player.CanProcess()
        && !Player.IsDeadOrDying && Player is not SamplePlayer { IsDowned: true };
}
