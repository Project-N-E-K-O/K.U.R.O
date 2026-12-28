using Godot;
using Kuros.Actors.Enemies;
using Kuros.Actors.Enemies.Attacks;
using Kuros.Actors.Heroes;
using Kuros.Core;
using Kuros.Effects;
using Kuros.Environments;
using Kuros.Fx;
using Kuros.Managers;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

public partial class ConsoleAllyProbe
{
    // 目录回归看自主选招。这里按真实招式节点逐个创建独立实例，对照普通与友方两种身份。
    // 固定权重以免普通攻击抢先命中。强化和阶段进度只改当前实例。投影过载直接启动模板，不验证核心电量。
    private async Task CheckSkills(Node2D room, IReadOnlyList<PackedScene> scenes)
    {
        string? filter = OS.GetCmdlineUserArgs().FirstOrDefault(s => s.StartsWith("--model="))?[8..];
        ulong seed = ulong.Parse(OS.GetCmdlineUserArgs().Single(s => s.StartsWith("--seed="))[7..]);
        var guard = scenes.Single(s => s.ResourcePath.EndsWith("/Enemy_Normal_guard1.tscn"));
        var failures = new List<string>();
        int count = 0;
        _player.StateMachine.ProcessMode = ProcessModeEnum.Inherit;
        foreach (var scene in scenes)
        {
            string model = Path.GetFileNameWithoutExtension(scene.ResourcePath);
            if (filter != null && !model.Contains(filter, StringComparison.OrdinalIgnoreCase)) continue;
            var probe = scene.Instantiate<SampleEnemy>();
            var names = probe.SupportsCombatProfile
                ? SkillNodes(probe).Select(a => a.Name.ToString()).ToArray() : Array.Empty<string>();
            probe.Free();
            foreach (string name in names)
            foreach (bool friendly in new[] { false, true })
            {
                ++count;
                GD.Seed(seed);
                var fixture = new Node2D { Position = new(1300, 600) };
                room.AddChild(fixture);
                string label = $"{model}/{name} {(friendly ? "deployed" : "ordinary")}";
                try
                {
                    await ProbeSkill(fixture, scene, guard, name, friendly, label);
                }
                catch (Exception ex)
                {
                    GD.Print($"[ConsoleAlly] FAIL {label}: {ex.Message}");
                    failures.Add(label);
                }
                finally
                {
                    fixture.QueueFree();
                    await Frames(15);
                }
            }
        }
        if (filter == null) Check(count == 114, $"checked both roles for {count/2} skills");
        Check(count > 0 && failures.Count == 0, failures.Count == 0 ? "all selected skills" : string.Join(", ", failures));
    }

    private static EnemyAttackTemplate[] SkillNodes(SampleEnemy enemy)
        => enemy.FindChildren("*", "", true, false).OfType<EnemyAttackTemplate>()
            .Where(a => a is not EnemyAttackController).ToArray();

