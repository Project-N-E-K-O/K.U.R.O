using Godot;
using Kuros.Actors.Enemies.Attacks;
using Kuros.Actors.Heroes;
using Kuros.Core;
using Kuros.Core.Events;
using Kuros.Environments;
using Kuros.Managers;

namespace Kuros.Fx;

/// <summary>预警与实浪共用能量弹的落点。只检查本轮锁定玩家脚下的地面，不随传送带位移。</summary>
public partial class RogueCannonFlood : Node2D
{
    [Export(PropertyHint.Range, "0.1,15,0.05")] public float TravelSeconds { get; set; } = 5f;
    [Export(PropertyHint.Range, "0,3,0.05")] public float HoldSeconds { get; set; } = .2f;
    [Export(PropertyHint.Range, "0.05,2,0.05")] public float FadeSeconds { get; set; } = .3f;
    [Export(PropertyHint.Range, "0,100,1")] public int ImpactDamage { get; set; } = 15;
    [Export(PropertyHint.Range, "0,100,1")] public int TickDamage { get; set; } = 6;
    [Export(PropertyHint.Range, "0.1,3,0.05")] public float TickSeconds { get; set; } = .65f;
    [Export(PropertyHint.Range, "0,1200,10")] public float ImpactDistance { get; set; } = 520;
    [Export(PropertyHint.Range, "0.05,1,0.01")] public float ImpactSeconds { get; set; } = .19f;
    [Export(PropertyHint.Range, "0,2500,10")] public float CurrentSpeed { get; set; } = 1180;

    public bool IsReleased => _context != null;
    private bool Landed => IsReleased && _projectile is null;
    public bool IsDangerous => Landed && _elapsed < TravelSeconds + HoldSeconds;
    public float Progress => Landed ? Mathf.Clamp(_elapsed / TravelSeconds, 0, 1) : 0;
    public Vector2 FrontPosition => ToGlobal(Vector2.Right * (_length * Progress));
    public int DamageTicks { get; private set; }
    internal SamplePlayer Target { get; private set; } = null!;

    private AttackContext? _context;
    private EnergyOrbShot? _projectile;
    [Export] public GroundWarning Warning { get; set; } = null!;
    private static readonly StringName WavePhase = "wave_phase";
    private static readonly StringName Amplitude = "crest_amplitude";
    private float _rear, _length, _halfHeight, _elapsed, _charge, _nextTick;
    private bool _carried;

    internal bool Prepare(OverloadRoom room, CannonSalvoTargets targets, SamplePlayer player, float charge)
    {
        if (room.RoomBounds is not { Shape: RectangleShape2D bounds } area
            || Warning?.Material is not ShaderMaterial) return false;
        var origin = targets.FloodImpact ?? room.JarAnchor!;
        if (!IsInstanceValid(origin) || origin.IsQueuedForDeletion() || !room.ContainsPoint(origin.GlobalPosition))
            return false;
        var start = targets.ToLocal(origin.GlobalPosition);
        var axis = targets.ToLocal(targets.FloodLimit!.GlobalPosition) - start;
        if (axis.IsZeroApprox()) return false;
        var basis = targets.GlobalTransform * new Transform2D(axis.Angle(), start);
        Transform = room.GlobalTransform.AffineInverse() * basis;
        // 从实际房间边界求罐后沿。场景偏移、旋转、左右镜像都由锚点变换处理。
        _rear = (basis.AffineInverse() * area.GlobalTransform * bounds.GetRect()).Position.X;
        _length = axis.Length();
        _halfHeight = targets.FloodHalfHeight;
        _charge = Mathf.Max(.01f, charge);
        Warning.Kind = GroundWarning.ShapeKind.Rectangle;
        Warning.Position = Vector2.Right * _rear;
        Warning.Size = new Vector2(_length - _rear, 2 * _halfHeight);
        UpdateSurface();
        Target = player;
        return true;
    }

    internal bool Release(EnergyOrbShot shot)
    {
        if (IsReleased || shot.IsQueuedForDeletion() || shot.AttackContext is not { IsRestricted: false } context
            || !context.InSourceRoom(this) || !context.InSourceRoom(Target)) return false;
        _projectile = shot;
        _context = context;
        EnemyAttackLifetime.Inherit(this, shot);
        _elapsed = 0;
        UpdateSurface();
        return true;
    }

    internal void Land()
    {
        if (_projectile is null || IsQueuedForDeletion() || EnemyAttackLifetime.IsCancelled(this)) return;
        _projectile = null;
        UpdateSurface();
    }

