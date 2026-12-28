#if DEBUG
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using Kuros.Actors.Enemies;
using Kuros.Actors.Enemies.Attacks;
using Kuros.Builds.BuildCore;
using Kuros.Builds.Replica;
using Kuros.Fx;
using Kuros.Managers;

public partial class ReplicaCoreProbe
{
    // 只固定本次投影的选招权重。部署、AI、Spine、发射物和伤害走正式入口。
    private async Task<SampleEnemy> DeployForRateCheck(SamplePlayer player, ReplicaCoreEffect core,
        ReplicaModel model, string move, bool clearLane = false)
    {
        core.State.Sample = model;
        core.State.Battery = 1;
        // 冲刺测试朝远离玩家的方向部署，避免玩家自身脚底挡在路径中。
        Aim(player, new(clearLane ? 400 : -400, 0));
        void SelectMove(Node node)
        {
            if (node is not SampleEnemy { CombatProfile: not null } ally) return;
            foreach (var controller in ally.FindChildren("*", "", true, false).OfType<EnemyAttackController>())
                foreach (var attack in controller.GetChildren().OfType<EnemyAttackTemplate>())
                    attack.SetMeta("attack_weight", attack.Name == move ? 100f : 0f);
        }
        GetTree().NodeAdded += SelectMove;
        try { await Key(32); }
        finally { GetTree().NodeAdded -= SelectMove; }
        return core.Projection as SampleEnemy ?? throw new InvalidOperationException($"Failed to deploy {model}");
    }

    private async Task OverdriveChecks(Node2D room, SamplePlayer player, ReplicaCoreEffect core)
    {
        var manager = BuildSelectionManager.Instance;
        void Pick(string id)
        {
            var card = manager.FindEffectById("BuildReplica_" + id)!;
            Check(manager.DebugPick(player, manager.EffectPool.IndexOf(card)), $"equip {id}");
        }
        var original = new Dictionary<ReplicaModel, CastSample>();
        foreach (bool fast in new[] { false, true })
        {
            if (fast) Pick("C_007");
            foreach (int id in new[] { 1, 3 })
                await BasicRateCheck(room, player, core, id, fast);
            foreach (var model in core.Catalog!.Models.Where(m => m.Scannable))
            {
                var cast = await ObserveSignature(room, player, core, model, fast);
                if (!fast) { original.Add(model, cast); continue; }
                var normal = original[model];
                Check(Math.Abs(cast.Warmup - normal.Warmup / 1.5f) <= 2 &&
                    (normal.Grab > 0 || Math.Abs(cast.Total - normal.Total / 1.5f) <= 3) &&
                    cast.Spawns == normal.Spawns,
                    $"{model.Label} accelerated windup {normal.Warmup} -> {cast.Warmup}, " +
                    $"total {normal.Total} -> {cast.Total}, emissions {normal.Spawns} -> {cast.Spawns}");
                if (normal.Grab > 0)
                    Check(Math.Abs(normal.Grab - cast.Grab) <= 1 && cast.Hits == normal.Hits && cast.Hits > 1,
                        $"grab unchanged {normal.Grab}/{cast.Grab} ticks, {normal.Hits}/{cast.Hits} hits");
            }
        }
        await StopVolleyCheck(room, player, core);
        Pick("C_006");
        Pick("A_006");
        await ResidualRateCheck(room, player, core);
        manager.ClearBuildState();
    }

