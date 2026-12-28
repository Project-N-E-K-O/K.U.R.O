using Godot;

namespace Kuros.Actors.Enemies.Attacks;

/// <summary>只用于左翼实例。保留原加权选招，破壳、越线按优先级抢占普通招。</summary>
public partial class CannonGuardAttackController : EnemyF1RogueAITurretAttackController
{
    [Export] public RogueCannonFloodAttack? Flood { get; set; }
    [Export] public RogueCannonFanAttack? Fan { get; set; }

    private int _pending;
    private bool _charging;
    private bool _wasOnBelt;
    private bool _responding;
    private EnemyF1RogueAICannon? Defender => Enemy is EnemyF1RogueAICannon
        { IsDefendingWing: true, IsAIShutdown: false, CombatProfile: null, WingTargets: not null } cannon
            ? cannon : null;

    // 计数只在真正起手时扣除，蓄力中断则归还。已离膛的液浪不占下一轮计数。
    internal void RequestFlood()
    {
        if (Flood == null) return;
        _pending++;
        if (Defender is not { } cannon) return;
        cannon.ConsumeIntercept();
        if (!_charging) ForceQueueNextAttack("ShellBroken");
    }

    public override void _PhysicsProcess(double delta)
    {
        var cannon = Defender;
        bool intercept = cannon?.InterceptPending == true && _pending == 0;
        bool crossing = cannon is { OnBeltRoute: false } && _wasOnBelt;
        _wasOnBelt = cannon?.OnBeltRoute == true;
        // 冷却中再次越线只能停发余弹，不能用来取消正在出手的扇形或近战。
        bool stopSalvo = crossing && (IsAttackRunning("HeavyCannon") || IsAttackRunning("HeavyCannonPro"));
        if (!_charging && (stopSalvo || (intercept && !_responding)))
            ForceQueueNextAttack("BeltCrossed");
        _responding = intercept;
        base._PhysicsProcess(delta);
    }

    protected override bool IsAttackAllowed(EnemyAttackTemplate attack)
    {
        if (Defender is not { } cannon)
            return attack != Flood && base.IsAttackAllowed(attack);
        if (cannon.IsReturning || Flood?.FloodActive == true) return false;
        if (_pending > 0) return attack == Flood;
        if (cannon.InterceptPending && Fan != null) return attack == Fan && cannon.InterceptReady;
        if (attack == Fan || attack == Flood) return false;
        if (cannon.OnBeltRoute && attack is RogueCannonAttack && !cannon.SalvoReady) return false;
        return base.IsAttackAllowed(attack);
    }

    protected override void OnChildAttackStarted(EnemyAttackTemplate attack)
    {
        if (attack == Flood)
        {
            _pending--;
            _charging = true;
        }
        if ((attack == Flood || attack == Fan) && Defender is { } cannon)
        {
            cannon.StopSpacing();
            cannon.ConsumeIntercept();
        }
        base.OnChildAttackStarted(attack);
    }

    protected override void OnAttackFinished()
    {
        if (_charging && Flood?.Released == false) _pending++;
        _charging = false;
        base.OnAttackFinished();
    }
}
