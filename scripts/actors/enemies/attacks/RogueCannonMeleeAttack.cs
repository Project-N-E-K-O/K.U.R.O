using Godot;
using Kuros.Core;

namespace Kuros.Actors.Enemies.Attacks;

/// <summary>沿滑轨逼近，挥击前停稳。沿用炮台近战的受击区、Spine 命中帧和击退。</summary>
public partial class RogueCannonMeleeAttack : EnemyF1RogueAITurretMeleeAttack
{
    [ExportGroup("Warmup Approach")]
    [Export(PropertyHint.Range, "0,5000,50")] public float ApproachSpeed { get; set; } = 2500;
    [Export(PropertyHint.Range, "100,40000,100")] public float ApproachAcceleration { get; set; } = 11500;
    [Export(PropertyHint.Range, "100,40000,100")] public float ApproachDeceleration { get; set; } = 11000;
    [Export(PropertyHint.Range, "0,1000,10")] public float StopDistance { get; set; } = 400;
    [Export(PropertyHint.Range, "0,1,0.01")] public float SettleSeconds { get; set; } = .2f;

    private SamplePlayer? _target;
    private Vector2 _speed;

    protected override void OnWarmupStarted()
    {
        base.OnWarmupStarted();
        if (Enemy is EnemyF1RogueAICannon { CombatProfile: null, MeleeRail: not null } cannon
            && Enemy.CombatTarget is SamplePlayer player)
        {
            cannon.StopSpacing();
            _target = player;
        }
    }

    public override void _PhysicsProcess(double delta)
    {
        if (_target == null) return;
        float remaining = WarmupRemaining - SettleSeconds;
        if (remaining <= 0 || Enemy is not EnemyF1RogueAICannon { MeleeRail: { } rail, HasLiveContact: true }
            || !IsInstanceValid(rail) || !AttackContext.Live(_target) || Enemy.CombatTarget != _target
            || _target.IsFalling || !AttackContext.SameRoom(Enemy, _target))
        {
            StopApproach();
            return;
        }

        float facing = Enemy.FacingRight ? 1 : -1;
        var offset = _target.GlobalPosition - Enemy.GlobalPosition;
        if (offset.X * facing < 0)
        {
            StopApproach();
            return;
        }

        // 只向前补距离。以时间和剩余路程中更早的制动点为准，保留最后的闪避窗口。
        float dt = (float)delta * ActionRate;
        if (dt <= 0) return;
        float gap = offset.X * facing;
        offset.X = facing * Mathf.Max(0, gap - StopDistance);
        float brakeStep = ApproachDeceleration * dt;
        float limit = Mathf.Min(ApproachSpeed, ApproachDeceleration * remaining);
        float braking = Mathf.Sqrt(brakeStep * brakeStep + 2 * ApproachDeceleration * offset.Length()) - brakeStep;
        var desired = offset.Normalized() * Mathf.Min(limit, braking);
        float dv = _speed.Dot(desired - _speed) < 0 ? brakeStep : ApproachAcceleration * dt;
        _speed = _speed.MoveToward(desired, dv).LimitLength(limit);

        // 目标间距只用于规划制动。玩家突然贴近时允许滑行，真正到玩家脚下才限位。
        var step = _speed * dt;
        step.X = facing * Mathf.Clamp(step.X * facing, 0, gap);
        _speed = step / dt;
        // 横轴仅由 EnemyAttackState 提交一次，纵轴由滑槽执行并保留轮子受阻和行程限制。
        Enemy.Velocity = Vector2.Right * (step.X / (float)delta);
        rail.SetTargetInTime(rail.CurrentRailCoordinate + step.Y, (float)delta);
    }

    private void StopApproach()
    {
        if (_target == null) return;
        _target = null;
        _speed = Vector2.Zero;
        Enemy.Velocity = Vector2.Zero;
        if (Enemy is EnemyF1RogueAICannon { MeleeRail: { } rail } && IsInstanceValid(rail))
            rail.SetTarget(rail.CurrentRailCoordinate);
    }

    protected override void OnActivePhase()
    {
        StopApproach();
        base.OnActivePhase();
    }

    protected override void OnAttackFinished()
    {
        StopApproach();
        base.OnAttackFinished();
    }
}