    public override void _PhysicsProcess(double delta)
    {
        if (!IsInstanceValid(Warning) || IsQueuedForDeletion() || EnemyAttackLifetime.IsCancelled(this)) return;
        // 飞行期间只保留完整预警，由弹体实际命中启动扩散。弹体提前被清理时不补喷。
        if (_projectile is not null)
        {
            if (!IsInstanceValid(_projectile) || !_projectile.IsInsideTree() || _projectile.IsQueuedForDeletion())
                QueueFree();
            return;
        }
        _elapsed += (float)delta;
        if (Landed && _elapsed >= TravelSeconds + HoldSeconds + FadeSeconds)
        {
            QueueFree();
            return;
        }
        UpdateSurface();
        if (IsDangerous) ApplyCurrent((float)delta);
    }

    private void UpdateSurface()
    {
        Warning.Progress = IsReleased ? 1 : _elapsed / _charge;
        float fade = Landed ? Mathf.Max(0, _elapsed - TravelSeconds - HoldSeconds) / FadeSeconds : 0;
        Warning.SetInstanceShaderParameter(WavePhase, new Vector4(_elapsed, _length, Landed ? Progress : -1, 1 - fade));
        if (Landed) Warning.SetInstanceShaderParameter(Amplitude, CrestAmplitude);
    }

    // 波幅同时受已走距离和剩余距离约束，保证两侧始终向外，抵达安全线时展平。
    private float CrestAmplitude => Warning.FrontIrregularity * Mathf.Min(.2f * _halfHeight,
        _length * Mathf.Min(.34f * Progress, .6f * (1 - Progress)));

    // 与着色器 flood_crest 同一条曲线。细碎的泡沫和噪声只画在这条线以内。
    public bool Covers(Vector2 worldPoint)
    {
        if (!IsDangerous) return false;
        Vector2 p = ToLocal(worldPoint);
        if (p.X < _rear || p.X > _length || Mathf.Abs(p.Y) > _halfHeight) return false;
        float y = p.Y / (2 * _halfHeight);
        float skew = .77f * p.X / (Mathf.Abs(p.X) + _halfHeight) * (1 - Mathf.Cos(12 * y));
        float crest = .8f * Mathf.Sin(20 * y + skew - .55f * Mathf.Sin(9 * y)) + .2f * Mathf.Sin(35 * y);
        float radius = _length * Progress + CrestAmplitude * crest;
        return p.X * p.X + p.Y * p.Y * (1 - Progress) <= radius * radius;
    }

    private bool InWater() => AttackContext.Live(Target) && Target.AcceptsAttackContact
        && !Target.IsFalling && !Target.InCompanionFlight && Target.CanBeAffected(null)
        && _context!.InSourceRoom(Target) && PlatformCarryPhysics.HasEnabledBodyShape(Target)
        && Covers(PlatformCarryPhysics.CharacterGroundPosition(Target));

    private void ApplyCurrent(float delta)
    {
        if (!InWater())
        {
            _carried = false;
            return;
        }
        Vector2 axis = GlobalTransform.BasisXform(Vector2.Right);
        if (_elapsed >= _nextTick)
        {
            _nextTick = _elapsed + TickSeconds;
            _carried = TryDamage(axis.Normalized());
            if (_carried && DamageTicks++ == 0)
                Target.ApplyKnockbackDisplacement(axis.Normalized(), ImpactDistance, ImpactSeconds);
        }
        // 只有首次命中走受击状态。积液的载流位移与玩家输入分别结算，保留纵向操作和闪避。
        if (!_carried || !InWater() || Target is MainCharacter { IsHitInvincible: true }
            || Target.IgnoreHitStateOnDamage || Target.ActiveImmunities.HasFlag(ImmunityFlags.ForcedMovement))
            return;
        Target.MoveAndCollide(axis * (CurrentSpeed * delta));
    }

    private bool TryDamage(Vector2 direction)
    {
        var source = _context!.Attacker;
        bool valid = IsInstanceValid(source) && source.IsInsideTree() && !source.IsQueuedForDeletion();
        if (DamageTicks == 0 && valid)
            return DamageDispatcher.DealDamage(Target, ImpactDamage, GlobalPosition, source,
                DamageSource.AreaEffect, TargetableFactions.Player, attackDirection: direction, requireAcceptedDamage: true);

        // 后续伤害只对本次接触生效，不重播 Hit，也不让免硬直或延迟结算混入其他招式。
        // 炮台被移除后，离膛时捕获的楼层倍率仍有效。
        int damage = DamageTicks == 0 ? ImpactDamage : TickDamage;
        if (!valid) damage = GameActor.ScaleOutgoingDamage(damage, _context.OutgoingDamageMultiplier);
        bool previous = Target.IgnoreHitStateOnDamage;
        try
        {
            if (DamageTicks > 0) Target.IgnoreHitStateOnDamage = true;
            return Target.TakeDamage(damage, GlobalPosition, valid ? source : null,
                DamageSource.AreaEffect, bypassMergeWindow: true);
        }
        finally
        {
            Target.IgnoreHitStateOnDamage = previous;
        }
    }
}
