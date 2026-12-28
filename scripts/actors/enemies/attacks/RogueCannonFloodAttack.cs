using Godot;
using Kuros.Core;
using Kuros.Fx;

namespace Kuros.Actors.Enemies.Attacks;

/// <summary>翼罐分段反击。炮位负责蓄力，离膛的能量弹落地后触发房间内的液浪。</summary>
public partial class RogueCannonFloodAttack : EnemyAttackTemplate
{
    [Export] public PackedScene? FloodScene { get; set; }
    [Export(PropertyHint.Range, "0.05,3,0.01")] public float FlightTime { get; set; } = .45f;

    private RogueCannonFlood? _wave;
    internal bool Released { get; private set; }
    internal bool FloodActive => HasWave && _wave!.IsReleased;
    private bool HasWave => IsInstanceValid(_wave) && _wave!.IsInsideTree() && !_wave.IsQueuedForDeletion();
    public override bool ContinueOutsidePlayerRange => true;

    private bool CanCharge() =>
        Enemy is EnemyF1RogueAICannon
        {
            CombatProfile: null, IsAIShutdown: false, IsDeadOrDying: false,
            HomeRoom: { JarBroken: false, JarAnchor: { } origin } room,
            WingTargets: { FloodLimit: { } end, FloodHalfHeight: > 0 }
        }
        && IsInstanceValid(room) && !room.IsQueuedForDeletion()
        && IsInstanceValid(origin) && IsInstanceValid(end)
        && !origin.IsQueuedForDeletion() && !end.IsQueuedForDeletion()
        && room.ContainsPoint(origin.GlobalPosition) && room.ContainsPoint(end.GlobalPosition)
        && room.ContainsPoint(Enemy.GlobalPosition) && AttackContext.Live(Player)
        && room.ContainsPoint(Player.GlobalPosition) && AttackContext.SameRoom(Enemy, Player)
        && EffectiveFactions.HasFlag(TargetableFactions.Player) && FloodScene != null;

    protected override bool IsPlayerInDetectionRangeCore() => CanCharge();
    protected override bool CanStartCore() => !HasWave && CanCharge();

    protected override bool TryPrepareStart()
    {
        var cannon = (EnemyF1RogueAICannon)Enemy;
        var room = cannon.HomeRoom!;
        var instance = FloodScene!.Instantiate();
        if (instance is not RogueCannonFlood wave
            || !wave.Prepare(room, cannon.WingTargets!, Player!, WarmupDuration))
        {
            instance.Free();
            return false;
        }
        Released = false;
        WarmupWarningSource = wave;
        _wave = wave;
        room.AddChild(wave);
        return true;
    }

    public override void _PhysicsProcess(double delta)
    {
        if (CurrentPhase == AttackPhase.Warmup && !CanRelease()) Cancel(clearCooldown: true);
    }

    private bool CanRelease() => HasWave && CanCharge() && _wave!.Target == Player
        && _wave.GetParent() == ((EnemyF1RogueAICannon)Enemy).HomeRoom;

    protected override void OnActivePhase()
    {
        if (!CanRelease()) { Cancel(clearCooldown: true); return; }
        base.OnActivePhase();
        // 只有实际离膛才消耗这轮反击。挂点或出手上下文失效时一并取消预警。
        if (!Released) Cancel(clearCooldown: true);
    }

    protected override bool TryResolveEffectSpawnPosition(Node2D effect, AttackEffectEntry? entry,
        ref Vector2 position, ref Node2D? marker)
    {
        if (effect is not EnergyOrbShot shot) return true;
        if (Released || marker == null || CurrentPhase != AttackPhase.Active || !HasWave) return false;
        shot.SetFlood(_wave!.GlobalPosition, FlightTime, _wave);
        return true;
    }

    protected override Node? ResolveEffectParent(AttackEffectEntry? entry, Node2D effect) =>
        effect is EnergyOrbShot ? Player?.GetParent() : base.ResolveEffectParent(entry, effect);

    protected override void OnAttackEffectSpawned(Node2D effect, AttackEffectEntry? entry)
    {
        if (effect is not EnergyOrbShot shot) return;
        if (HasWave && _wave!.Release(shot)) Released = true;
        else shot.QueueFree();
    }

    protected override bool ShouldHoldActivePhase() => FloodActive;

    private void CancelWarning()
    {
        if (HasWave && !_wave!.IsReleased)
        {
            _wave.Hide();
            _wave.QueueFree();
        }
        WarmupWarningSource = null;
    }

    protected override void OnAttackFinished()
    {
        CancelWarning();
        base.OnAttackFinished();
    }

    public override void _ExitTree()
    {
        CancelWarning();
        base._ExitTree();
    }
}
