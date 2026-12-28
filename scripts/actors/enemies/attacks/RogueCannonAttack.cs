using Godot;
using Kuros.Core;

namespace Kuros.Actors.Enemies.Attacks;

/// <summary>核心与罐旁继续直射。守翼时按配置的顺序逐发抛射，每发复用模板的出膛锚点、权限与清理登记。</summary>
public partial class RogueCannonAttack : EnemyF1RogueAITurretSimpleMeleeAttack
{
    [Export] public PackedScene? SalvoImpact { get; set; }
    [Export] public PackedScene? LandingWarning { get; set; }
    [Export(PropertyHint.Range, "0.05,2,0.01")] public float ShotInterval { get; set; } = .48f;
    [Export(PropertyHint.Range, "0.1,3,0.01")] public float FlightTime { get; set; } = .95f;
    [Export(PropertyHint.Range, "0,2000,10")] public float ArcHeight { get; set; } = 800f;
    [Export(PropertyHint.Range, "0,2,0.01")] public float DirectWarning { get; set; } = .55f;
    [Export(PropertyHint.Range, "0.1,4,0.05")] public float SalvoWarmup { get; set; } = 1.2f;
    [Export] public bool CrossBounce { get; set; }

    private Marker2D[] _salvo = [];
    private int _next;
    private float _elapsed;
    private float _directWarmup;

    protected override void OnAttackStarted()
    {
        _next = 0;
        _elapsed = 0;
        _salvo = [];
        _directWarmup = WarmupDuration;
        if (Enemy is EnemyF1RogueAICannon { CombatProfile: null, IsDefendingWing: true,
                OnBeltRoute: true, WingTargets: { } targets } cannon
            && Enemy.CombatTarget is { } player && SalvoImpact != null)
        {
            _salvo = targets.Snapshot(player.GlobalPosition);
            if (_salvo.Length > 0)
            {
                WarmupDuration = SalvoWarmup;
                cannon.BeginWingSalvo();
            }
        }
        base.OnAttackStarted();
    }

    public override void _PhysicsProcess(double delta)
    {
        base._PhysicsProcess(delta);
        if (CurrentPhase != AttackPhase.Active || _next >= _salvo.Length) return;
        _elapsed += (float)delta;
        if (!CanFire || Enemy is not EnemyF1RogueAICannon { IsDefendingWing: true, OnBeltRoute: true })
        {
            _next = _salvo.Length;
            return;
        }
        // 第一发由模板在进入 Active 的当帧发出。长帧不补发成一团。
        if (_elapsed >= _next * Mathf.Max(.05f, ShotInterval))
            SpawnEffectAtEnemy(EffectSpawnTiming.OnActive);
    }

    protected override bool ShouldHoldActivePhase() => _next < _salvo.Length;

    protected override void SpawnEffectAtEnemy(EffectSpawnTiming? timing = null)
    {
        base.SpawnEffectAtEnemy(timing);
        if (timing == EffectSpawnTiming.OnActive && _next < _salvo.Length) _next++;
    }

    protected override bool TryResolveEffectSpawnPosition(Node2D effect, AttackEffectEntry? entry,
        ref Vector2 position, ref Node2D? marker)
    {
        if (effect is not EnergyOrbShot shot || Enemy.CombatProfile != null) return true;
        if (!CanFire) return false;
        shot.LandingIndicatorPrefab = LandingWarning;
        if (_salvo.Length == 0)
        {
            shot.MinimumWarning = DirectWarning;
            shot.AllowCloseTarget = Enemy is EnemyF1RogueAICannon { IsDefendingWing: true, WingTargets: not null };
            if (CrossBounce && SalvoImpact != null) shot.EnableCrossBounce(SalvoImpact);
            return true;
        }
        if (_next >= _salvo.Length || SalvoImpact == null || Enemy is not EnemyF1RogueAICannon { IsDefendingWing: true, OnBeltRoute: true }
            || !AttackContext.SameRoom(Enemy, _salvo[_next])) return false;
        shot.SetArc(_salvo[_next].GlobalPosition, FlightTime, ArcHeight, SalvoImpact);
        return true;
    }

    protected override void OnAttackFinished()
    {
        _salvo = [];
        WarmupDuration = _directWarmup;
        base.OnAttackFinished();
    }
}
