using System.Collections.Generic;
using Godot;
using Kuros.Managers;

namespace Kuros.Scenes;

/// <summary>挂在固定轨道上却可以跨房的角色，归属按当前位置唯一解析。</summary>
public interface IMobileRoomMember
{
    bool UsesPositionForRoom { get; }
}

/// <summary>读取消费者所在房间的实例边界。独立场景也可直接挂载，Bounds 使用本地坐标。</summary>
[GlobalClass]
public partial class RoomScope2D : Node2D
{
    private const string Group = "room_scopes";
    [Export] public Rect2 Bounds { get; set; }
    [Export] public bool HorizontalOnly { get; set; }
    private IReadOnlyList<CameraZoneArea>? _extensions;

    public override void _EnterTree() => AddToGroup(Group);

    internal static void Attach(Node2D room, Rect2 parentBounds, bool horizontalOnly = false,
        IReadOnlyList<CameraZoneArea>? extensions = null, CollisionShape2D? footprint = null)
    {
        var localBounds = room.Transform.AffineInverse() * parentBounds;
        // 固定房的实际占地可能超出单格。相机矩形之间的留白仍属于这个房间。
        if (footprint?.Shape is RectangleShape2D rect)
        {
            var relative = room.GlobalTransform.AffineInverse() * footprint.GlobalTransform;
            localBounds = localBounds.Merge(relative * rect.GetRect());
        }
        room.AddChild(new RoomScope2D {
            Bounds = localBounds,
            HorizontalOnly = horizontalOnly,
            _extensions = extensions
        }, @internal: InternalMode.Back);
    }

    public bool Contains(Vector2 globalPoint)
    {
        if (!IsInsideTree() || IsQueuedForDeletion() || GetParent().IsQueuedForDeletion()) return false;
        var local = ToLocal(globalPoint);
        if (HorizontalOnly ? local.X >= Bounds.Position.X && local.X < Bounds.End.X : Bounds.HasPoint(local))
            return true;
        // 固定房间的外接区域（例如电梯）仍属于同一房间。
        if (_extensions != null)
            foreach (var zone in _extensions)
                if (IsInstanceValid(zone) && zone.IsInsideTree() && zone.ContainsWorldPoint(globalPoint)) return true;
        return false;
    }

    // BodyEntered 可能来自换层前的物理位置。按触发区所属实例复核，不依赖相机或同名房间。
    internal static bool AcceptsEntry(Area2D? area, Node2D body)
    {
        if (!IsInstanceValid(area) || !area!.IsInsideTree() || !area.Monitoring ||
            !IsInstanceValid(body) || !body.IsInsideTree() || body.IsQueuedForDeletion() ||
            area.GetWorld2D() != body.GetWorld2D()) return false;

        var scopes = area.GetTree().GetNodesInGroup(Group);
        for (Node? owner = area; owner != null; owner = owner.GetParent())
        {
            if (owner.IsQueuedForDeletion()) return false;
            foreach (var node in scopes)
                if (node is RoomScope2D scope && scope.GetParent() == owner)
                    return scope.Contains(body.GlobalPosition);
        }
        return true; // 独立场景保留原触发规则。
    }

    // 独立单房场景可以不配置范围。已分房的场景中，未归属任何房间的位置禁止派发任务。
    public static bool TryResolve(Node2D actor, out RoomScope2D? room)
        => TryResolve(actor.GetTree(), actor.GetWorld2D(), actor.GlobalPosition, out room);

    // 攻击可能位于两个重复房间的重叠范围。优先核对节点所属的房间实例；
    // 独立挂在世界上的角色只允许唯一匹配，不能按组内顺序选一个房间。
    internal static bool TryResolveMember(Node2D actor, out RoomScope2D? room)
    {
        room = null;
        if (!IsInstanceValid(actor) || !actor.IsInsideTree() || actor.IsQueuedForDeletion()) return false;
        var world = actor.GetWorld2D();
        bool scoped = false, ambiguous = false;
        foreach (var node in actor.GetTree().GetNodesInGroup(Group))
        {
            if (node is not RoomScope2D scope || scope.GetWorld2D() != world) continue;
            scoped = true;
            if (actor is not IMobileRoomMember { UsesPositionForRoom: true } && scope.GetParent().IsAncestorOf(actor))
            {
                room = scope;
                return scope.Contains(actor.GlobalPosition);
            }
            if (!scope.Contains(actor.GlobalPosition)) continue;
            ambiguous |= room != null;
            room = scope;
        }
        return !scoped || room != null && !ambiguous;
    }

    internal static bool HasRooms(SceneTree tree, World2D world)
    {
        foreach (var node in tree.GetNodesInGroup(Group))
            if (node is RoomScope2D scope && scope.GetWorld2D() == world) return true;
        return false;
    }

    // 只有世界坐标的消费者（例如瞬时音效）也使用同一套房间边界。
    internal static bool TryResolve(SceneTree tree, World2D world, Vector2 point, out RoomScope2D? room)
    {
        room = null;
        bool scoped = false;
        foreach (var node in tree.GetNodesInGroup(Group))
        {
            if (node is not RoomScope2D scope || scope.GetWorld2D() != world) continue;
            scoped = true;
            if (!scope.Contains(point)) continue;
            room = scope;
            return true;
        }
        return !scoped;
    }
}
