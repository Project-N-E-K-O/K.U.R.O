using Godot;
using Kuros.Actors.Enemies;
using Kuros.Actors.Enemies.Attacks;

namespace Kuros.Managers;

public partial class OverloadRoom : Node2D
{
    public const string GroupName = "overload_room";
    private EnemyF1RogueAIUltimateAttack? _owner;
    [Export] public CollisionShape2D? RoomBounds { get; set; }
    [Export] public Node2D? JarAnchor { get; set; }
    [Export] public bool IsWing { get; set; }
    [Export(PropertyHint.Range, "0,1000,10")] public float GateClearance { get; set; } = 220f;
    public bool JarBroken { get; private set; }
    public bool BossAllowed => !IsWing || JarBroken;
    private EnemyF1RogueAITurret? _guard;
    internal EnemyF1RogueAITurret? Guard => _guard;

    // 兼容无主罐的独立技能试验场。正式场景显式接线，跟随房间变换。
    private CollisionShape2D? BoundsShape => RoomBounds ?? GetNodeOrNull<CollisionShape2D>("../AreaSize/CollisionShape2D");
    public Rect2 WorldBounds => BoundsShape is { Shape: RectangleShape2D rect } bounds
        ? bounds.GlobalTransform * rect.GetRect() : default;

    public static OverloadRoom? FindAt(Node2D actor)
    {
        if (!IsInstanceValid(actor) || !actor.IsInsideTree()) return null;
        OverloadRoom? found = null;
        foreach (var node in actor.GetTree().GetNodesInGroup(GroupName))
        {
            if (node is not OverloadRoom room || room.IsQueuedForDeletion()
                || room.GetWorld2D() != actor.GetWorld2D() || !room.ContainsPoint(actor.GlobalPosition)) continue;
            if (found != null) return null;
            found = room;
        }
        return found;
    }

    internal static OverloadRoom? BindGuard(EnemyF1RogueAITurret guard)
    {
        foreach (var node in guard.GetTree().GetNodesInGroup(GroupName))
        {
            if (node is not OverloadRoom { IsWing: true } room || !room.GetParent().IsAncestorOf(guard)) continue;
            if (IsInstanceValid(room._guard) && room._guard != guard) return null;
            room._guard = guard;
            return room;
        }
        return null;
    }

    internal bool BreakJar()
    {
        if (JarBroken) return false;
        JarBroken = true;
        if (IsInstanceValid(_guard) && _guard!.IsInsideTree()) _guard.ShutdownAI();
        return true;
    }

    public bool ContainsPoint(Vector2 worldPoint, float doorwayClearance = 0f)
    {
        if (BoundsShape is not { Shape: RectangleShape2D shape } bounds)
            return false;
        var local = bounds.ToLocal(worldPoint);
        var half = shape.Size / 2f;
        return Mathf.Abs(local.X) < half.X - doorwayClearance && Mathf.Abs(local.Y) < half.Y;
    }

    public bool CanLock(Node2D player)
    {
        // 挡板沿房间拼接线摆放，左右各保留足够容纳玩家身体的余量。
        return _owner == null && BossAllowed && ContainsPoint(player.GlobalPosition, GateClearance);
    }

    public bool TryLock(EnemyF1RogueAIUltimateAttack owner, Node2D player)
    {
        if (!CanLock(player)) return false;
        _owner = owner;
        SetGatesClosed(true);
        return true;
    }

    public bool IsLockedBy(EnemyF1RogueAIUltimateAttack owner) => _owner == owner;

    public void Release(EnemyF1RogueAIUltimateAttack owner)
    {
        if (_owner != owner) return;
        _owner = null;
        SetGatesClosed(false);
    }

    private void SetGatesClosed(bool closed)
    {
        foreach (var child in GetChildren())
            if (child is BattleExitGate gate) gate.SetClosed(closed);
    }
}