    // 独立列出预期产物。即使预警照常出现，缺少实弹、落地爆炸、分裂物或墙段都应报错。
    private static string[] RequiredEffects(SampleEnemy actor, EnemyAttackTemplate skill)
        => (actor, skill.Name.ToString()) switch
        {
            (EnemyNormalGuard3, "ThrowAttack") => ["EnemyGuard3ThrowEffect", "EmojiBoom", "BoomDmgEffect"],
            (EnemyNormalGuard3, "SimpleMeleeAttack") => ["enemy_bullet"],
            (EnemyB2Fat02, "SmashAttack") => ["smash_effect"],
            (EnemyC1WaiterA, "ThrowAttack") => ["EnemyWaiterAThrowEffect", "TeapotBrokenEffect"],
            (EnemyC2WaiterA02, "WheelAttack") => ["EnemyWaiterA02WheelAttackEffect", "EnemyWaiterA02Projectile"],
            (EnemyD1PrinterMachine, "Missile01Attack") => ["EnemyPrinterMachineMissile01AttackEffect", "BoomDmgEffect"],
            (EnemyD1PrinterMachine, "SimpleMeleeAttack") => ["enemy_paperBullet"],
            (EnemyD1CorpDoneA, "LockdownAttack") => ["LockdownWallEffect"],
            (EnemyD1CorpDoneB, "LockdownAttack") => ["FireWall", "FireWallA", "FireWallB"],
            (EnemyD1CorpDoneA or EnemyD1CorpDoneB, "SimpleMeleeAttack") => ["CubeData", "CubeDataBoom"],
            (EnemyD1CorpDoneB, "MultiSimpleMeleeAttack") => ["CubeDataEmitter", "CubeData_small", "CubeDataBoom"],
            (EnemyD1Drone, "SimpleMeleeAttack") => ["CubeData_small", "CubeDataBoom"],
            (EnemyE1GeishaA, "Attack") => ["enemy_bulletB"],
            (EnemyE1GeishaA, "Skill3") => ["laser_beamB"],
            (EnemyF1RogueAIMagnet, _) => ["enemy_spawn_box"],
            (EnemyF1RogueAITurret, "JarAssistAttack") => ["jar_mozhua_assist"],
            (EnemyF1RogueAIMachineGun, "SimpleMeleeAttack" or "SimpleMeleeAttackPro") => ["EnergyBullet"],
            (EnemyF1RogueAICannon, "SimpleMeleeAttack" or "SimpleMeleeAttackPro") => ["EnergyOrbShot", "BoomDmgEffect"],
            (EnemyF1RogueAIPart2, "RogueAISlamA") => ["FireWallC"],
            (EnemyF1RogueAIPart2, "RogueAISlamB" or "RogueAISlamBPro") => ["InterferenceHazardField", "InterferenceZone"],
            (EnemyF1RogueAIPart2, "RogueAIDownSlam" or "RogueAIDownSlamPro") => ["RingShockwave"],
            (EnemyF1RogueAI, "RogueAISlamA" or "RogueAISlamB") => ["FanBeam"],
            (EnemyF1RogueAI, "RogueAISlamC") => ["Animation_Part1_AttackEffect", "BoomDmgEffect"],
            (EnemyF1RogueAI, "RogueAIOverload" or "RogueAIOverloadPro") => ["RogueAIOverloadBeam"],
            _ => []
        };

    private static OverloadRoom PlaceSweepRoom(Node2D fixture)
    {
        var area = new Area2D { Name = "AreaSize", CollisionLayer = 0, CollisionMask = 0 };
        area.AddChild(new CollisionShape2D { Name = "CollisionShape2D", Shape = new RectangleShape2D { Size = new(3000, 3000) } });
        fixture.AddChild(area);
        var room = new OverloadRoom();
        room.AddChild(new Marker2D { Name = "SweepLeft", Position = new(-900, 0) });
        room.AddChild(new Marker2D { Name = "SweepRight", Position = new(900, 0) });
        room.AddToGroup(OverloadRoom.GroupName);
        fixture.AddChild(room);
        return room;
    }

