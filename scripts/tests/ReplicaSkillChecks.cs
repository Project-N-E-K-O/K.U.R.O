using System;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using Kuros.Actors.Enemies.Attacks;
using Kuros.Actors.Enemies.States;
using Kuros.Builds.BuildCore;
using Kuros.Core;
using Kuros.Core.Events;
using Kuros.Systems;

public partial class ReplicaCoreProbe
{
    private async Task SkillChecks(Node2D room, Node2D other, SamplePlayer player, ReplicaCoreEffect core)
    {
        await PhaseChecks(room, player);
        await ContactChecks(room, other, player);
        await NativeSupportChecks(room, other, player);
        GetTree().NodeAdded += SelectSkill;
        try
        {
            await SmashChecks(room, player, core);
            await ShieldChecks(room, player, core);
            await GrabChecks(room, player, core);
            await SupportChecks(room, other, player, core);
        }
        finally { GetTree().NodeAdded -= SelectSkill; }
    }

    private static readonly string[] Waiters = { "C1_waiterA", "C2_waiterA02" };

    private async Task NativeSupportChecks(Node2D room, Node2D other, SamplePlayer player)
    {
        player.GlobalPosition = new(-2200,0);
        foreach (var model in Waiters)
        {
            var ally = Guard(room, new(250,0), 1);
            var foreign = Guard(other, ally.GlobalPosition, 1);
            ally.RestoreHealth(300);
            foreign.RestoreHealth(100);
            var healer = SpawnModel(room, model, Vector2.Zero, supportOnly: true);
            await Frames(48);
            Check(healer.StateMachine.CurrentState is EnemyAssistState, model + " ordinary channel started");
            ally.Reparent(other);
            await Frames(60);
            Check(ally.CurrentHealth == 300 && foreign.CurrentHealth == 100 &&
                healer.StateMachine.CurrentState is not EnemyAssistState, model + " cancels channel when patient changes room");
            ally.Reparent(room);
            ally.GlobalPosition = healer.GlobalPosition + new Vector2(750, 0);
            // 中断后侍者会恢复追击。先等它重新进入治疗距离，再独立验证读条时长。
            for (int i = 0; i < 400 && !(healer.StateMachine.CurrentState is EnemyAssistState assist &&
                 healer.GlobalPosition.DistanceTo(ally.GlobalPosition) <= assist.ApproachDistance); i++)
                await Frames();
            Check(healer.StateMachine.CurrentState is EnemyAssistState returning &&
                healer.GlobalPosition.DistanceTo(ally.GlobalPosition) <= returning.ApproachDistance &&
                ally.CurrentHealth == 300, model + " returns to patient before healing");
            await Frames(80);
            Check(ally.CurrentHealth == 300, model + " interrupted progress does not carry over");
            await Frames(15);
            Check(ally.CurrentHealth == 600 && foreign.CurrentHealth == 100 &&
                healer.StateMachine.CurrentState is not EnemyAssistState,
                $"{model} ordinary +30%, same={ally.CurrentHealth} foreign={foreign.CurrentHealth}, state={healer.StateMachine.CurrentState?.Name}, distance={healer.GlobalPosition.DistanceTo(ally.GlobalPosition)}");
            ally.RestoreHealth(200);
            await Frames(165);
            Check(ally.CurrentHealth == 200, model + " threshold crossing preserves cooldown");
            Check(player.CurrentHealth == player.MaxHealth, $"{model} isolated support test, player hp={player.CurrentHealth}");
            healer.QueueFree();
            ally.QueueFree();
            foreign.QueueFree();
            await Frames(6);
        }
        player.GlobalPosition = Vector2.Zero;
    }

