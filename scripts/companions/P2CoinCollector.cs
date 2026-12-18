using Godot;
using Kuros.Scenes;

namespace Kuros.Companions;

/// <summary>金币可检测的同伴拾取点。无实体阻挡，吸附不占用任务或技能。</summary>
[GlobalClass]
public partial class P2CoinCollector : Area2D
{
    [Export] public P2CompanionController? Companion { get; set; }

    private ulong _roomFrame = ulong.MaxValue;
    private SamplePlayer? _owner;
    private RoomScope2D? _room;
    private bool _resolved;

    internal bool CanAttract(Node2D coin, P2CompanionController actor, SamplePlayer player)
    {
        // Area2D 的调试轮廓可隐藏，是否允许吸附由同伴本体的可见性决定。
        if (!IsInsideTree() || IsQueuedForDeletion() || !CanProcess()
            || !actor.IsInsideTree() || actor.IsQueuedForDeletion() || !actor.IsVisibleInTree() || !actor.CanProcess()
            || actor.GetViewport() != coin.GetViewport() || player.GetViewport() != coin.GetViewport()
            || actor.GetWorld2D() != coin.GetWorld2D() || player.GetWorld2D() != coin.GetWorld2D()) return false;

        // 同一批金币共享本帧房间查询。压杆、待命、搬运和眩晕都不影响被动吸附。
        ulong frame = Engine.GetPhysicsFrames();
        if (_roomFrame != frame || _owner != player)
        {
            _roomFrame = frame;
            _owner = player;
            _resolved = RoomScope2D.TryResolve(player, out _room);
        }
        return _resolved && (_room == null || IsInstanceValid(_room) && _room.Contains(actor.GlobalPosition)
            && _room.Contains(coin.GlobalPosition));
    }
}
