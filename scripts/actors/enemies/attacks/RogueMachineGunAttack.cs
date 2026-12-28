using Godot;

namespace Kuros.Actors.Enemies.Attacks;

/// <summary>每个动画 hit 沿炮口朝向发射，初始方向和弱追踪交给 EnergyBullet。</summary>
public partial class RogueMachineGunAttack : EnemyF1RogueAITurretSimpleMeleeAttack
{
    /// <summary>为 0 时沿用弹体资源的速度。</summary>
    [Export(PropertyHint.Range, "0,4000,10")] public float ShotSpeed { get; set; }

    protected override bool TryResolveEffectSpawnPosition(Node2D effect, AttackEffectEntry? entry,
        ref Vector2 position, ref Node2D? marker)
    {
        if (effect is not EnergyBullet bullet || Enemy.CombatProfile != null) return true;
        if (!CanFire) return false;
        if (ShotSpeed > 0) bullet.Speed = ShotSpeed;
        return true;
    }
}
