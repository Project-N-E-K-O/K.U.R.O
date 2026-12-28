using System.Linq;
using Godot;
using Kuros.Managers;
using Kuros.Scenes;

namespace Kuros.Environments;

/// <summary>隐藏房电脑只授权当前正在使用本机的玩家，领取与装配由构筑管理器处理。</summary>
public partial class BlackCardTable : HomeComputerController, IBlackCardSource
{
    protected override void ConfigureDesktop(DesktopMenu desktop, SamplePlayer player) =>
        desktop.UseBlackCardTerminal(this, player);

    protected override CameraZoneArea? ResolveRoomZone()
    {
        if (!RoomScope2D.TryResolveMember(this, out var scope) || scope == null) return null;
        // 网格样板注册相机，内容根不持有相机路径。只读取本间房已经登记的区域。
        return scope.GetParent().FindChildren("*", nameof(Area2D), owned: false).OfType<CameraZoneArea>()
            .FirstOrDefault(zone => zone.IsRoomManaged && zone.ContainsWorldPoint(GlobalPosition));
    }

    public bool CanUseBlackCards(SamplePlayer player) => IsComputerUser(player) && AllowsInteraction(player);

    protected override bool AllowsInteraction(SamplePlayer player) =>
        IsInsideTree() && !IsQueuedForDeletion() && IsVisibleInTree()
        && IsInstanceValid(player) && player.IsInsideTree() && !player.IsQueuedForDeletion()
        && !player.IsDeadOrDying && !player.IsDowned && player.IsVisibleInTree()
        && player.GetWorld2D() == GetWorld2D()
        && RoomScope2D.TryResolveMember(this, out var room) && room != null
        && room.GetParent().IsAncestorOf(this)
        && RoomScope2D.TryResolveMember(player, out var current) && current == room
        && TouchesPlayer(player);

    private bool TouchesPlayer(SamplePlayer player)
    {
        // 推镜期间过场会禁用玩家处理，物理区可能收到 BodyExited。按同一个交互区和玩家实体的
        // 当前形状复核，不要求暂停中的重叠缓存继续更新，也不使用抓取区或攻击区。
        var area = InteractionArea;
        if (!IsInstanceValid(area) || !area.IsInsideTree() || area.IsQueuedForDeletion()
            || !area.Monitoring || (area.CollisionMask & player.CollisionLayer) == 0) return false;
        foreach (uint zone in area.GetShapeOwners())
        foreach (uint body in player.GetShapeOwners())
        {
            if (area.IsShapeOwnerDisabled(zone) || player.IsShapeOwnerDisabled(body)) continue;
            var at = area.GlobalTransform * area.ShapeOwnerGetTransform(zone);
            var pose = player.GlobalTransform * player.ShapeOwnerGetTransform(body);
            for (int i = 0; i < area.ShapeOwnerGetShapeCount(zone); i++)
            for (int j = 0; j < player.ShapeOwnerGetShapeCount(body); j++)
                if (area.ShapeOwnerGetShape(zone, i).Collide(at, player.ShapeOwnerGetShape(body, j), pose))
                    return true;
        }
        return false;
    }
}
