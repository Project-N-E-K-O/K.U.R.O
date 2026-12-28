using Godot;
using Kuros.Core;
using Kuros.Environments;
using Kuros.Managers;

namespace Kuros.Actors.Enemies.Attacks;

/// <summary>真实战斗房间中把 SlamA 换成一次足下开坑。非房间场景与友方部署沿用原来的火墙。</summary>
public partial class RogueAITrapdoorAttack : EnemySimpleMeleeAttack
{
    [Export] public PackedScene? TrapdoorScene { get; set; }
    [Export] public int GroundZIndex { get; set; } = 1;
    [Export] public int PlayerFallVisualZOffset { get; set; } = 4;
    [Export(PropertyHint.Layers2DPhysics)] public uint WallMask { get; set; } = 1;
    [Export(PropertyHint.Range, "0.3,3,0.05")] public float WarningSeconds { get; set; } = .95f;
    [Export(PropertyHint.Range, "20,500,10")] public float EntryClearance { get; set; } = 230;
    [Export(PropertyHint.Range, "100,500,10")] public float ReturnClearance { get; set; } = 230;
    private InkTrapdoor? _pit;
    private OverloadRoom? _room;
    private float _legacyWarmup;
    private Vector2 _size;
    private Vector4 _padding;
    private float _safeRadius;

    protected override void OnInitialized()
    {
        base.OnInitialized();
        _legacyWarmup = WarmupDuration;
        if (Enemy.CombatProfile != null || TrapdoorScene == null) return;
        var sample = TrapdoorScene.Instantiate<InkTrapdoor>();
        _size = sample.PitSize;
        _padding = sample.ActivationPadding;
        _safeRadius = sample.SafeDistance;
        sample.Free();
    }

    private OverloadRoom? Arena => Enemy.CombatProfile == null && TrapdoorScene != null
        ? OverloadRoom.FindAt(Enemy) : null;

    // 脚下是空地并不代表坑面两端可用。红坑和承托区按区域查，墙按实体查，避免把房间检测区当墙。
    private bool GroundClear(Vector2 center, Vector2 size)
    {
        var space = Enemy.GetWorld2D().DirectSpaceState;
        using var shape = new RectangleShape2D { Size = size };
        using var query = new PhysicsShapeQueryParameters2D
        {
            Shape = shape, Transform = new Transform2D(0, center),
            CollisionMask = FallHazardArea.Layer | FallSupportArea.Layer,
            CollideWithAreas = true, CollideWithBodies = false
        };
        if (space.IntersectShape(query, 1).Count != 0) return false;
        query.CollisionMask = WallMask;
        query.CollideWithAreas = false;
        query.CollideWithBodies = true;
        return space.IntersectShape(query, 1).Count == 0;
    }

    private bool CanPlace(OverloadRoom room, InkTrapdoor? pit = null)
    {
        if (Player is not { IsFalling: false } player || !AttackContext.Live(player)
            || !room.ContainsPoint(player.GlobalPosition, EntryClearance)
            || FallPhysics.Query(Enemy.GetWorld2D(), player.GlobalPosition) is not { Hazard: null, Supported: false })
            return false;
        var bounds = room.WorldBounds;
        var half = _size / 2;
        var inset = half + new Vector2(EntryClearance, 0);
        var min = bounds.Position + inset;
        var max = bounds.End - inset;
        if (min.X >= max.X || min.Y >= max.Y) return false;
        var center = player.GlobalPosition.Clamp(min, max);
        if (!GroundClear(center, _size)) return false;
        if (pit != null)
        {
            pit.Transform = room.GlobalTransform.AffineInverse() * new Transform2D(0, center);
            pit.FallbackMarkerPaths.Clear();
        }
        // 从坑口到回岸点都要能走，不能隔墙复位。PlayerFallController 落地时再用真实身体复核。
        var yellow = new Rect2(-half - new Vector2(_padding.X, _padding.Y),
            _size + new Vector2(_padding.X + _padding.Z, _padding.Y + _padding.W));
        foreach (var axis in new[] { Vector2.Left, Vector2.Right, Vector2.Up, Vector2.Down })
        {
            var offset = axis * (half + Vector2.One * ReturnClearance);
            if (!yellow.HasPoint(offset) || !room.ContainsPoint(center + offset, EntryClearance)
                || !ClearReturn(center, offset)) continue;
            if (pit == null) return true;
            var landing = new Marker2D { Position = offset };
            pit.AddChild(landing);
            pit.FallbackMarkerPaths.Add(pit.GetPathTo(landing));
        }
        return pit != null && pit.FallbackMarkerPaths.Count > 0;
    }

