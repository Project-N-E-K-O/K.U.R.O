using Godot;
using Kuros.Core;
using Kuros.Items.World;
using Kuros.Scenes;

namespace Kuros.Environments;

/// <summary>同一机器只借出一件可反复使用的家具。库存栈和投掷实体共用该次出货身份。</summary>
public partial class RoomFurnitureSupply : Node
{
    [Export] public TransBeltMachine Port { get; set; } = null!;
    [Export] public StringName PlayerGroup { get; set; } = "player";
    private FurnitureIssue? _issue;
    private bool _awaitingDrop;

    public override void _Ready()
    {
        if (!IsInstanceValid(Port)) { SetPhysicsProcess(false); return; }
        Port.FurnitureDispensed += OnDispensed;
        // 在机器本轮出货判断前更新。玩家掉坑期间不在岸边提前补发。
        ProcessPhysicsPriority = Port.ProcessPhysicsPriority - 1;
    }

    private void OnDispensed(RigidBodyWorldItemEntity item)
    {
        if (item.CurrentStack is not { } stack) return;
        Port.DispenseBlocked = true;
        _issue = new FurnitureIssue();
        stack.Issue = _issue;
        _issue.Deploy(item);
    }

    public override void _PhysicsProcess(double delta)
    {
        if (!IsInstanceValid(Port) || !Port.IsInsideTree() || Port.IsQueuedForDeletion())
        {
            Withdraw();
            return;
        }
        bool falling = false;
        foreach (var member in GetTree().GetNodesInGroup(PlayerGroup))
            if (member is SamplePlayer { IsFalling: true } player && AttackContext.SameRoom(Port, player))
            {
                falling = true;
                break;
            }
        if (_issue != null && (falling || !StillHere(_issue))) Withdraw();
        Port.DispenseBlocked = falling || _issue != null;
    }

    private bool StillHere(FurnitureIssue issue)
    {
        if (issue.Holder is { } player)
        {
            if (!AttackContext.SameRoom(Port, player)) return false;
            // 受击时先清槽，物理回调结束后再生成实体。让本帧的延迟脱手完成。
            if (player.InventoryComponent?.FurnitureSlotStack?.Issue != issue)
            {
                if (_awaitingDrop) return false;
                _awaitingDrop = true;
                return true;
            }
            _awaitingDrop = false;
            return true;
        }

        _awaitingDrop = false;
        var item = issue.Entity;
        // 飞行中包装节点还停在出手点，用实际刚体锚点判断是否越过本房边界。
        return IsInstanceValid(item) && item!.IsInsideTree() && !item.IsQueuedForDeletion()
            && item.GetWorld2D() == Port.GetWorld2D() && RoomScope2D.TryResolveMember(Port, out var room)
            && (room == null || room.Contains(item.PlatformGroundPosition));
    }

    private void Withdraw()
    {
        if (_issue is not { } issue) return;
        _issue = null;
        _awaitingDrop = false;
        issue.Closed = true;
        if (issue.Holder is { } player && IsInstanceValid(player) && player.InventoryComponent is { } inv
            && IsInstanceValid(inv) && inv.FurnitureSlotStack?.Issue == issue) inv.ClearFurnitureSlot(player);
        if (issue.Entity is { } item && IsInstanceValid(item) && !item.IsQueuedForDeletion()) item.QueueFree();
    }

    public override void _ExitTree()
    {
        if (IsInstanceValid(Port))
        {
            Port.FurnitureDispensed -= OnDispensed;
            Port.DispenseBlocked = false;
        }
        Withdraw();
    }
}
