using Godot;
using Kuros.Core;

namespace Kuros.Actors.Enemies.Attacks;

/// <summary>炮口向前弹跳两次，强化时追加上下两路。只有落地后的液池造成伤害。</summary>
public partial class RogueCannonFanAttack : EnemyF1RogueAITurretSimpleMeleeAttack
{
    [Export] public EnemyEmpowerController? EmpowerController { get; set; }
    [Export] public PackedScene? SalvoImpact { get; set; }
    [Export] public Vector2 FirstHop { get; set; } = new(1820, 380);
    [Export] public Vector2 SecondHop { get; set; } = new(650, 240);
    [Export(PropertyHint.Range, "0,4000,50")] public float MinRange { get; set; } = 1200;
    [Export(PropertyHint.Range, "0,1000,10")] public float TargetMargin { get; set; } = 240;

    private Vector2 _origin, _first, _second;
    private int _spread, _lane;
    private bool Empowered => EmpowerController?.IsEmpowered == true;
    internal override bool UsesHeavyFireSlot => HeavyFire && Empowered;

    private bool HasTarget => Enemy is EnemyF1RogueAICannon { CombatProfile: null, IsReturning: false }
        && Player is { IsFalling: false } player && AttackContext.Live(player) && CanFire;

    protected override bool IsPlayerInDetectionRangeCore()
    {
        if (SalvoImpact == null || !HasTarget) return false;
        // 罐前拦截由守翼控制器抢占，越线后跑动不能取消已锁定的迎击。
        if (Enemy is EnemyF1RogueAICannon { InterceptReady: true }) return true;
        var offset = Enemy.AimPosition - Enemy.GlobalPosition;
        float distance = Enemy.FacingRight ? offset.X : -offset.X;
        // 轨道先对齐中路再起手，避免刚进房就把两路打进墙里。
        return distance >= MinRange && distance <= FirstHop.X + SecondHop.X + TargetMargin
            && Mathf.Abs(offset.Y) <= TargetMargin;
    }

    protected override bool CanStartCore() => IsPlayerInDetectionRangeCore() && base.CanStartCore();

    protected override void OnWarmupStarted()
    {
        var cannon = (EnemyF1RogueAICannon)Enemy;
        _origin = cannon.GlobalPosition;
        _spread = Empowered ? 1 : 0;
        // 守罐时保留固定落点。平时按起手距离缩短首跳，避免弹过身前的目标。
        float x = cannon.InterceptReady ? FirstHop.X
            : Mathf.Min(FirstHop.X, Mathf.Abs(cannon.AimPosition.X - _origin.X));
        int facing = cannon.FacingRight ? 1 : -1;
        _first = new Vector2(facing * x, FirstHop.Y);
        _second = _first + new Vector2(facing * SecondHop.X, SecondHop.Y);
        base.OnWarmupStarted();
    }

    protected override void OnActivePhase()
    {
        if (!HasTarget) { Cancel(); return; }
        base.OnActivePhase();
    }

    protected override void SpawnEffectAtEnemy(EffectSpawnTiming? timing = null)
    {
        if (timing != EffectSpawnTiming.OnActive) { base.SpawnEffectAtEnemy(timing); return; }
        for (_lane = -_spread; _lane <= _spread; ++_lane) base.SpawnEffectAtEnemy(timing);
    }

    private Vector2 Landing(Vector2 offset) => _origin + new Vector2(offset.X, _lane * offset.Y);

    protected override bool TryResolveEffectSpawnPosition(Node2D effect, AttackEffectEntry? entry,
        ref Vector2 position, ref Node2D? marker)
    {
        if (effect is not EnergyOrbShot shot) return true;
        if (marker == null || SalvoImpact == null || !HasTarget) return false;
        shot.SetBounce(Landing(_first), SalvoImpact, Landing(_second));
        return true;
    }
}