    private bool ClearReturn(Vector2 center, Vector2 offset) =>
        GroundClear(center + offset / 2, offset.Abs() + Vector2.One * Mathf.Max(_safeRadius * 2, ReturnClearance));

    protected override bool IsPlayerInDetectionRangeCore() =>
        Arena is not { } room ? base.IsPlayerInDetectionRangeCore() : CanPlace(room);

    protected override bool CanStartCore() =>
        Arena is not { } room ? base.CanStartCore() : Enemy.IsPlayerWithinDetectionRange() && CanPlace(room);

    protected override bool TryPrepareStart()
    {
        _room = Arena;
        WarmupDuration = _room == null ? _legacyWarmup : WarningSeconds;
        if (_room == null) return base.TryPrepareStart();
        var pit = TrapdoorScene!.Instantiate<InkTrapdoor>();
        if (!CanPlace(_room, pit)) { pit.Free(); return false; }
        pit.ZIndex = GroundZIndex; // 核心房地板在 0 层，角色在 2 层。只覆盖这次召唤的墨迹。
        pit.PlayerFallVisualZOffset = PlayerFallVisualZOffset;
        pit.OpenOnReady = false;
        pit.OpenSeconds = WarmupDuration;
        _pit = pit;
        return true;
    }

    public override void _PhysicsProcess(double delta)
    {
        base._PhysicsProcess(delta);
        // InkTrapdoor 在优先级 90 开启红层。上一帧移动来的平台不能被新坑吞掉。
        if (!IsInstanceValid(_pit) || _pit is not { IsOpening: true } pit
            || pit.Progress + (float)delta / pit.OpenSeconds < 1) return;
        if (GroundClear(pit.GlobalPosition, _size))
            foreach (var path in pit.FallbackMarkerPaths)
                if (ClearReturn(pit.GlobalPosition, pit.GetNode<Marker2D>(path).Position)) return;
        Cancel();
    }

    protected override void SpawnEffectAtEnemy(EffectSpawnTiming? timing = null)
    {
        if (_room == null) base.SpawnEffectAtEnemy(timing);
    }

    protected override void OnWarmupStarted()
    {
        base.OnWarmupStarted();
        // 首次进入警戒区可在物理查询回调内起手，推迟到查询结束才注册红黄区。
        if (_pit is not { } pit || _room is not { } room) return;
        Callable.From(() =>
        {
            if (!IsInstanceValid(pit) || _pit != pit) return;
            if (!IsInstanceValid(room) || !room.IsInsideTree() || room.IsQueuedForDeletion())
            {
                RetirePit();
                return;
            }
            room.AddChild(pit);
            pit.Open(); // 先画出边线，完全打开后才启用碰撞。
        }).CallDeferred();
    }

    protected override void OnRecoveryStarted()
    {
        RetirePit();
        base.OnRecoveryStarted();
    }

    protected override void OnAttackFinished()
    {
        RetirePit();
        _room = null;
        base.OnAttackFinished();
    }

    public override void _ExitTree()
    {
        RetirePit();
        base._ExitTree();
    }

    private void RetirePit()
    {
        var pit = _pit;
        _pit = null;
        if (!IsInstanceValid(pit) || pit!.IsQueuedForDeletion()) return;
        if (!pit.IsInsideTree()) { pit.Free(); return; }
        pit.Close();
        // 关闭立即撤销危险层，保留回岸点直到这次坠落结算，包括本体死亡或过渡打断。
        var player = Player;
        var timer = new Timer { WaitTime = Mathf.Max(.1f, pit.CloseSeconds), Autostart = true };
        timer.Timeout += () =>
        {
            if (pit.IsClosed && (!IsInstanceValid(player) || !player!.IsFalling)) pit.QueueFree();
        };
        pit.AddChild(timer);
    }
}
