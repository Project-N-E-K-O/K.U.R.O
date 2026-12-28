using Godot;
using Kuros.Core;
using Kuros.Core.Events;
using Kuros.Core.Interactions;
using Kuros.Items;
using Kuros.Scenes;
using Kuros.Systems.Inventory;

namespace Kuros.Companions;

[GlobalClass]
public partial class P2ThrowSkillHandler : P2TreatmentHandler
{
    public enum TargetOrder { NearestPlayer, NearestCompanion }

    [Export] public TargetOrder Priority { get; set; } = TargetOrder.NearestPlayer;
    /// <summary>仅在决定出手时检查窗口，命中是否打断由敌人当时的招式判定。</summary>
    [Export] public bool CounterOnly { get; set; }
    [Export(PropertyHint.Range, "0,2000,10,or_greater")] public float MaxAlignmentDistance { get; set; } = 300;
    [Export(PropertyHint.Range, "0,200,1,or_greater")] public float RowTolerance { get; set; } = 40;
    [Export(PropertyHint.Range, "10,200,5")] public float GroundProbeSpacing { get; set; } = 40;

    // 装备时复制处理器。游标和本次动作只属于这一个运行时技能。
    private sealed record Shot(int Slot, InventoryItemStack Weapon, SampleEnemy Target, Vector2 Origin);
    private int _nextSlot;
    private Shot? _pending;

    public override string GetHandlerTypeNormalized() => "throw";
    internal override bool AutomaticOnly => true;
    internal override bool Automatic(P2SupportExecutor executor) =>
        _pending == null && (executor.Actor.CanSupportAtStandby ||
            executor.Actor.CanApproachForSupport && !executor.ShouldFollowForHealing());

    private static bool Eligible(P2SupportExecutor executor, SampleEnemy enemy) =>
        WorldInteractionFocus.Valid(enemy) && !enemy.IsDeadOrDying && enemy.IsVisibleInTree() && enemy.CanProcess()
        && !enemy.ActiveImmunities.HasFlag(ImmunityFlags.ThrowableDamage) && enemy.CanBeAffected(null)
        && executor.InRoom(enemy);

    private Shot? SelectShot(P2SupportExecutor executor, RoomScope2D? room)
    {
        var player = executor.Player;
        var inventory = player.InventoryComponent;
        if (inventory?.QuickBar is not { } bar) return null;
        int count = Mathf.Min(bar.SlotCount, inventory.GetUnlockedWeaponSlots());
        var start = executor.Actor.GlobalPosition;
        bool stationary = executor.Actor.StandbyOrder.HasValue;
        var center = Priority == TargetOrder.NearestPlayer ? player.GlobalPosition : start;
        var path = new P2SupportPath(GroundProbeSpacing);
        Godot.Collections.Array<Node>? enemies = null;
        for (int i = 0; i < count; i++)
        {
            int slot = (_nextSlot + i) % count;
            if (bar.GetStack(slot) is not { } stack || !ThrowWeaponLauncher.CanLaunchForSupport(player, slot, stack)) continue;
            float range = ThrowWeaponLauncher.SupportRange(player, stack);
            SampleEnemy? best = null;
            float bestDistance = float.PositiveInfinity;
            enemies ??= executor.GetTree().GetNodesInGroup("enemies");
            foreach (var node in enemies)
            {
                // 敌人组可包含本层其他房间，先按距离和窗口筛掉无关目标，再查房间和路径。
                if (node is not SampleEnemy enemy || !WorldInteractionFocus.Valid(enemy)) continue;
                var target = enemy.GlobalPosition;
                float distance = center.DistanceSquaredTo(target);
                if (distance >= bestDistance || !CanReach(start, target, range, stationary)) continue;
                if (CounterOnly && !enemy.CanInterruptWith(DamageSource.ThrowImpact)) continue;
                if (!Eligible(executor, enemy)) continue;
                if (!path.ClearSegment(player, room, start, stationary ? start : new(start.X, target.Y))) continue;
                best = enemy;
                bestDistance = distance;
            }
            if (best != null) return new Shot(slot, stack, best, start);
        }
        return null;
    }

    private bool CanReach(Vector2 origin, Vector2 target, float range, bool stationary)
    {
        float dx = Mathf.Abs(target.X - origin.X);
        return !Mathf.IsZeroApprox(dx) && dx <= range &&
            Mathf.Abs(target.Y - origin.Y) <= (stationary ? RowTolerance : MaxAlignmentDistance);
    }

    internal override void StartAutomatic(P2SupportExecutor executor, P2SupportSkillDefinition skill)
    {
        if (!RoomScope2D.TryResolve(executor.Actor, out var room) || SelectShot(executor, room) is not { } shot) return;
        _pending = shot;
        var path = new P2SupportPath(GroundProbeSpacing);
        bool CanMove(Vector2 from, Vector2 to) =>
            RoomScope2D.TryResolve(executor.Actor, out var current) && current == room
            && executor.InRoom(executor.Player) && executor.InRoom(shot.Target)
            && (from.IsEqualApprox(to) || path.ClearSegment(executor.Player, room, from, to));
        executor.ApproachForSupport(skill, this, new Vector2(shot.Origin.X, shot.Target.GlobalPosition.Y),
            canMove: CanMove, faceTarget: () => WorldInteractionFocus.Valid(shot.Target) ? shot.Target.GlobalPosition : null,
            heldItem: shot.Weapon.Item, onFinished: () => _pending = null);
    }

    internal override bool CanContinue(P2SupportExecutor executor)
    {
        if (_pending is not { } shot || executor.Actor.Treatment is not { } action || !Eligible(executor, shot.Target)
            || !ThrowWeaponLauncher.CanLaunchForSupport(executor.Player, shot.Slot, shot.Weapon)) return false;
        var target = shot.Target.GlobalPosition;
        bool stationary = action.StandbyOrder.HasValue;
        if (!CanReach(shot.Origin, target, ThrowWeaponLauncher.SupportRange(executor.Player, shot.Weapon), stationary)) return false;
        // 走位时跟随同一目标的行坐标，开始抬手后锁定出手点。
        if (!action.Acting && !stationary) action.FixedTarget = new Vector2(shot.Origin.X, target.Y);
        return !action.Acting || Mathf.Abs(target.Y - executor.Actor.GlobalPosition.Y) <= RowTolerance;
    }

    internal override bool Apply(P2SupportExecutor executor, P2SkillChoice choice, out string detail)
    {
        detail = "投掷目标或原武器已失效";
        var origin = executor.Actor.GlobalPosition;
        if (_pending is not { } shot || !Eligible(executor, shot.Target)
            || Mathf.Abs(shot.Target.GlobalPosition.Y - origin.Y) > RowTolerance
            || !RoomScope2D.TryResolve(executor.Actor, out var room)
            || !P2SupportPath.IsPointClear(executor.Player, room, origin)
            || !ThrowWeaponLauncher.LaunchForSupport(executor.Player, shot.Slot, shot.Weapon, origin, shot.Target.GlobalPosition))
            return false;
        _nextSlot = shot.Slot + 1;
        detail = $"投掷支援 · {shot.Weapon.Item.ItemId}";
        return true;
    }
}