    private async Task BasicRateCheck(Node2D room, SamplePlayer player, ReplicaCoreEffect core, int id, bool fast)
    {
        var model = core.Catalog!.Models.Single(m => m.EnemyScene.ResourcePath.EndsWith($"/Enemy_Normal_guard{id}.tscn"));
        var ally = await DeployForRateCheck(player, core, model, "SimpleMeleeAttack");
        var atk = ally.FindChildren("*", "", true, false).OfType<EnemySimpleMeleeAttack>().Single();
        var sprite = ally.ResolveSpineSprite()!;
        long start = -1, signalFrame = -1, damageFrame = -1, shotFrame = -1;
        int hits = 0, damage = 0, shots = 0;
        long Frame() => (long)Engine.GetPhysicsFrames() - start;
        var hit = Callable.From<int,string>((_, name) => { if (name == "attack") signalFrame = Frame(); });
        sprite.Connect("hit_received", hit);
        FollowAndDestroy? warning = null;
        float warningSpeed = 0;
        void OnAdded(Node n)
        {
            if (n.SceneFilePath.EndsWith("/enemy_bullet.tscn")) { shotFrame = Frame(); shots++; }
            if (n is FollowAndDestroy fx && fx.Attacker == ally) warning = fx;
        }
        GetTree().NodeAdded += OnAdded;
        var point = ally.GlobalPosition + Vector2.Right * (id == 1 ? 155 : 600);
        var target = Guard(room, point);
        // 靶子出现时补满一次，随后自然耗尽。两组共用起始距离和满电窗口。
        core.State.Battery = 1;
        ulong first = Engine.GetPhysicsFrames();
        target.DamageTaken += d => { hits++; damage += d; damageFrame = Frame(); };
        try
        {
            for (int i = 0; i < 180; ++i)
            {
                await Frames();
                if (atk.IsRunning && start < 0) start = (long)Engine.GetPhysicsFrames();
                if (start >= 0 && Frame() == 12 && IsInstanceValid(warning))
                    warningSpeed = warning!.WarmupSprite?.SpeedScale ?? 0;
                if (fast && id == 3 && start >= 0 && Frame() is 20 or 41 or 50)
                    Capture($"overdrive-shot-{Frame()}");
                if (start >= 0 && !atk.IsRunning) break;
            }
            int duration = id == 1 ? fast ? 54 : 80 : fast ? 60 : 90;
            int expectedSignal = id == 1 ? fast ? 29 : 44 : fast ? 42 : 63;
            Check(start >= 0 && !atk.IsRunning && Math.Abs(Frame() - duration) <= 2 &&
                Math.Abs(signalFrame - expectedSignal) <= 2 && hits == 1 && damage == (id == 1 ? 12 : 15) &&
                (id == 1 ? damageFrame == signalFrame : shots == 1 && Math.Abs(shotFrame - (fast ? 40 : 60)) <= 1 &&
                    damageFrame - shotFrame == 6),
                $"Guard{id} C007={fast} frames={Frame()} Spine={signalFrame} shots={shots}@{shotFrame} hits={hits} damage={damage}@{damageFrame}");
            if (id == 3)
                Check(warningSpeed == (fast ? 1.5f : 1f) && !IsInstanceValid(warning),
                    $"bound warning playback {warningSpeed} and cleanup");
            while (core.Deployed && Engine.GetPhysicsFrames() - first < 1000)
            {
                target.GlobalPosition = point;
                await Frames();
            }
            int expectedHits = id == 1 ? (fast ? 9 : 8) : (fast ? 6 : 5);
            Check(core.Exhausted && !core.Deployed && hits == expectedHits && damage == expectedHits * (id == 1 ? 12 : 15)
                && (id != 3 || shots == expectedHits),
                $"Guard{id} C007={fast} full battery {Engine.GetPhysicsFrames()-first} frames, hits={hits} damage={damage}");
        }
        finally
        {
            GetTree().NodeAdded -= OnAdded;
            if (IsInstanceValid(sprite)) sprite.Disconnect("hit_received", hit);
            target.QueueFree();
        }
        for (int i = 0; core.Exhausted && i < 200; ++i) await Frames();
    }

    private readonly record struct CastSample(int Warmup, int Total, int Grab, int Hits, int Spawns);