    private async Task SupportChecks(Node2D room, Node2D other, SamplePlayer player, ReplicaCoreEffect core)
    {
        int low = player.MaxHealth / 4;
        int expected = low + Mathf.RoundToInt(player.MaxHealth * .1f);
        foreach (var model in Waiters)
        {
            player.RestoreHealth(low);
            var healer = await Summon(room, player, core, model);
            var foreign = Guard(other, healer.GlobalPosition + Vector2.Right * 220, 1);
            await Frames(155);
            Check(player.CurrentHealth == low && healer.StateMachine.CurrentState is not EnemyAssistState,
                model + " no healing without a local enemy");
            var foe = Guard(room, healer.GlobalPosition + Vector2.Right * 230, 1);
            foe.RestoreHealth(100);
            int last = 100, healed = 0;
            foe.HealthChanged += (hp, _) => { healed += Math.Max(0, hp - last); last = hp; };
            for (int i = 0; i < 350 && healer.StateMachine.CurrentState is not EnemyAssistState; i++) await Frames();
            Check(healer.StateMachine.CurrentState is EnemyAssistState, model + " starts support in battle");
            await Frames(38);
            foe.QueueFree();
            await Frames(95);
            Check(player.CurrentHealth == low && healed == 0 && healer.StateMachine.CurrentState is not EnemyAssistState,
                model + " losing combat target interrupts support");
            await Key();
            await Frames(390);
            healer = await Summon(room, player, core, model);
            foe = Guard(room, healer.GlobalPosition + Vector2.Right * 240, 1);
            foe.RestoreHealth(200);
            last = 200;
            foe.HealthChanged += (hp, _) => { healed += Math.Max(0, hp - last); last = hp; };
            int channel = 0;
            for (int i = 0; i < 435 && player.CurrentHealth == low; i++)
            {
                if (healer.StateMachine.CurrentState is EnemyAssistState && ++channel == 35) Capture(model + "-support");
                await Frames();
            }
            Check(player.CurrentHealth == expected && healed == 0 && channel >= 88 &&
                healer.CombatProfile?.Allows(player) == false,
                $"{model} owner-only heal after channel={channel}, hp={player.CurrentHealth}, enemy healing={healed}");
            await Key();
            // 第一次直接扫描切换到 A02，第二次重召相同型号。两条路径都不能重置支援冷却。
            healer = await Summon(room, player, core, "C2_waiterA02");
            await Frames(205);
            Check(player.CurrentHealth == expected && foe.CurrentHealth < 200 && healed == 0,
                $"{model} -> C2_waiterA02 recall preserves cooldown, attacks resume");
            await Key();
            foe.QueueFree();
            foreign.QueueFree();
            await Frames(630);
        }
        player.RestoreHealth(player.MaxHealth);
    }

    // 只固定本次实例的选招权重，保留控制器、动画、碰撞、技能参数和电池。
    private static void SelectSkill(Node node)
    {
        if (node is not SampleEnemy enemy) return;
        foreach (var controller in enemy.FindChildren("*", "", true, false).OfType<EnemyFatigueAttackControllerBase>())
        {
            var moves = controller.GetChildren().OfType<EnemyAttackTemplate>().ToArray();
            var skill = moves.FirstOrDefault(a => a is EnemyChargeGrabAttack or EnemySmashAttack or EnemyGuard5ShieldStanceAttack);
            if (skill == null) continue;
            foreach (var move in moves) move.SetMeta("attack_weight", move == skill ? 100f : 0f);
        }
    }

    private static SampleEnemy SpawnModel(Node2D room, string model, Vector2 point, bool supportOnly = false)
    {
        var enemy = GD.Load<PackedScene>($"res://scenes/actors/characters/Enemy_{model}.tscn").Instantiate<SampleEnemy>();
        enemy.Position = room.ToLocal(point);
        enemy.GrantsScore = false;
        enemy.LootTable = null;
        // 控制器在入树时缓存权重。原生支援测试保留移动和完整状态机，避免额外的远程攻击干扰后续受击测试。
        if (supportOnly)
            foreach (var attack in enemy.FindChildren("*", "", true, false).OfType<EnemyAttackTemplate>())
                if (attack is not EnemyAttackController) attack.SetMeta("attack_weight", 0f);
        room.AddChild(enemy);
        return enemy;
    }

