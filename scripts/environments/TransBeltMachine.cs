using System;
using System.Collections.Generic;
using Godot;
using Kuros.Core;
using Kuros.Core.Interactions;
using Kuros.Items;
using Kuros.Items.World;
using Kuros.Scenes;
using Kuros.Systems.Inventory;

namespace Kuros.Environments;

/// <summary>一个独立的机器口。可定时出货、接触吞货或待机。</summary>
[Tool, GlobalClass]
public partial class TransBeltMachine : Node2D
{
    public enum PortMode { Dispense = 0, Intake = 1, Idle = 2 }

    /// <summary>Dispense 定时出货，Intake 接触吞货，Idle 不吞不吐并清空出货计时。</summary>
    [Export] public PortMode Mode { get; set; }
    [Export] public bool Enabled { get; set; } = true;
    /// <summary>拉杆或踏板。留空或开关接通时执行 Mode。</summary>
    [Export] public Node2D? ControlSource { get; set; }
    /// <summary>有效开关未接通时的行为。默认暂停，保留原有出货计时。无效或跨房接线始终停机。</summary>
    [Export] public PortMode InactiveMode { get; set; } = PortMode.Idle;

    internal PortMode SelectedMode => ControlSource == null ? Mode :
        !IRunControl.TryGetActive(this, ControlSource, out bool on) ? PortMode.Idle :
        on ? Mode : InactiveMode;
    internal PortMode RunningMode { get; private set; }
    internal event Action<RigidBodyWorldItemEntity>? FurnitureDispensed;
    // 允许多口共用一份在途额度。只暂停出货，换成吞入口后仍能立即回收。
    internal bool DispenseBlocked { get; set; }

    [ExportGroup("Dispense")]
    [Export] public Marker2D? SpawnPoint { get; set; }
    /// <summary>出口可与机身部分重叠。占位检测只忽略指定的机身，仍检查其他机器和货物。</summary>
    [Export] public StaticBody2D? MachineBody { get; set; }
    /// <summary>首次出货也等待一个完整间隔。停机时保留已经累计的时间。</summary>
    [Export(PropertyHint.Range, "0.1,120,0.1,or_greater,suffix:s")]
    public double IntervalSeconds { get; set; } = 3;
    /// <summary>拖入家具 ItemDefinition 资源。每个有效条目等概率抽取，空项和非家具会被跳过。</summary>
    [Export] public Godot.Collections.Array<ItemDefinition> FurniturePool { get; set; } = new();
    /// <summary>以出口为中心检查占用。被挡住时跳过本轮，清空形状可关闭检查。</summary>
    [Export] public Shape2D? ClearanceShape { get; set; }
    [Export(PropertyHint.Layers2DPhysics)] public uint ObstacleMask { get; set; } = 15;

    [ExportGroup("Intake")]
    /// <summary>家具实体接触此区域即被吞入。停机时留在区域内的家具在开机后也会被检测。</summary>
    [Export] public CollisionShape2D? IntakeShape { get; set; }
    [Export(PropertyHint.Range, "0.05,2,0.05,or_greater,suffix:s")]
    public double IntakeSeconds { get; set; } = 0.35;

    private double _elapsed;
    private readonly PhysicsShapeQueryParameters2D _intakeQuery = new();
    // 机身在本物理帧稍后读取结果，左右口各自独立。
    internal bool Running { get; private set; }
    internal bool Acted { get; private set; }
    internal double Remaining => IntervalSeconds - _elapsed;

    // 在编辑器中允许侧向机根节点读写本口的导出属性，吞吐只在游戏中运行。
    public override void _Ready()
    {
        if (Engine.IsEditorHint()) SetPhysicsProcess(false);
    }

