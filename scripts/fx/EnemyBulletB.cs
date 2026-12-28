using Godot;
using Kuros.Core;

namespace Kuros.Fx;

/// <summary>水平锁向飞弹，伤害查询覆盖每个物理帧的飞行路径，停止后保留视觉拖尾。</summary>
public partial class EnemyBulletB : Node2D, IFacingDirectional, IAttackContextReceiver
{
    [ExportGroup("Movement")]
    [Export(PropertyHint.Range, "50,12000,10")] public float Speed { get; set; } = 5500f;
    [Export(PropertyHint.Range, "0,1,0.01")] public float DragFactor { get; set; } = 0.01f;
    [Export(PropertyHint.Range, "-180,180,1")] public float InitialAngleOffset { get; set; }
    [Export(PropertyHint.Range, "0.05,30,0.05")] public float Duration { get; set; } = 2f;

    [ExportGroup("Targeting")]
    [Export] public bool FacingRight { get; set; } = true;
    [Export(PropertyHint.Range, "0,85,0.5")] public float MaxVerticalTiltDegrees { get; set; } = 7.5f;
    [Export(PropertyHint.Range, "1,12000,1")] public float AimRange { get; set; } = 3000f;
    public GameActor? Attacker { get; set; }
    public AttackContext? AttackContext { get; set; }

    private EnemyBulletBVisual _visual = null!;
    private LaserBeamBDamage _damage = null!;
    private Vector2 _velocity;
    private bool _started;
    private bool _stopped;
    private float _elapsed;
    private float _fadeElapsed;

    public override void _Ready()
    {
        _visual = GetNode<EnemyBulletBVisual>("Visual");
        _damage = GetNode<LaserBeamBDamage>("AttackArea");
        _visual.Hide();
        if (AttackContext == null && Attacker is SampleEnemy enemy)
            AttackContext = AttackContext.Capture(enemy);
        if (AttackContext is { } context)
        {
            Attacker = context.Attacker;
            _damage.ConfigureAttack(context);
        }
        else if (Attacker is SampleEnemy { CombatProfile: not null }) QueueFree();
    }

    public override void _PhysicsProcess(double delta)
    {
        if (IsQueuedForDeletion() || EnemyAttackLifetime.IsCancelled(this) ||
            AttackContext is { IsRestricted: true } context && (context.IsCancelled || !context.Contains(this)))
        {
            QueueFree();
            return;
        }
        float dt = (float)delta;
        if (_stopped)
        {
            _visual.Advance(dt, false);
            _fadeElapsed += dt;
            if (_fadeElapsed >= Mathf.Max(_visual.TrailDuration, 0.01f)) QueueFree();
            return;
        }

        if (!_started)
        {
            _started = true;
            float angle = ResolveAimAngle() + Mathf.DegToRad(InitialAngleOffset);
            _velocity = Vector2.FromAngle(angle) * Speed;
            _visual.Begin();
        }

        float stepTime = Mathf.Min(dt, Mathf.Max(Duration - _elapsed, 0f));
        // 锁定失效时继续沿已发射的轨迹飞行，不从碰撞带改选其他目标。
        Vector2 desiredVelocity = AttackContext is { IsRestricted: true } active && active.ResolveTarget() == null
            ? _velocity : Vector2.FromAngle(ResolveAimAngle()) * Speed;
        float steer = 1f - Mathf.Pow(1f - Mathf.Clamp(DragFactor, 0f, 1f), stepTime * 60f);
        _velocity = _velocity.Lerp(desiredVelocity, steer);
        Vector2 direction = _velocity.Normalized();
        float distance = _velocity.Length() * stepTime;
        Vector2 origin = GlobalPosition;

        bool hit = _damage.Sweep(origin, direction, distance, Attacker, out float reach);
        _damage.UpdateGeometry(origin, direction.Angle(), reach, !hit && stepTime > 0f);
        GlobalPosition += direction * reach;
        _visual.SetDirection(direction);
        _visual.Advance(stepTime, true);
        _elapsed += stepTime;

        if (hit || _elapsed >= Duration)
        {
            _stopped = true;
            _visual.StopEmitting();
            _damage.UpdateGeometry(GlobalPosition, direction.Angle(), 0f, false);
        }
    }

    private float ResolveAimAngle() => _damage.ResolveAngle(
        GlobalPosition, FacingRight, Mathf.Max(AimRange, 1f),
        Mathf.DegToRad(Mathf.Clamp(MaxVerticalTiltDegrees, 0f, 85f)), Attacker);
}