    private async Task<SampleEnemy> Summon(Node2D room, SamplePlayer player, ReplicaCoreEffect core, string model, bool pair = false)
    {
        player.GlobalPosition = Vector2.Zero;
        var sample = core.Catalog!.Models.Single(m => m.EnemyScene.ResourcePath.EndsWith("/Enemy_" + model + ".tscn"));
        if (core.State.Sample != sample)
        {
            var enemy = SpawnModel(room, model, new(108,0));
            enemy.TakeDamage(enemy.MaxHealth, enemy.GlobalPosition, null);
            for (int i = 0; i < 130 && core.SampleCount == 0; i++) await Frames();
            var mark = room.GetChildren().OfType<Kuros.Builds.Replica.ReplicaScanMarker>().Single();
            player.GlobalPosition = mark.GlobalPosition - core.MarkerOffset;
            await Frames(3);
            await Key(56);
            Check(core.State.Sample == sample, model + " scanned");
            player.GlobalPosition = Vector2.Zero;
            await Frames(85);
        }
        await Key(32);
        Check(core.Projection is SampleEnemy { CombatProfile: not null } && core.ActiveLabel == sample.Label + (pair ? "×2" : ""),
            model + " summoned");
        return (SampleEnemy)core.Projection!;
    }

    private static SampleEnemy ReactionGuard(Node2D room, Vector2 pos)
    {
        var target = Guard(room, pos, 1);
        target.IgnoreHitStateOnDamage = false;
        target.StateMachine.ProcessMode = ProcessModeEnum.Inherit;
        target.AttackTimer = 500;
        return target;
    }

    private async Task SmashChecks(Node2D room, SamplePlayer player, ReplicaCoreEffect core)
    {
        int hp = player.CurrentHealth;
        var ally = await Summon(room, player, core, "B2_fat02");
        var target = ReactionGuard(room, ally.GlobalPosition + new Vector2(900,0));
        var smash = ally.FindChildren("*", "", true, false).OfType<EnemySmashAttack>().Single();
        var feet = ally.GetChildren().OfType<CollisionShape2D>().Single();
        var targetFeet = target.GetChildren().OfType<CollisionShape2D>().Single();
        int overlaps = 0;
        int stunned = 0, hit = 0;
        for (int i = 0; i < 190; i++)
        {
            if (feet.Shape.Collide(feet.GlobalTransform, targetFeet.Shape, targetFeet.GlobalTransform)) overlaps++;
            if (target.StateMachine.CurrentState is EnemyHitState) hit++;
            if (target.StateMachine.CurrentState is EnemyFrozenState && ++stunned == 6) Capture("smash");
            await Frames();
        }
        Check(hit > 0 && Math.Abs(stunned - smash.AppliedStunDuration * 60) <= 2 &&
            target.MaxHealth - target.CurrentHealth == smash.GetDamage() && player.CurrentHealth == hp,
            $"Smash projection Hit={hit} Frozen={stunned}, one damage, owner safe");
        Check(overlaps == 0, $"Smash projection stays outside target footprint, overlap frames={overlaps}");
        target.QueueFree();
        await Key();
        player.GlobalPosition = new(500,0);
        var native = SpawnModel(room, "B2_fat02", new(-400,0));
        int frozen = 0;
        for (int i = 0; i < 180; i++)
        {
            if (player.StateMachine.CurrentState?.Name == "Frozen") frozen++;
            await Frames();
        }
        Check(player.CurrentHealth < hp && frozen > 0, $"native Smash player loss={hp-player.CurrentHealth} Frozen={frozen}");
        native.QueueFree();
        await Frames(55);
        player.RestoreHealth(hp);
    }

