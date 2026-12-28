#if DEBUG
using System.Linq;
using System.Threading.Tasks;
using Godot;
using Kuros.Actors.Enemies.Attacks;
using Kuros.Builds.BuildCore;
using Kuros.Core;
using Kuros.Core.Events;
using Kuros.Managers;

public partial class ReplicaCoreProbe
{
    private async Task DamageChecks(Node2D room, Node2D other, SamplePlayer player, ReplicaCoreEffect core)
    {
        var manager = BuildSelectionManager.Instance;
        foreach (string id in new[] { "BuildReplica_C_001", "BuildReplica_C_004" })
        {
            var card = manager.FindEffectById(id);
            Check(card != null && manager.DebugPick(player, manager.EffectPool.IndexOf(card)), $"selected {id}");
        }

        // 仅固定出招时刻，保留角色、招式、物理、派生物和核心的真实时钟。
        async Task<SampleEnemy> Deploy(string model)
        {
            Aim(player, Vector2.Up * 250);
            var copy = await Summon(room, player, core, model);
            copy.StateMachine.ProcessMode = ProcessModeEnum.Disabled;
            foreach (var movement in copy.GetChildren().OfType<EnemyChaseMovement>())
                movement.ProcessMode = ProcessModeEnum.Disabled;
            copy.FlipFacing(true);
            return copy;
        }
        void Strike<T>(SampleEnemy replica) where T : EnemyAttackTemplate
        {
            var move = replica.FindChildren("*", "", true, false).OfType<T>().Single();
            Check(move.TryStart(), $"C001 starts {move.AttackName}");
            move.Tick(move.WarmupDuration + .001);
            move.TriggerAnimationHit();
            move.Tick(move.ActiveDuration + .001);
            move.Tick(move.RecoveryDuration + .001);
            move.Cancel(clearCooldown: true);
        }

        var fighter = await Deploy("Normal_guard1");
        var foe = Guard(room, fighter.GlobalPosition + Vector2.Right * 130);
        foe.DamageMergeWindow = 0;
        await Frames(4);
        var profile = fighter.CombatProfile!;
        profile.SetTarget(foe);
        Check(profile.DamageMultiplier is > 1.31f and <= 1.4f, $"C001 free first scan, scale {profile.DamageMultiplier}");
        int health = foe.CurrentHealth;
        Strike<EnemySimpleMeleeAttack>(fighter);
        Check(health - foe.CurrentHealth is 16 or 17, $"C001 boosted guard1 punch once: {health - foe.CurrentHealth}");

        // 校准扫描入口由核心用例验证。这里模拟同型号已完成两次校准。
        core.State.Calibrations = 2;
        await Frames(120);
        Check(profile.DamageMultiplier is > 1.41f and <= 1.5f, $"C001 half-time + C004 additive, scale {profile.DamageMultiplier}");
        await Frames(121);
        Check(Mathf.IsEqualApprox(profile.DamageMultiplier, 1.3f), "C001 expires, C004 remains");
        var context = AttackContext.Capture(fighter)!;
        health = foe.CurrentHealth;
        Check(context.TryDamage(foe, 100, fighter.GlobalPosition, DamageSource.MeleeContact)
            && foe.CurrentHealth == health - 130, "calibrated contact exactly once");
        Check(!context.TryDamage(player, 100, fighter.GlobalPosition) && !context.TryDamage(fighter, 100, fighter.GlobalPosition),
            "calibration does not grant self or owner damage");
        health = foe.CurrentHealth;
        Check(foe.TakeDamage(100, player.GlobalPosition, player) && foe.CurrentHealth == health - 100,
            "owner damage stays independent");
        foe.QueueFree();
        await Key();
        core.State.Battery = 1;

        var gunner = await Deploy("Normal_guard3");
        Check(core.State.Calibrations == 0, "new scan resets calibrations");
        core.State.Calibrations = 1;
        var victim = Guard(room, gunner.GlobalPosition + new Vector2(1080, 110));
        victim.DamageMergeWindow = 0;
        var foreign = Guard(other, victim.GlobalPosition);
        await Frames(150);
        gunner.CombatProfile!.SetTarget(victim);
        Check(gunner.CombatProfile.DamageMultiplier > 1.25f, "C001 active while projectile launches");
        EnemyThrowProjectile? flight = null;
        void Track(Node node)
        {
            if (node is EnemyThrowProjectile projectile && projectile.Attacker == gunner) flight = projectile;
        }
        GetTree().NodeAdded += Track;
        try { Strike<EnemyThrowAttack>(gunner); }
        finally { GetTree().NodeAdded -= Track; }
        Check(flight != null, "guard3 launches a real grenade");
        victim.GlobalPosition = foreign.GlobalPosition = flight!.TargetPosition;
        GameActor? source = null;
        victim.DamageTakenDetailed += (_, _, attacker) => source = attacker;
        await Frames(180);
        Check(victim.CurrentHealth == victim.MaxHealth - 69 && source == gunner &&
            foreign.CurrentHealth == foreign.MaxHealth && player.CurrentHealth == player.MaxHealth,
            $"60-point delayed explosion uses impact C004 only, loss {victim.MaxHealth - victim.CurrentHealth}");
        victim.GlobalPosition = gunner.GlobalPosition + new Vector2(1080, 110);
        await Frames(4);
        health = victim.CurrentHealth;
        Strike<EnemySimpleMeleeAttack>(gunner);
        await Frames(45);
        Check(health - victim.CurrentHealth == 17, $"calibrated bullet 15 -> {health - victim.CurrentHealth}");
        await Key();
        manager.ClearBuildState();
    }
}
#endif