    public override void _PhysicsProcess(double delta)
    {
        Acted = false;
        RunningMode = SelectedMode;
        Running = RunningMode != PortMode.Idle && Enabled && IsVisibleInTree() && !IsQueuedForDeletion();
        if (Mode == PortMode.Idle && RunningMode == PortMode.Idle) _elapsed = 0;
        if (!Running) return;

        if (RunningMode == PortMode.Intake)
        {
            _elapsed = 0;
            foreach (var item in IntakeCandidates(Vector2.Zero))
                Acted |= item.TryIntake(IntakeShape!.GlobalPosition, IntakeSeconds);
            return;
        }
        if (DispenseBlocked || IntervalSeconds <= 0) return;
        _elapsed += delta;
        if (_elapsed + 1e-9 < IntervalSeconds) return;
        // 一帧最多出一件，保留不足一个间隔的余量。
        _elapsed = Math.Max(0, _elapsed - IntervalSeconds) % IntervalSeconds;
        if (!OutletReady(out var room)) return;

        var candidates = new List<ItemDefinition>();
        foreach (var item in FurniturePool)
            if (ValidFurniture(item)) candidates.Add(item);
        if (candidates.Count == 0) return;
        var itemToSpawn = candidates[GD.RandRange(0, candidates.Count - 1)];
        var spawned = WorldItemSpawner.SpawnFromStack(this, new InventoryItemStack(itemToSpawn, 1),
            SpawnPoint!.GlobalPosition, parent: room?.GetParent());
        Acted = spawned != null;
        if (spawned is RigidBodyWorldItemEntity furniture) FurnitureDispensed?.Invoke(furniture);
    }

    private static bool ValidFurniture(ItemDefinition item) =>
        item is { IsFurniture: true } && !string.IsNullOrWhiteSpace(item.ItemId);

    private bool OutletReady(out RoomScope2D? room)
    {
        room = null;
        return WorldInteractionFocus.Valid(SpawnPoint) && RoomScope2D.TryResolveMember(this, out room)
            && AttackContext.InRoom(SpawnPoint!, GetWorld2D(), room) && !IsBlocked(SpawnPoint!);
    }

    internal bool CanPrepareDispense()
    {
        if (DispenseBlocked || IntervalSeconds <= 0 || !OutletReady(out _)) return false;
        foreach (var item in FurniturePool)
            if (ValidFurniture(item)) return true;
        return false;
    }

    // 偏移查询只供机身预演。实际吞货始终在原形状上进行。
    internal IEnumerable<RigidBodyWorldItemEntity> IntakeCandidates(Vector2 offset)
    {
        var shape = IntakeShape;
        if (shape is null || !WorldInteractionFocus.Valid(shape) || shape.Disabled || shape.Shape == null
            || shape.GetParent() is not Area2D area || area.IsQueuedForDeletion()) yield break;

        // 家具的占地是被输送的静态碰撞体。按本帧实际位置查询，避免依赖进入信号或旧的重叠列表。
        _intakeQuery.Shape = shape.Shape;
        _intakeQuery.Transform = shape.GlobalTransform.Translated(offset);
        _intakeQuery.CollisionMask = area.CollisionMask;
        var world = GetWorld2D();
        var hits = world.DirectSpaceState.IntersectShape(_intakeQuery);
        if (hits.Count == 0 || !RoomScope2D.TryResolveMember(this, out var room)
            || !AttackContext.InRoom(shape, world, room)) yield break;
        foreach (var hit in hits)
        {
            if (hit["collider"].AsGodotObject() is not PhysicsBody2D body || body.IsQueuedForDeletion()) continue;
            for (Node? node = body; node != null; node = node.GetParent())
            {
                if (node is not RigidBodyWorldItemEntity item) continue;
                if (item.PlatformCollisionBody == body && AttackContext.InRoom(item, world, room))
                    yield return item;
                break;
            }
        }
    }

    private bool IsBlocked(Marker2D point)
    {
        if (ClearanceShape == null || ObstacleMask == 0) return false;
        using var query = new PhysicsShapeQueryParameters2D
        {
            Shape = ClearanceShape,
            Transform = point.GlobalTransform,
            CollisionMask = ObstacleMask,
            CollideWithAreas = false,
            CollideWithBodies = true
        };
        if (WorldInteractionFocus.Valid(MachineBody) && AttackContext.SameRoom(this, MachineBody))
            query.Exclude = new() { MachineBody!.GetRid() };
        return GetWorld2D().DirectSpaceState.IntersectShape(query, 1).Count > 0;
    }

    public override void _ExitTree() => _elapsed = 0;
}