    private async Task ShieldChecks(Node2D room, SamplePlayer player, ReplicaCoreEffect core)
    {
        foreach (bool intercept in new[] { false, true })
        {
            var ally = await Summon(room, player, core, "Normal_guard5");
            var target = ReactionGuard(room, ally.GlobalPosition + Vector2.Right * 450);
            var blocker = ReactionGuard(room, target.GlobalPosition + Vector2.Down * 960);
            var shield = ally.FindChildren("*", "", true, false).OfType<EnemyGuard5ShieldStanceAttack>().Single();
            bool charged = false;
            int selfStun = 0, blockerStun = 0;
            for (int i = 0; i < 310; i++)
            {
                if (!charged && shield.CurrentPhase == EnemyAttackTemplate.AttackPhase.Active)
                {
                    charged = true;
                    if (intercept) blocker.GlobalPosition = target.GlobalPosition;
                    target.GlobalPosition += Vector2.Up * 1100;
                }
                if (ally.StateMachine.CurrentState is EnemyFrozenState) selfStun++;
                if (blocker.StateMachine.CurrentState is EnemyFrozenState) blockerStun++;
                await Frames();
            }
            int loss = blocker.MaxHealth - blocker.CurrentHealth;
            Check(charged && target.CurrentHealth == target.MaxHealth && (intercept
                ? loss > 0 && blockerStun > 0 && selfStun == 0
                : loss == 0 && blockerStun == 0 && selfStun > 0),
                $"Guard5 intercept={intercept}, blocker loss={loss}, frozen={blockerStun}, self={selfStun}");
            target.QueueFree();
            blocker.QueueFree();
            await Key();
            await Frames(320);
        }
    }

    private async Task GrabChecks(Node2D room, SamplePlayer player, ReplicaCoreEffect core)
    {
        int hp = player.CurrentHealth;
        float cooldownAfterEarly = 0, cooldownAfterHit = 0, remainingStun = 0;
        foreach (var mode in new[] { "recall", "immune", "complete", "lost", "early", "timed" })
        {
            var ally = await Summon(room, player, core, "B1_fat");
            var target = ReactionGuard(room, ally.GlobalPosition + Vector2.Right * 360);
            if (mode == "immune") target.ActiveImmunities |= ImmunityFlags.Stun;
            if (mode == "recall") target.AttackTimer = 2.2f;
            if (mode == "timed")
            {
                target.StateMachine.GetNode<EnemyFrozenState>("Frozen").FrozenDuration = 5;
                target.StateMachine.ChangeState("Frozen");
            }
            int hits = 0, frozen = 0;
            target.DamageTakenDetailed += (_, _, source) => { if (source == ally) hits++; };
            for (int i = 0; i < (mode == "complete" ? 300 : 145); i++)
            {
                if (target.StateMachine.CurrentState is EnemyFrozenState && ++frozen == 5 && mode == "recall")
                    Capture("fat-grab");
                if (mode == "lost" && frozen > 4) break;
                if (mode == "early" && frozen > 4 || mode == "timed" && hits > 0) break;
                await Frames();
            }
            Check(player.CurrentHealth == hp && player.StateMachine.CurrentState?.Name != "Frozen" &&
                (mode == "immune" ? frozen == 0 && hits == 1 : frozen > 4),
                $"Fat {mode} hits={hits}, frozen={frozen}, player free");
            if (mode == "complete")
                Check(hits >= 2 && target.StateMachine.CurrentState is not EnemyFrozenState,
                    "grab has multiple real animation hits then releases");
            if (mode == "lost")
            {
                var other = ReactionGuard(room, target.GlobalPosition + new Vector2(0, 85));
                target.QueueFree();
                await Frames(60);
                Check(other.CurrentHealth == other.MaxHealth && other.StateMachine.CurrentState is not EnemyFrozenState,
                    "lost grab cannot transfer to second guard");
                other.QueueFree();
                await Key();
            }
            else
            {
                await Key();
                int atRecall = hits;
                await Frames(36);
                if (mode == "timed")
                {
                    remainingStun = (target.StateMachine.CurrentState as EnemyFrozenState)?.GetRemainingTime() ?? 0;
                    Check(atRecall == hits && hits > 0, "no further damage to previously stunned target");
                }
                else
                {
                    Check(target.StateMachine.CurrentState is not EnemyFrozenState && atRecall == hits,
                        mode + " no residual damage or hold");
                    if (mode == "early") cooldownAfterEarly = target.AttackTimer;
                    if (mode == "recall") cooldownAfterHit = target.AttackTimer;
                }
                target.QueueFree();
            }
            await Frames(260);
        }
        Check(remainingStun is > 1f and < 4f && cooldownAfterEarly > 490 && cooldownAfterHit <= 0,
            $"Fat preserves independent stun={remainingStun:F2}, existing cooldown={cooldownAfterEarly:F2}, residual cooldown={cooldownAfterHit:F2}");
        player.GlobalPosition = new(360,0);
        var native = SpawnModel(room, "B1_fat", Vector2.Zero);
        await Frames(125);
        Check(player.StateMachine.CurrentState is Kuros.Actors.Heroes.States.PlayerFrozenState { IsExternallyHeld: true },
            "ordinary Fat still grabs player");
        native.QueueFree();
        await Frames(46);
        Check(player.StateMachine.CurrentState?.Name != "Frozen", "unloading native Fat releases player");
        player.RestoreHealth(hp);
    }

