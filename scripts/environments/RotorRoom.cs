using Godot;
using Kuros.Companions;
using Kuros.Core.Interactions;
using Kuros.Scenes;

namespace Kuros.Environments;

/// <summary>绑定本房玩家与机关，保持尾端宝箱直立并管理访问权限。</summary>
[GlobalClass]
public partial class RotorRoom : GridRoomContent
{
    [Export] public RoomScope2D Scope { get; set; } = null!;
    [Export] public RotorArm Arm { get; set; } = null!;
    [Export] public RewardChest Chest { get; set; } = null!;
    [Export] public CompanionChestTarget? Dispatch { get; set; }
    [Export] public SamplePlayer? Player { get; set; }
    [Export] public P2CompanionController? Companion { get; set; }
    [Export] public Vector2 ChestOffset { get; set; } = new(0, 65);

    public bool Tracking { get; private set; }
    public bool RearOpen => Tracking && Available() && PlayerAtChest();
    private bool PlayerAtChest() => Arm.RearSector.Contains(Player!.GlobalPosition) && Chest.IsInteractionAvailable(Player!);
    private long _visit;

    private bool InRoom(Node2D? node) => WorldInteractionFocus.Valid(node) && node!.CanProcess()
        && node.IsVisibleInTree() && node.GetWorld2D() == GetWorld2D()
        && RoomScope2D.TryResolveMember(node, out var member) && member == Scope;

    private bool Available() => IsInsideTree() && !IsQueuedForDeletion() && CanProcess()
        && WorldInteractionFocus.Valid(Scope) && IsAncestorOf(Scope)
        && InRoom(Arm) && IsAncestorOf(Arm) && InRoom(Chest) && IsAncestorOf(Chest)
        && Chest.IsEnabled && !Chest.IsUnlocked && !Chest.IsOpening && !Chest.IsOpened
        && Chest.AccessPolicy is RotorChestAccess access && access.Room == this
        && InRoom(Player) && Player is { IsDeadOrDying: false, IsDowned: false, IsFalling: false };

    internal long? Visit => Tracking && Available() ? _visit : null;

    internal bool CanDispatch => InRoom(Dispatch) && Dispatch!.Chest == Chest && Chest.IsAncestorOf(Dispatch)
        && InRoom(Companion) && Companion!.Player == Player && Companion.IsCompanionAvailable;

    internal bool CompanionArrived => CanDispatch && Companion!.Tasks is { } tasks
        && tasks.IsOpeningChest(Dispatch!) && Dispatch!.CanUse(Companion)
        && Dispatch.Point.DistanceTo(Companion.GlobalPosition) <= Dispatch.Reach && Arm.RearSector.Contains(Companion.GlobalPosition);

    // 未配置角色的宿主仅绑定本房唯一实例。显式指定的实例离房或失效时不改选他人。
    private T? UniqueMember<T>(StringName group) where T : Node2D
    {
        T? found = null;
        foreach (var node in GetTree().GetNodesInGroup(group))
        {
            if (node is not T candidate || !InRoom(candidate)) continue;
            if (candidate is P2CompanionController companion && companion.Player != Player) continue;
            if (found != null) return null;
            found = candidate;
        }
        return found;
    }

    public override void _PhysicsProcess(double delta)
    {
        if (WorldInteractionFocus.Valid(Scope) && IsAncestorOf(Scope))
        {
            Player ??= UniqueMember<SamplePlayer>("player");
            if (IsInstanceValid(Player)) Companion ??= UniqueMember<P2CompanionController>("companions");
        }
        if (!Available())
        {
            Stop();
            return;
        }
        if (!Tracking)
        {
            Tracking = true;
            _visit++;
        }
        Arm.Track(Player!.GlobalPosition, delta);
        // 同一房间内直接用局部坐标，避免远离原点时反复往返世界坐标产生误差。
        if (Chest.GetParent() == this && !Chest.TopLevel)
            Chest.Position = Arm.Dock.GetRelativeTransformToParent(this).Origin + ChestOffset;
        else
            Chest.GlobalPosition = Arm.Dock.GlobalPosition + GlobalTransform.BasisXform(ChestOffset);
        Arm.SetIndicators(true, PlayerAtChest());
        Arm.ApplyContact(Scope, Player, delta);
    }

    private void Stop()
    {
        Tracking = false;
        if (IsInstanceValid(Arm) && IsAncestorOf(Arm)) Arm.SetIndicators(false, false);
    }

    public override void _ExitTree() => Stop();
}