    private async Task<CastSample> ObserveSignature(Node2D room, SamplePlayer player, ReplicaCoreEffect core,
        ReplicaModel model, bool fast)
    {
        var ally = await DeployForRateCheck(player, core, model, model.SignatureAttackPath.GetName(
            model.SignatureAttackPath.GetNameCount() - 1), clearLane: true);
        var attack = ally.GetNode<EnemyAttackTemplate>(model.SignatureAttackPath);
        if (ally is EnemyE1GeishaBase geisha) { geisha.EnterSpiderForm(); await Frames(3); }
        float distance = attack switch
        {
            EnemyChargeGrabAttack => 360,
            EnemySmashAttack => 900,
            // Active 首步最快走 105px，起手间距还须留出双方脚底，才有机会在冲刺中躲开。
            EnemyGuard4CleaveAttack => 350,
            EnemyThrowAttack when attack.Name == "Missile01Attack" => 1800,
            EnemyE1GeishaFlashStrikeAttack or EnemyE1GeishaBlinkStrikeAttack => 1160,
            _ => 450
        };
        var targetPos = ally.GlobalPosition + Vector2.Right * distance;
        var target = attack is EnemyChargeGrabAttack or EnemySmashAttack
            ? ReactionGuard(room, targetPos) : Guard(room, targetPos);
        int hits = 0, held = 0, elapsed = 0, warmup = -1, active = 0;
        bool started = false;
        Vector2 origin = ally.GlobalPosition;
        float travel = 0;
        var spawns = new List<int>();
        void Observe(Node n)
        {
            if (n is EnemyWaiterA02ProjectileInstance ||
                n.SceneFilePath.EndsWith("/EnemyPrinterMachineMissile01AttackEffect.tscn") ||
                n.SceneFilePath.EndsWith("/CubeDataEmitter.tscn") ||
                n.SceneFilePath.EndsWith("/CubeData_small.tscn") ||
                n.SceneFilePath.EndsWith("/EnemyGuard3ThrowEffect.tscn") ||
                n.SceneFilePath.EndsWith("/EnemyWaiterAThrowEffect.tscn"))
                spawns.Add(elapsed);
        }
        target.DamageTakenDetailed += (_, _, actor) => { if (actor == ally) hits++; };
        GetTree().NodeAdded += Observe;
        try
        {
            for (int i = 0; i < 355 && core.Deployed; i++)
            {
                await Frames();
                if (!core.Deployed) break;
                if (!started && !attack.IsRunning) continue;
                if (!started) { started = true; origin = ally.GlobalPosition; }
                if (!attack.IsRunning) break;
                if (attack.CurrentPhase == EnemyAttackTemplate.AttackPhase.Active)
                {
                    if (warmup < 0)
                    {
                        warmup = elapsed;
                        // 已锁定方向再躲开，按脚底世界坐标测量落空突进的实际距离。
                        if (attack is EnemyOnePunchAttack or EnemyGuard4CleaveAttack or EnemyGuard5ShieldStanceAttack)
                            target.GlobalPosition += Vector2.Up * 1100;
                    }
                    active++;
                    if (fast && attack is EnemyWheelAttack && active == 42) Capture("overdrive-wheel");
                }
                travel = Mathf.Max(travel, ally.GlobalPosition.DistanceTo(origin));
                if (attack is EnemyChargeGrabAttack { HasActiveGrab: true }) held++;
                elapsed++;
            }
            Check(started && core.Deployed && !attack.IsRunning && warmup > 0 && active > 0 &&
                ally.AttackSpeedMultiplier == (fast ? 1.5f : 1f) && target.AttackSpeedMultiplier == 1 &&
                player.AttackSpeedMultiplier == 1 && Engine.TimeScale == 1,
                $"{model.Label} fast={fast} windup={warmup} active={active} total={elapsed} travel={travel:F1} " +
                $"held={held} hits={hits} spawns=[{string.Join(",", spawns)}]");
            if (attack is EnemyWheelAttack)
                Check(spawns.Count == 8 && (!fast || Math.Abs(spawns[^1] - spawns[0] - 84) <= 1),
                    "wheel emits all eight with no cumulative timing drift");
            if (attack.Name == "Missile01Attack")
                Check(spawns.Count == 4, "printer emits all four separate missile events");
            else if (attack is EnemyThrowAttack)
                Check(spawns.Count == 1, "single throw emitted once");
            // CorpDoneB 的 skill 只有一个 0.7 秒的 hit，后续散射由脱手的方块独立计时。
            if (attack.Name == "MultiSimpleMeleeAttack")
                Check(spawns.Count == 1 && Math.Abs(spawns[0] - (fast ? 28 : 42)) <= 2,
                    "one data emitter at the skill's 0.7s animation event");
            if (ally is EnemyD1Drone)
                Check(spawns.Count == 3, "drone emits three shots independently of random spread");
            if (attack is EnemySmashAttack or EnemyE1GeishaFlashStrikeAttack or EnemyE1GeishaBlinkStrikeAttack)
                Check(hits == 1, "strike lands exactly once");
            if (attack is EnemyChargeGrabAttack)
                Check(Math.Abs(held - 180) <= 2 && hits > 1, "three-second grab still deals multiple hits");
            if (attack is EnemyOnePunchAttack or EnemyGuard4CleaveAttack or EnemyGuard5ShieldStanceAttack)
            {
                float expected = attack is EnemyOnePunchAttack ? 750 : attack is EnemyGuard4CleaveAttack ? 350 : 1150;
                Check(Math.Abs(expected - travel) < 1 && hits == 0, $"missed dash preserves {expected}px range, start={origin} end={ally.GlobalPosition}");
            }
            return new CastSample(warmup, elapsed, held, hits, spawns.Count);
        }
        finally
        {
            GetTree().NodeAdded -= Observe;
            target.QueueFree();
            if (core.Deployed) await Key();
            await Frames(18);
        }
    }

