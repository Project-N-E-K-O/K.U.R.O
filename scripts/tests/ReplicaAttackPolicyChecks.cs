#if DEBUG
using System.Linq;
using System.Threading.Tasks;
using Godot;
using Kuros.Actors.Enemies.Attacks;
using Kuros.Builds.BuildCore;
using Kuros.Builds.Replica;
using Kuros.Managers;

public partial class ReplicaCoreProbe
{
    private async Task AttackPolicyChecks(Node2D room, Node2D other, SamplePlayer player, ReplicaCoreEffect core)
    {
        var manager = BuildSelectionManager.Instance;
        void Pick(int n)
        {
            var card = manager.FindEffectById($"BuildReplica_C_{n:000}");
            Check(card != null && manager.DebugPick(player, manager.EffectPool.IndexOf(card))
                && player.EffectController.GetEffect(card.EffectId) != null, $"C{n:000} via build manager");
        }
        var models = core.Catalog!.Models.Where(m => m.Scannable).ToArray();
        Check(models.Length == 15 && models.All(m => !m.SignatureAttackPath.IsEmpty),
            "all 15 field models have opening attacks");
        var guard = models.Single(m => m.EnemyScene.ResourcePath.EndsWith("/Enemy_Normal_guard3.tscn"));
        Aim(player, new(-400, 0));
        Pick(5);
        core.State.Sample = guard;
        // 常规加权完全偏向开枪，验证预载仍能优先投弹。测试节点改动不回写原场景。
        void PreferShot(Node node)
        {
            if (node is SampleEnemy { CombatProfile: not null } ally &&
                ally.GetNodeOrNull<EnemyThrowAttack>(guard.SignatureAttackPath) is { } bomb)
                bomb.SetMeta("attack_weight", 0f);
        }
        GetTree().NodeAdded += PreferShot;
        try { await Key(32); }
        finally { GetTree().NodeAdded -= PreferShot; }
        var gunner = (SampleEnemy)core.Projection!;
        var grenade = gunner.GetNode<EnemyThrowAttack>(guard.SignatureAttackPath);
        var controller = (EnemyAttackController)grenade.GetParent();
        var bullet = controller.GetChildren().OfType<EnemySimpleMeleeAttack>().Single();
        var remote = Guard(other, new(200, 0));
        await Frames(25);
        Check(!controller.IsRunning && gunner.CombatTarget == null && !grenade.IsOnCooldown
             && controller.GetAttackWeights()[grenade.Name] == 0,
             "no cross-room opening, ordinary weighted roll excludes bomb");
        var enemy = Guard(room, new(200, 0));
        for (int i = 0; i < 60 && !controller.IsRunning; i++) await Frames();
        Check(grenade.IsRunning && !bullet.IsRunning && gunner.CombatTarget == enemy,
            "C005 legal first opportunity chooses Guard3 bomb instead of weighted shot");
        Pick(7);
        Check(Mathf.IsEqualApprox(grenade.GetCooldown(), 10f) && grenade.ActionRate == 1f, "C007 waits for next deployment");
        await Key();
        await Frames(60);
        core.State.Battery = 1;
        // 本次与初次部署相反，入场前已有合法敌人；沿用偏向开枪的权重以排除随机选中投弹。
        GetTree().NodeAdded += PreferShot;
        try { await Key(32); }
        finally { GetTree().NodeAdded -= PreferShot; }
        gunner = (SampleEnemy)core.Projection!;
        grenade = gunner.GetNode<EnemyThrowAttack>(guard.SignatureAttackPath);
        controller = (EnemyAttackController)grenade.GetParent();
        bullet = controller.GetChildren().OfType<EnemySimpleMeleeAttack>().Single();
        for (int i = 0; i < 60 && !controller.IsRunning; i++) await Frames();
        Check(grenade.IsRunning && gunner.CombatTarget == enemy && controller.GetAttackWeights()[grenade.Name] == 0,
            "preexisting target gets an immediate signature despite ordinary queue weights");
        Check(Mathf.IsEqualApprox(grenade.GetCooldown(), 5f) && Mathf.IsEqualApprox(bullet.GetCooldown(), .5f),
            "reopen has half cooldowns");
        var native = remote.GetNode<EnemyThrowAttack>(guard.SignatureAttackPath);
        Check(Mathf.IsEqualApprox(native.GetCooldown(), 10f) && native.ActionRate == 1 && grenade.ActionRate == 1.5f
            && grenade.WarmupDuration == native.WarmupDuration
            && grenade.ActiveDuration == native.ActiveDuration && grenade.RecoveryDuration == native.RecoveryDuration,
            "ordinary Guard3 and cast durations unchanged");
        for (int i = 0; i < 170 && grenade.IsRunning; i++) await Frames();
        Check(grenade.CooldownRemaining is > 4.9f and <= 5.01f &&
            controller.InterAttackDelayRemaining is > .21f and <= .251f,
            $"C007 actual timers after natural finish: {grenade.CooldownRemaining}, {controller.InterAttackDelayRemaining}");
        for (int i = 0; i < 40 && !controller.IsRunning; i++) await Frames();
        Check(bullet.IsRunning && grenade.IsOnCooldown, "ordinary shot follows, no repeated forced opening");
        await Key();
        enemy.QueueFree();
        remote.QueueFree();
        await Frames(60);

        // 投掷招式额外检查 AttackTimer，普通开枪仍满足起手条件。不可强行投掷，也不可等待整段计时。
        core.State.Battery = 1;
        await Key(32);
        gunner = (SampleEnemy)core.Projection!;
        gunner.AttackTimer = 10f;
        gunner.FlipFacing(true);
        grenade = gunner.GetNode<EnemyThrowAttack>(guard.SignatureAttackPath);
        controller = (EnemyAttackController)grenade.GetParent();
        bullet = controller.GetChildren().OfType<EnemySimpleMeleeAttack>().Single();
        enemy = Guard(room, new(200, 0));
        for (int i = 0; i < 60 && !controller.IsRunning; i++) await Frames();
        Check(gunner.AttackTimer > 0 && bullet.IsRunning && !grenade.IsRunning,
            "blocked opening falls back to available ordinary attack without delay");
        await Key();
        enemy.QueueFree();
        await Frames(60);

        // 按实际目录逐个部署，验证模板解析、实例归属和冷却，不假设所有型号均有相同的出招条件。
        foreach (var model in models)
        {
            core.State.Sample = model;
            core.State.Battery = 1;
            await Key(32);
            var projection = (SampleEnemy)core.Projection!;
            var opener = projection.GetNodeOrNull<EnemyAttackTemplate>(model.SignatureAttackPath);
            Check(opener != null && opener.GetParent() is EnemyAttackController
                && Mathf.IsEqualApprox(opener.GetCooldown(), projection.AttackCooldown * opener.CooldownDurationMultiplier * .5f)
                && !opener.IsRunning, $"{model.Label} configured opener on live projection, waits without a target");
            await Key();
            await Frames(60);
        }
        manager.ClearBuildState();
    }
}
#endif