    private async Task ContactChecks(Node2D room, Node2D other, SamplePlayer player)
    {
        var ownerHealth = player.CurrentHealth;
        foreach (var mode in new[] { "normal", "armor", "stunImmune", "fixed", "immune", "lethal", "cancel" })
        {
            var target = Guard(room, new(210, 0), 1);
            var foreign = Guard(other, target.GlobalPosition, 1);
            target.IgnoreHitStateOnDamage = mode == "armor";
            if (mode == "stunImmune") target.ActiveImmunities |= ImmunityFlags.Stun;
            if (mode == "fixed") target.ActiveImmunities |= ImmunityFlags.ForcedMovement;
            if (mode == "immune") target.ActiveImmunities |= ImmunityFlags.NonThrowableDamage;
            if (mode == "lethal") target.RestoreHealth(10);
            var profile = new AttackProfile(player, target, TargetableFactions.Enemy);
            var actor = GD.Load<PackedScene>("res://scenes/actors/characters/Enemy_Normal_guard1.tscn")
                .Instantiate<SampleEnemy>();
            actor.Position = room.ToLocal(new(-180, 0));
            actor.ConfigureCombat(profile);
            var attack = new PhaseAttack { DamageAreaPath = "Area", KnockbackDistance = 120 };
            var area = new Area2D { Name = "Area" };
            for (int i = 0; i < 2; i++)
                area.AddChild(new CollisionShape2D { Shape = new CircleShape2D { Radius = 2600 } });
            attack.AddChild(area);
            actor.AddChild(attack);
            room.AddChild(actor);
            actor.StateMachine.ProcessMode = ProcessModeEnum.Disabled;
            attack.Initialize(actor);
            await Sync();
            if (mode == "cancel") profile.Cancel();
            attack.Strike();
            bool stun = target.TryConsumeStunAfterHit(out float seconds);
            bool knock = target.TryConsumeKnockbackRequest(out _, out float distance, out _, .2f);
            bool accepted = mode is not ("immune" or "cancel");
            Check(attack.Contacts == (mode == "cancel" ? 0 : 1) && attack.Accepted == (accepted ? 1 : 0)
                && target.CurrentHealth == (mode == "lethal" ? 0 : target.MaxHealth - (accepted ? 25 : 0))
                && player.CurrentHealth == ownerHealth && foreign.CurrentHealth == foreign.MaxHealth,
                $"{mode} one actual contact, accepted={attack.Accepted}, isolated");
            Check(stun == (mode is "normal" or "fixed") && (!stun || seconds == 1.5f) &&
                knock == (mode is "normal" or "stunImmune" or "lethal") && (!knock || distance == 120),
                $"{mode} stun={stun} knock={knock}");
            profile.Cancel();
            actor.QueueFree();
            target.QueueFree();
            foreign.QueueFree();
            await Frames(3);
        }
    }

    // 用真实的模板推进阶段。只替换动画事件的最终输出，避免帧数断言依赖飘字合并。
    private partial class PhaseAttack : EnemyAttackTemplate
    {
        internal int Contacts, Accepted;
        protected override float OnHitStunSeconds => 1.5f;
        protected override void OnDeploymentContact(GameActor target, bool accepted)
        {
            Contacts++;
            if (accepted) Accepted++;
        }
        internal void Strike() => DealDamage(DamageArea, 25);
        internal int Hits, Completions;
        protected override bool CanStartCore() => true;
        protected override void OnAnimationHit() => Hits++;
        protected override void OnAttackCompleted() => Completions++;
    }