    private async Task StopVolleyCheck(Node2D room, SamplePlayer player, ReplicaCoreEffect core)
    {
        var model = core.Catalog!.Models.Single(m => m.EnemyScene.ResourcePath.EndsWith("C2_waiterA02.tscn"));
        var ally = await DeployForRateCheck(player, core, model, "WheelAttack", clearLane: true);
        var target = Guard(room, ally.GlobalPosition + Vector2.Right * 450);
        int count = 0;
        void Watch(Node n) { if (n is EnemyWaiterA02ProjectileInstance) count++; }
        GetTree().NodeAdded += Watch;
        try
        {
            for (int i = 0; i < 100 && count < 2; ++i) await Frames();
            await Key();
            await Frames(100);
            Check(!core.Deployed && count == 2 && !room.FindChildren("*", "", true, false)
                .Any(n => n is EnemyWaiterA02WheelAttackController or EnemyWaiterA02ProjectileInstance),
                $"recall cancels pending wheel shots and clears projectiles, emitted={count}");
        }
        finally { GetTree().NodeAdded -= Watch; target.QueueFree(); }
        await Frames(4);
    }

    private async Task ResidualRateCheck(Node2D room, SamplePlayer player, ReplicaCoreEffect core)
    {
        var model = core.Catalog!.Models.Single(m => m.EnemyScene.ResourcePath.EndsWith("Normal_guard3.tscn"));
        var lead = await DeployForRateCheck(player, core, model, "SimpleMeleeAttack");
        var pair = room.GetChildren().OfType<SampleEnemy>().Where(e => e.CombatProfile != null).ToArray();
        var target = Guard(room, lead.GlobalPosition + Vector2.Right * 600);
        var moves = pair.Select(e => e.FindChildren("*", "", true, false).OfType<EnemySimpleMeleeAttack>().Single()).ToArray();
        var times = new List<ulong>();
        void OnAdded(Node n) { if (n.SceneFilePath.EndsWith("/enemy_bullet.tscn")) times.Add(Engine.GetPhysicsFrames()); }
        GetTree().NodeAdded += OnAdded;
        try
        {
            for (int i = 0; i < 75 && !moves.All(m => m.IsRunning); ++i) await Frames();
            Check(moves.Length == 2 && moves.All(m => m.IsRunning && m.ActionRate == 1.5f), "two accelerated copies in windup");
            ulong at = Engine.GetPhysicsFrames();
            await Key();
            float battery = core.Battery;
            await Frames(58);
            Check(!core.Deployed && core.LingeringCount == 2 && battery == core.Battery &&
                times.Count == 2 && times.All(t => t - at is >= 37 and <= 41),
                $"residuals keep original action speed without drain, shots at {string.Join(",", times.Select(t => t - at))}");
            await Frames(45);
            Check(core.LingeringCount == 0 && pair.All(a => !IsInstanceValid(a)) && times.Count == 2,
                "both residuals expire without a late second volley");
        }
        finally { GetTree().NodeAdded -= OnAdded; target.QueueFree(); }
    }
}
#endif