    private async Task ProbeSkill(Node2D fixture, PackedScene scene, PackedScene guard, string name, bool friendly, string label)
    {
        var actor = scene.Instantiate<SampleEnemy>();
        var skills = SkillNodes(actor);
        var skill = skills.Single(a => a.Name == name);
        foreach (var other in skills) other.SetMeta("attack_weight", skill == other && skill is not EnemyF1RogueAIUltimateAttack ? 100f : 0f);
        var controller = skill.GetParent() as EnemyAttackController;
        if (controller is EnemyF1RogueAITurretAttackController turret && skill is JarAssistAttack)
            turret.NormalAttacksBeforeJarAssist = 0;
        bool pro = name.EndsWith("Pro");
        bool nativeOverload = skill is EnemyF1RogueAIUltimateAttack && !friendly;
        if (nativeOverload && controller is EnemyF1RogueAIPart1AttackController part1)
        {
            fixture.AddChild(new KillProgressAscendController());
            part1.ProgressThresholds = new[] { 0f };
            part1.ProgressUpgradeThreshold = pro ? 0 : 1;
        }
        if (controller is EnemyF1RogueAIPart2AttackController part2)
        {
            if (pro) part2.HealthUpgradeThreshold = 1; // 单测强化招式，部署不因掉血而切换阶段。
            part2.HealthThresholds = nativeOverload ? new[] { 1f } : Array.Empty<float>();
        }
        float distance = skill switch
        {
            EnemySmashAttack => 900,
            EnemyChargeGrabAttack => 360,
            EnemyOnePunchAttack or EnemyGuard5ShieldStanceAttack or EnemyGuard4CounterAttack => 450,
            EnemyThrowAttack when actor is EnemyD1PrinterMachine => 1600,
            EnemyThrowAttack => 680,
            EnemyF1RogueAITurretSimpleMeleeAttack when actor is EnemyF1RogueAICannon => 1800,
            EnemyF1RogueAITurretSimpleMeleeAttack => 850,
            _ => 230
        };
        var aim = nativeOverload || controller is EnemyF1RogueAIPart1AttackController && !friendly
            ? new Vector2(40, 400) : Vector2.Right * distance;
        if (controller is EnemyF1RogueAIPart1AttackController && !friendly && name is "RogueAISlamB" or "RogueAISlamC")
            aim = new Vector2(45, 30);
        if (actor is EnemyC1WaiterA) actor.KeepDistanceCooldownRemaining = 15;
        if (actor is EnemyF1RogueAIMagnet && !friendly)
        {
            actor.AddChild(new Marker2D { Name = "CarriageNearMarker" });
            actor.AddChild(new Marker2D { Name = "CarriageFarMarker", Position = Vector2.Right * 500 });
        }
        _player.RestoreHealth(5000, 5000);
        _player.StateMachine.ChangeState("Idle");
        ((MainCharacter)_player).ClearHitInvincibility();
        _player.GlobalPosition = fixture.ToGlobal(friendly ? aim + Vector2.Down * 420 : aim);
        GameActor victim = _player;
        if (friendly)
        {
            var target = guard.Instantiate<SampleEnemy>();
            target.MaxHealth = 5000;
            target.Position = aim;
            foreach (var attack in SkillNodes(target)) attack.SetMeta("attack_weight", 0f);
            fixture.AddChild(target);
            target.AttackTimer = 1000;
            foreach (var move in target.GetChildren().OfType<EnemyChaseMovement>())
                move.ProcessMode = ProcessModeEnum.Disabled;
            victim = target;
            actor.ConfigureCombat(new AttackProfile(_player, target, TargetableFactions.Enemy));
        }

        if (!friendly && skill is JarAssistAttack)
        {
            var polygon = new NavigationPolygon
            {
                Vertices = new Vector2[]{ new(-3600,-3600), new(3600,-3600), new(3600,3600), new(-3600,3600) }
            };
            polygon.AddPolygon(new[]{ 0,1,2,3 });
            fixture.AddChild(new NavigationRegion2D { NavigationPolygon = polygon });
            await Frames(4);
        }
        var id = actor.GetInstanceId();
        var effects = new HashSet<string>();
        Node2D? hazard = null;
        bool enteredHazard = false;
        bool incorrectSource = false;
        int fromActor = 0, playerLoss = 0;
        void OnPlayerDamage(int amount, Kuros.Core.Events.DamageSource _, GameActor? source) => playerLoss += amount;
        void OnDamage(int amount, Kuros.Core.Events.DamageSource _, GameActor? source)
        {
            if (source == actor) fromActor += amount;
        }
        void OnSpawn(Node n)
        {
            if (!n.HasMeta("enemy_attack_owner_id") || n.GetMeta("enemy_attack_owner_id").AsUInt64() != id) return;
            string effect = Path.GetFileNameWithoutExtension(n.SceneFilePath);
            effects.Add(effect);
            if (!friendly && hazard == null && n is Node2D node &&
                (n is InterferenceZone || actor is EnemyD1Drone && effect == "CubeData_small"))
                hazard = node;
            if (n is IAttackContextReceiver receiver && (receiver.AttackContext is not { } c ||
                c.Attacker != actor || c.IsRestricted != friendly)) incorrectSource = true;
        }

        victim.DamageTakenDetailed += OnDamage;
        _player.DamageTakenDetailed += OnPlayerDamage;
        GetTree().NodeAdded += OnSpawn;
        try
        {
            Node2D mount = fixture;
            if (nativeOverload)
            {
                var rail = new SlideRailMount { CarriageFarOffset = -900, CarriageNearOffset = 900 };
                fixture.AddChild(rail);
                mount = rail.GetNode<Node2D>("Mount");
            }
            mount.AddChild(actor);
            actor.FlipFacing(true);
            if (pro && actor is EnemyF1RogueAITurret)
                actor.GetChildren().OfType<EnemyEmpowerController>().Single().Activate();

            // 不能承伤的友方没有反击窗口，独立部署不支援罐子。
            bool forbidden = skill is RogueAIEvadeAttack
                || friendly && skill is (EnemyGuard4CounterAttack or JarAssistAttack);
            OverloadRoom? sweepRoom = null;
            if (nativeOverload && skill is EnemyF1RogueAIUltimateAttack { UseRoomSweep: true })
            {
                await Frames(5);
                Check(skill.IsPlayerInDetectionRange() && !skill.TryStart(), label + " requires a sweep room");
                sweepRoom = PlaceSweepRoom(fixture);
            }
            if (friendly && skill is EnemyF1RogueAIUltimateAttack)
            {
                // 单测部署过载模板，不消耗前置招式。不能关闭子节点物理帧，否则扫射不会转向。
                controller!.SetPhysicsProcess(false);
                await Frames(5);
                if (!skill.TryStart()) throw new InvalidOperationException($"overload rejected, isRunning={skill.IsRunning}, isOnCD={skill.IsOnCooldown}, target={actor.CombatTarget == victim}, detected={skill.IsPlayerInDetectionRange()}, state={actor.StateMachine.CurrentState?.Name}");
            }
            bool started = false, active = false, otherMove = false, locked = false;
            int frames = 0;
            for (;frames < (forbidden ? 180 : 960); ++frames)
            {
                // 原生干扰区、无人机散射的落点是随机的。玩家主动进入已生成的预警或弹道，保留真实碰撞和发射位置。
                if (!enteredHazard && IsInstanceValid(hazard) && fromActor == 0)
                {
                    enteredHazard = true;
                    _player.GlobalPosition += hazard!.GlobalPosition - AttackContext.AimCenter(_player);
                }
                started |= skill.IsRunning;
                active |= skill.CurrentPhase == EnemyAttackTemplate.AttackPhase.Active;
                otherMove |= skills.Any(a => a != skill && a.IsRunning);
                if (skill is EnemyGuard4CounterAttack counter && !friendly &&
                    skill.CurrentPhase == EnemyAttackTemplate.AttackPhase.Warmup && !counter.IsParried)
                    actor.TakeDamage(5, _player.GlobalPosition, _player);

                if (friendly && skill is EnemyF1RogueAIUltimateAttack) skill.Tick(1d / 60);
                if (sweepRoom != null) locked |= sweepRoom.IsLockedBy((EnemyF1RogueAIUltimateAttack)skill);
                if (active && fromActor > 0 && (sweepRoom == null || locked && sweepRoom.CanLock(_player))) break;
                if (active && !skill.IsRunning && effects.Count > 0) break;
                if (otherMove || forbidden && started) break;
                await Frames();
            }
            if (sweepRoom != null && (!locked || !sweepRoom.CanLock(_player)))
                throw new InvalidOperationException($"sweep lock={locked} unlocked={sweepRoom.CanLock(_player)} started={started} active={active} frames={frames} detected={skill.IsPlayerInDetectionRange()} canStart={skill.CanStart()} queued={controller?.QueuedAttackName} state={actor.StateMachine.CurrentState?.Name} player={_player.GlobalPosition} caster={actor.GlobalPosition}");
            if (active && !skill.IsRunning && fromActor == 0 && skill is not (EnemyAreaDetectionAttack or JarAssistAttack))
            {
                // 持续观察脱手后的投掷物、爆炸、脉冲，阻止下一招干扰实伤归属。
                actor.StateMachine.ProcessMode = ProcessModeEnum.Disabled;
                for (int i = 0; i < 430 && fromActor == 0; ++i) await Frames();
            }
            string evidence = $"start={started} active={active} other={otherMove} frames={frames} dealt={fromActor} playerLoss={playerLoss} effects={string.Join(',',effects)}";
            var missing = RequiredEffects(actor, skill).Except(effects).ToArray();
            bool needDamage = skill is not (EnemyAreaDetectionAttack or JarAssistAttack);
            bool passed = !otherMove && !incorrectSource && (!friendly || playerLoss == 0 && _player.CurrentHealth == 5000)
                && (forbidden ? !started && fromActor == 0 && effects.Count == 0 :
                    started && active && frames < 960 && missing.Length == 0 && (needDamage ? fromActor > 0 : fromActor == 0));
            if (!passed) throw new InvalidOperationException(evidence + $" missing={string.Join(',', missing)} invalidSource={incorrectSource} state={actor.StateMachine.CurrentState?.Name} target={actor.CombatTarget == victim} canStart={skill.CanStart()} detected={skill.IsPlayerInDetectionRange()} inRange={actor.IsPlayerInAttackRange()}");
            GD.Print("[ConsoleAlly] PASS " + label + " " + evidence);
        }
        finally
        {
            victim.DamageTakenDetailed -= OnDamage;
            _player.DamageTakenDetailed -= OnPlayerDamage;
            GetTree().NodeAdded -= OnSpawn;
            actor.CombatProfile?.Cancel();
            EnemyAttackLifetime.Clear(GetTree(), new[] { id });
        }
    }
}