    private async Task PhaseChecks(Node2D room, SamplePlayer player)
    {
        var actor = Guard(room, new(-420, 0), 1);
        actor.IgnoreHitStateOnDamage = false;
        actor.ActiveImmunities = ImmunityFlags.SpeedSlow;
        var attack = new PhaseAttack {
            GrantedImmunities = ImmunityFlags.WarmupSuperArmor | ImmunityFlags.ActiveSuperArmor |
                ImmunityFlags.ActiveFallImmunity | ImmunityFlags.ForcedMovement,
            RequireAnimationHitTrigger = true, AllowMultipleAnimationHits = true,
            StunInterruptOnDamage = true, InterruptDamageSources = DamageSourceFilter.Throwable,
            IgnoreEnemyCollisionDuringAttack = true, StunDuringRecovery = false,
        };
        actor.AddChild(attack);
        attack.Initialize(actor);
        var mask = actor.CollisionMask;
        bool Restored() => !attack.IsRunning && !actor.IgnoreHitStateOnDamage && !attack.ProvidesFallImmunity &&
            actor.ActiveImmunities == ImmunityFlags.SpeedSlow && actor.CollisionMask == mask &&
            !actor.CanInterruptWith(DamageSource.ThrowImpact);
        Check(attack.TryStart() && actor.IgnoreHitStateOnDamage && !attack.ProvidesFallImmunity &&
            actor.CanInterruptWith(DamageSource.ThrowImpact) && !actor.CanInterruptWith(DamageSource.DirectAttack),
            "warmup armor and throw-only counter");
        attack.TriggerAnimationHit();
        attack.TriggerAnimationHit();
        Check(attack.Hits == 0, "early frames wait");
        attack.Tick(attack.WarmupDuration + .001);
        Check(attack.Hits == 1 && actor.IgnoreHitStateOnDamage && attack.ProvidesFallImmunity &&
            actor.ActiveImmunities.HasFlag(ImmunityFlags.ForcedMovement), "consume one early hit, active fall protection");
        attack.TriggerAnimationHit();
        Check(attack.Hits == 2, "second animation frame");
        attack.Tick(attack.ActiveDuration + .001);
        attack.TriggerAnimationHit();
        Check(attack.Hits == 2 && !actor.IgnoreHitStateOnDamage && !attack.ProvidesFallImmunity &&
            !actor.CanInterruptWith(DamageSource.ThrowImpact), "recovery closes window and respects opt-out");
        attack.Tick(attack.RecoveryDuration + .001);
        Check(Restored() && attack.Completions == 1, "natural finish restores flags and collision");
        attack.Cancel(true);
        attack.AllowMultipleAnimationHits = false;
        Check(attack.TryStart(), "single hit starts");
        attack.TriggerAnimationHit();
        attack.Cancel(true);
        Check(Restored() && attack.TryStart(), "cancel drops early hit");
        attack.Tick(attack.WarmupDuration + .001);
        Check(attack.Hits == 2, "no early hit from previous attack");
        attack.TriggerAnimationHit();
        attack.TriggerAnimationHit();
        Check(attack.Hits == 3, "single hit only");
        attack.Cancel(true);
        attack.AllowMultipleAnimationHits = true;
        Check(attack.TryStart(), "real counter starts");
        attack.Tick(attack.WarmupDuration + .001);
        actor.TakeDamage(10, player.GlobalPosition, player, DamageSource.ThrowImpact);
        Check(Restored() && attack.Completions == 1 && actor.StateMachine.CurrentState is EnemyHitState,
            "throw interrupts through armor without natural completion");
        attack.TriggerAnimationHit();
        Check(attack.Hits == 3, "late animation event after interrupt ignored");
        actor.QueueFree();
        await Frames(4);
    }
}
