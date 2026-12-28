using Godot;
using Kuros.Core;
using Kuros.Managers;

namespace Kuros.Actors.Enemies.Attacks;

/// <summary>装甲阶段的贴身反击。锁定一次滑行方向，不占用过载的房门或次数。</summary>
public partial class RogueAIEvadeAttack : EnemyAttackTemplate
{
    [Export] public RailChaseMovement? Driver { get; set; }
    [Export(PropertyHint.Range, "50,1600,10")] public float TriggerDistance { get; set; } = 480;
    [Export(PropertyHint.Range, "0.1,4,0.05")] public float ContactSeconds { get; set; } = .7f;
    [Export(PropertyHint.Range, "100,2200,10")] public float Travel { get; set; } = 760;
    [Export(PropertyHint.Range, "0,800,10")] public float WallMargin { get; set; } = 330;
    [Export(PropertyHint.Range, "0,1,0.01")] public float FirstShotFraction { get; set; } = .52f;
    [Export(PropertyHint.Range, "0,1,0.01")] public float SecondShotFraction { get; set; } = .86f;
    [Export] public Color WarningColor { get; set; } = new("ffb43d");
    [Export] public float ArrowSize { get; set; } = 68;

    private OverloadRoom? _room;
    private SamplePlayer? _target;
    private Line2D? _arrow;
    private float _pressed, _startX, _endX, _elapsed;
    private int _shots;

    private bool Armored => Enemy is EnemyF1RogueAIPart2 { CombatProfile: null, CanEvade: true };
    private bool InReach => Armored && Player is { IsFalling: false } player && AttackContext.Live(player)
        && Enemy.GlobalPosition.DistanceSquaredTo(player.GlobalPosition) <= TriggerDistance * TriggerDistance;

    private bool FindRoute(out float end)
    {
        end = 0;
        if (_pressed < ContactSeconds || !InReach || !IsInstanceValid(Driver)
            || SlideRailMount.FindFor(Enemy) is not { IsResolved: true, CarriageAxis: SlideRailMount.RailAxis.X } rail
            || OverloadRoom.FindAt(Enemy) is not { } room || !room.ContainsPoint(Player!.GlobalPosition))
            return false;
        var bounds = room.WorldBounds;
        float x = Enemy.GlobalPosition.X;
        float left = Mathf.Max(rail.CarriageLo, bounds.Position.X + WallMargin);
        float right = Mathf.Min(rail.CarriageHi, bounds.End.X - WallMargin);
        float direction = Enemy.AimPosition.X < x ? 1 : -1;
        float available = direction > 0 ? right - x : x - left;
        // 靠墙时向有空间的一端穿过玩家，必须能在预告方向上拉开距离。
        if (available < Travel && (direction > 0 ? x - left : right - x) > available)
            direction = -direction;
        if (left >= right) return false;
        end = Mathf.Clamp(x + direction * Travel, left, right);
        return Mathf.Abs(end - x) >= TriggerDistance;
    }

    protected override bool IsPlayerInDetectionRangeCore() => FindRoute(out _);
    protected override bool CanStartCore() => FindRoute(out _) && base.CanStartCore();

    protected override bool TryPrepareStart()
    {
        if (!FindRoute(out _endX)) return false;
        _room = OverloadRoom.FindAt(Enemy);
        _target = Player;
        _startX = Enemy.GlobalPosition.X;
        return _room != null;
    }

    protected override void OnWarmupStarted()
    {
        base.OnWarmupStarted();
        _pressed = _elapsed = _shots = 0;
        Driver!.ExternalDrive = true;
        _arrow = new Line2D
        {
            Width = ArrowSize * .27f, DefaultColor = WarningColor, ZIndex = 6,
            JointMode = Line2D.LineJointMode.Round, BeginCapMode = Line2D.LineCapMode.Round,
            EndCapMode = Line2D.LineCapMode.Round, TopLevel = true
        };
        _room!.AddChild(_arrow);
        _arrow.GlobalPosition = Enemy.GlobalPosition;
        var tip = Vector2.Right * (_endX - _startX);
        var back = tip - tip.Normalized() * ArrowSize;
        _arrow.Points = [tip * .4f, tip, back + Vector2.Up * ArrowSize, tip, back + Vector2.Down * ArrowSize];
    }

    protected override void OnActivePhase()
    {
        base.OnActivePhase();
        ClearArrow();
    }

    public override void _PhysicsProcess(double delta)
    {
        if (!IsRunning)
        {
            _pressed = !IsOnCooldown && InReach && Enemy.IsPlayerWithinDetectionRange()
                ? _pressed + (float)delta : 0;
            return;
        }
        if (!Armored || !IsInstanceValid(Driver) || !IsInstanceValid(_room) || _room!.IsQueuedForDeletion()
            || !AttackContext.Live(_target) || _target!.IsFalling || _target != Enemy.CombatTarget
            || !_room.ContainsPoint(_target.GlobalPosition) || !_room.ContainsPoint(Enemy.GlobalPosition))
        {
            Cancel();
            return;
        }
        if (CurrentPhase != AttackPhase.Active || delta <= 0) return;
        float time = (float)delta;
        _elapsed += time;
        float t = Mathf.Min(1, _elapsed / Mathf.Max(ActiveDuration, .01f));
        // EnemyAttackState 每帧统一移动一次。速度只覆盖本次移到目标位置所需的差值。
        Enemy.Velocity = Vector2.Right * ((Mathf.Lerp(_startX, _endX, t) - Enemy.GlobalPosition.X) / time);
        while (_shots < 2 && t >= (_shots == 0 ? FirstShotFraction : SecondShotFraction))
        {
            _shots++;
            SpawnEffectAtEnemy(EffectSpawnTiming.OnAnimationHit);
        }
    }

    protected override void OnRecoveryStarted()
    {
        Enemy.Velocity = Vector2.Zero;
        base.OnRecoveryStarted();
    }

    private void ClearArrow()
    {
        if (IsInstanceValid(_arrow)) _arrow!.QueueFree();
        _arrow = null;
    }

    private void Release()
    {
        ClearArrow();
        if (_room == null) return;
        if (IsInstanceValid(Driver)) Driver!.ExternalDrive = false;
        if (IsInstanceValid(Enemy)) Enemy.Velocity = Vector2.Zero;
        _target = null;
        _room = null;
    }

    protected override void OnAttackFinished()
    {
        Release();
        base.OnAttackFinished();
    }

    public override void _ExitTree()
    {
        Release();
        base._ExitTree();
    }
}
