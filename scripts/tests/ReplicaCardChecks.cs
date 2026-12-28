#if DEBUG
using System.Linq;
using System.Threading.Tasks;
using Godot;
using Kuros.Builds.BuildCore;
using Kuros.Builds.Replica;
using Kuros.Core;
using Kuros.Core.Events;
using Kuros.Managers;
using Kuros.Systems;
using Kuros.UI;

public partial class ReplicaCoreProbe
{
    private async Task BurstChecks(Node2D room, SamplePlayer player, ReplicaCoreEffect core, ShaderMaterial disk)
    {
        var manager = BuildSelectionManager.Instance;
        void Pick(string suffix)
        {
            var card = manager.FindEffectById("BuildReplica_" + suffix);
            Check(card != null && manager.DebugPick(player, manager.EffectPool.IndexOf(card)), $"burst selected {suffix}");
        }
        Pick("A_006");
        Pick("A_006");
        Pick("B_004");
        Aim(player, new(0, -100));
        player.FlipFacing(true);
        var target = Guard(room, new(130, 0));
        target.DamageMergeWindow = 0;
        // 每 0.3 秒开关一轮，在 2.5 秒残留窗口内连续操作八次。
        for (int count = 1; count <= 2; count++)
        {
            if (count == 2) Pick("B_006");
            core.State.Battery = 1;
            for (int i = 0; i < 8; i++)
            {
                await Key();
                await Frames(4);
                if (i == 0)
                {
                    Check(core.Deployed && core.NextPlayerPercent == (count == 1 ? 10 : 12)
                        && core.Battery > .98f, "first deployment free, next group pays the correct surcharge");
                    Check(disk.GetShaderParameter("overload").AsSingle() is > .8f and < 1,
                        "a successful deployment lights the overload tick");
                    Capture($"overload-{count}");
                }
                await Key();
                if (i == 3)
                {
                    float expected = count == 1 ? .353333f : .224f;
                    Check(core.LingeringCount == 4 * count && Mathf.Abs(core.Battery - expected) < .001f,
                        $"four recalls pay 0/10/20/30 percent times group rate, remaining {core.Battery}");
                }
                if (i == 4)
                {
                    Check(!core.Deployed && core.LingeringCount == 4 * count && core.OverloadRemaining < .65 &&
                          Mathf.Abs(core.Battery - (count == 1 ? .353333f : .224f)) < .001f,
                        "insufficient charge preserves residuals, battery and original timer");
                    Capture($"blocked-{count}");
                }
            }
            int bodies = room.GetChildren().OfType<PlayerReplica>().Count(AttackContext.Live);
            float battery = core.Battery;
            int health = target.CurrentHealth;
            player.PerformAttackCheck();
            await Frames(14);
            GD.Print($"[ReplicaCoreProbe] {count} per cast, after 8 cycles: {bodies} copies, {battery:P2} battery, punch {health - target.CurrentHealth} vs base {player.AttackDamage}");
            Check(bodies == 6 * count && health - target.CurrentHealth == (count == 1 ? 40 : 70),
                "one-second timeout allows a fresh free start before old residuals expire");
            await Frames(155);
            Check(!core.Deployed && core.LingeringCount == 0 && !room.GetChildren().OfType<PlayerReplica>().Any(),
                "burst leaves no orphaned copies");
        }
        target.QueueFree();
        core.State.Battery = 1;
        await Key();
        await Key();
        core.State.Battery = .11f;
        double timer = core.OverloadRemaining;
        await Key();
        Check(!core.Deployed && core.LingeringCount == 2 && core.Battery == .11f &&
              core.OverloadRemaining < timer && core.NextPlayerPercent == 12, "11% cannot partially deploy a 12% pair");
        await Frames(60);
        Check(core.NextPlayerPercent == 0 && core.OverloadRemaining == 0, "timeout clears cost");
        Check(disk.GetShaderParameter("overload").AsSingle() == 0, "the overload tick disappears when the window ends");
        await Key();
        Check(core.Deployed && core.Battery > .1f, "free restart with low charge");
        manager.ClearBuildState();
    }

    private async Task PreviewCards(System.Func<int, BuildEffectDefinition> getCard, string prefix, params int[] starts)
    {
        if (DisplayServer.GetName() != "headless")
        {
            await Frames(5);
            foreach (int start in starts)
            {
                var layer = new CanvasLayer { Layer = 4 };
                AddChild(layer);
                var window = GD.Load<PackedScene>("res://scenes/ui/windows/BuildSelectionWindow.tscn")
                    .Instantiate<BuildSelectionWindow>();
                layer.AddChild(window);
                window.ShowWindow(Enumerable.Range(start, 3).Select(getCard).ToList(), _ => { });
                await Frames(65);
                Capture($"{prefix}-{start}");
                window.CloseWindow(immediate: true);
                layer.QueueFree();
                await Frames(4);
            }
        }
    }

    private async Task CardChecks(Node2D room, Node2D other, SamplePlayer player, ReplicaCoreEffect core, ReplicaGauge panel)
    {
        var manager = BuildSelectionManager.Instance;
        BuildEffectDefinition Card(int n) => manager.FindEffectById($"BuildReplica_A_{n:000}")!;
        var cards = manager.EffectPool.Where(c => c.EffectId.StartsWith("BuildReplica_A_")).ToList();
        Check(cards.Select(c => c.EffectId).Distinct().Count() == 6 &&
            cards.All(c => c.BuildClass == "Replica" && c.Icon?.ResourcePath == "res://assets/art/godot_icon.png"
                && c.Weight == 10 && c.GetTierValues()?.Length == c.MaxStacks
                && !c.BuildDescriptionWithValues(0).Contains('{'))
            && cards.Count(c => c.Rarity == BuildRarity.Common) == 4
            && cards.Count(c => c.Rarity == BuildRarity.Rare) == 2
            && cards.Select(c => c.FamilyKey).Distinct().Count() == 5,
            "six registered Replica cards with five families, godot icon and resolved tiers");
        await PreviewCards(Card, "cards", 1, 4);
        void Pick(int n)
        {
            var card = Card(n);
            Check(card != null && manager.DebugPick(player, manager.EffectPool.IndexOf(card))
                && player.EffectController.GetEffect(card.EffectId) != null, $"A{n:000} selected via build manager");
        }

        Pick(1);
        await Key();
        float charge = core.Battery;
        await Frames(30);
        Check(Mathf.Abs(charge - core.Battery - .045f) < .002f, "A001 I drains 9%/s");
        await Key();
        charge = core.Battery;
        await Frames(18);
        Check(Mathf.Abs(core.Battery - charge - .027f) < .002f, "A001 I recharges 9%/s");
        Check(manager.GetPickContext(Card(2))?.ResultStacks == 2, "A002 previews replacement at tier II");
        Pick(2);
        Check(manager.ActiveStacksOf(Card(2).EffectId) == 2 && player.EffectController.GetEffect(Card(1).EffectId) == null,
            "A002 replaces A001 without leaving its modifier");
        await Summon(room, player, core, "Normal_guard3");
        charge = core.Battery;
        await Frames(30);
        Check(Mathf.Abs(charge - core.Battery - .048f) < .002f, "A002 II scales guard3 from 8 to 9.6%/s");
        await Key();
        charge = core.Battery;
        await Frames(12);
        Check(Mathf.Abs(core.Battery - charge - .024f) < .002f, "A002 II recharges 12%/s");
        Pick(1);
        Check(manager.ActiveStacksOf(Card(1).EffectId) == 3, "reverse again caps at tier III");

        Pick(3);
        Aim(player, Vector2.Right * 1400);
        await Key();
        Check(core.Projection != null && core.Projection.GlobalPosition.DistanceTo(player.GlobalPosition + Vector2.Right * 600) < .1f,
            "A003 I expands player deployment to 600");
        await Key();
        Pick(3);
        Aim(player, Vector2.Up * 1200);
        await Key(32);
        Check(core.Projection != null && core.Projection.GlobalPosition.DistanceTo(player.GlobalPosition + Vector2.Up * 480) < .1f,
            "A003 II expands enemy deployment to 480 vertically");
        await Key();
        Aim(player, Vector2.Right);
        await Key();
        Check(core.Projection != null && core.Projection.GlobalPosition.DistanceTo(player.GlobalPosition + Vector2.Right * 240) < .1f,
            "A003 preserves inner radius");
        await Key();

        Pick(4);
        core.State.Battery = .4f;
        var target = Guard(room, new(130, 0));
        var remote = Guard(other, new(130, 0));
        player.FlipFacing(true);
        await Frames(5);
        charge = core.Battery;
        remote.TakeDamage(1, null, player);
        target.TakeDamage(1, null, player, DamageSource.EffectBonus);
        target.TakeDamage(1, null, player, DamageSource.AreaEffect);
        target.TakeDamage(1, null, remote);
        Check(core.Battery == charge, "A004 ignores other rooms, bonus, persistent area and non-owner damage");
        player.PerformAttackCheck();
        Check(Mathf.IsEqualApprox(core.Battery, charge + .03f), "A004 real player punch charges on acceptance");
        target.TakeDamage(1, null, player);
        Check(Mathf.IsEqualApprox(core.Battery, charge + .03f), "A004 melee charges immediately once inside damage merge window");
        await Frames(65);
        Pick(4);
        charge = core.Battery;
        target.TakeDamage(1, null, player, DamageSource.ThrowImpact);
        Check(Mathf.IsEqualApprox(core.Battery, charge + .05f), "A004 II throw charges 5% after cooldown");
        Aim(player, Vector2.Up * 240);
        await Key();
        await Frames(65);
        charge = core.Battery;
        target.TakeDamage(1, null, player);
        target.TakeDamage(1, null, player);
        await Key();
        await Frames(12);
        Check(core.Battery < charge + .03f, "A004 hit with projection cannot pay out after recall");
        target.QueueFree();
        remote.QueueFree();
        await Frames(4);

        Pick(5);
        core.State.Battery = 1;
        await Key();
        var bait = core.Projection!;
        Area2D HitArea(GameActor copy) => ReplicaFeedbackArea.LureArea(copy, player)!;
        var point = bait.GlobalPosition;
        var first = Guard(room, point + new Vector2(150, 0));
        var second = Guard(room, point + new Vector2(220, 0));
        var third = Guard(room, point + new Vector2(290, 0));
        var elite = Guard(room, point + new Vector2(-120, 0));
        elite.GrantsCompanionStar = true;
        var foreign = Guard(other, point + new Vector2(-165, 0));
        var busy = Guard(room, point + new Vector2(-200, 0));
        var prior = new object();
        Check(busy.TryDistract(prior, player, player.CombatHitArea!), "existing distraction acquired");
        await Frames(20);
        Check(first.CombatTarget == bait && second.CombatTarget == bait && !third.Distracted
            && !foreign.Distracted && !elite.Distracted && busy.CombatTarget == player && busy.Distracted,
            "A005 fills vacancies after deployment and respects room, elite, limit and other lure");
        first.GlobalPosition += Vector2.Right * 650;
        await Frames(195);
        Check(!first.Distracted && second.CombatTarget == bait && third.CombatTarget == bait,
            "A005 keeps luring beyond 3 seconds and replaces out-of-range targets");
        Pick(5);
        first.GlobalPosition = point + new Vector2(150, 0);
        await Frames(20);
        Check(first.CombatTarget == bait && second.CombatTarget == bait && third.CombatTarget == bait,
            "A005 II upgrades active bait to three targets");
        int hp = bait.CurrentHealth;
        charge = core.Battery;
        DamageDispatcher.DealDamage(HitArea(bait), 10, attacker: foreign);
        DamageDispatcher.DealDamage(HitArea(bait), 0, attacker: first);
        DamageDispatcher.DealDamage(HitArea(bait), 10, attacker: player);
        Check(core.Battery == charge, "A005 ignores invalid feedback");
        bool consumed = DamageDispatcher.DealDamage(HitArea(bait), 10, attacker: first);
        DamageDispatcher.DealDamage(HitArea(bait), 10, attacker: second);
        Check(!consumed && hp == bait.CurrentHealth && Mathf.IsEqualApprox(core.Battery, charge - .04f),
            "A005 two hits cost 4% once, without consuming the attack or damaging the copy");
        await Frames(32);
        charge = core.Battery;
        DamageDispatcher.DealDamage(HitArea(bait), 10, attacker: second);
        Check(Mathf.IsEqualApprox(core.Battery, charge - .04f), "A005 hit costs resume after cooldown");
        await Key();
        Check(!first.Distracted && !second.Distracted && !third.Distracted && busy.Distracted,
            "recall releases only this lure");
        busy.ReleaseDistraction(prior);
        foreach (var enemy in new[] { first, second, third, elite, foreign, busy }) enemy.QueueFree();
        await Frames(5);

        // 原生攻击必须真的锁定投影并打到反馈区。保持玩家在敌人的近战距离之外。
        Aim(player, Vector2.Right * 600);
        core.State.Battery = 1;
        await Key();
        var decoy = core.Projection!;
        var attacker = SpawnModel(room, "Normal_guard1", decoy.GlobalPosition + Vector2.Right * 145);
        int health = player.CurrentHealth;
        bool charged = false;
        for (int i = 0; i < 300 && !charged; i++)
        {
            charge = core.Battery;
            await Frames();
            charged = charge - core.Battery > .035f;
        }
        Check(charged && attacker.CombatTarget == decoy && player.CurrentHealth == health,
            $"native guard attacks decoy and costs battery, charge={core.Battery}, target={attacker.CombatTarget?.Name}");
        attacker.QueueFree();
        await Key();
        await Frames(35);

        Pick(6);
        Aim(player, Vector2.Up * 240);
        core.State.Battery = .75f;
        await Key();
        var older = core.Projection!;
        await Key();
        charge = core.Battery;
        Check(!core.Deployed && core.LingeringCount == 1 && IsInstanceValid(older),
            "A006 frees the command slot and keeps the original copy");
        var victim = Guard(room, older.GlobalPosition + Vector2.Right * 130);
        await Frames(14);
        player.PerformAttackCheck();
        await Frames(12);
        Check(victim.CurrentHealth < victim.MaxHealth && victim.CombatTarget == older && core.Battery == charge,
            "lingering twin keeps attacking and luring without natural drain or recharge");
        victim.TakeDamage(1, null, player);
        Check(core.Battery == charge, "lingering alone still prevents A004 charge");
        victim.QueueFree();
        Aim(player, Vector2.Down * 240);
        await Key();
        var newer = core.Projection!;
        await Key();
        charge = core.Battery;
        Check(core.LingeringCount == 2 && older != newer && IsInstanceValid(older), "repeated manual recalls coexist");
        var disk = (ShaderMaterial)panel.Disk.Material;
        bool BatteryOnly() => panel.Percent.IsVisibleInTree()
            && panel.FindChildren("*", "Label", true, false).Count == 1
            && panel.Percent.Text == $"{Mathf.CeilToInt(core.Battery * 100f)}%";
        Check(BatteryOnly() && !disk.GetShaderParameter("deployed").AsBool(),
            "two residual copies leave the stored portrait and battery without a counter");
        Capture("lingering-twins");
        await Frames(49);
        Check(!IsInstanceValid(older) && IsInstanceValid(newer) && core.LingeringCount == 1 && core.Battery == charge,
            "independent 1.5s expirations, no recharge between expirations");
        Check(BatteryOnly(), "A006 first expiry leaves only the battery readout");
        await Frames(42);
        Check(!IsInstanceValid(newer) && core.LingeringCount == 0 && core.Battery > charge,
            "last expiry resumes natural recharge");
        Check(BatteryOnly(), "A006 last expiry leaves only the battery readout");

        // 同一落点反复短按，两个残留和一个活动分身都应独立出拳。
        Aim(player, Vector2.Up * 240);
        for (int i = 0; i < 5; i++) await Key();
        var stackTarget = Guard(room, Vector2.Up * 240 + Vector2.Right * 130);
        await Frames(5);
        player.FlipFacing(true);
        player.PerformAttackCheck();
        await Frames(14);
        Check(core.LingeringCount == 2 && core.Deployed && stackTarget.MaxHealth - stackTarget.CurrentHealth
            == 3 * Mathf.RoundToInt(player.AttackDamage * core.PlayerDamageRatio),
            "same-point burst stacks three separate attacks");
        stackTarget.QueueFree();
        await Key();
        await Frames(95);

        Pick(6);
        Aim(player, Vector2.Up * 240);
        var gunner = await Summon(room, player, core, "Normal_guard3");
        var profile = gunner.CombatProfile!;
        await Key();
        var threat = Guard(room, gunner.GlobalPosition + Vector2.Right * 240);
        await Frames(20);
        Check(gunner.CombatTarget == threat && threat.CombatTarget == gunner && !profile.IsCancelled,
            "lingering guard reacquires a new enemy and acts as a lure");
        Aim(player, Vector2.Down * 240);
        await Key();
        var twin = core.Projection!;
        Check(core.LingeringCount == 1 && twin is PlayerReplica && IsInstanceValid(gunner),
            "a player copy can be active alongside a lingering enemy");
        Check(BatteryOnly() && disk.GetShaderParameter("deployed").AsBool()
            && disk.GetShaderParameter("portrait_index").AsInt32() == 0,
            "active player portrait takes precedence over the lingering gunner");
        charge = core.Battery;
        DamageDispatcher.DealDamage(HitArea(gunner), 10, attacker: threat);
        DamageDispatcher.DealDamage(HitArea(twin), 10, attacker: threat);
        Check(Mathf.IsEqualApprox(core.Battery, charge - .04f), "all copies share the A005 hit interval");
        await Frames(25);
        Capture("active-and-lingering");
        await Frames(60);
        Check(IsInstanceValid(gunner) && !profile.IsCancelled, "tier II survives beyond tier I duration");
        await Frames(40);
        Check(!IsInstanceValid(gunner) && profile.IsCancelled && core.Projection == twin && !threat.Distracted,
            "guard expiration cancels only its own attacks and lure");
        await Key();
        await Key();
        core.State.Battery = .02f;
        var current = core.Projection!;
        DamageDispatcher.DealDamage(HitArea(twin), 10, attacker: threat);
        await Frames(3);
        Check(!IsInstanceValid(twin) && !IsInstanceValid(current) && core.LingeringCount == 0 && core.Exhausted,
            "hit on lingering copy depletes battery, clears every copy and locks restart");
        threat.QueueFree();
        core.State.Battery = .6f;
        await Frames(4);
        await Key();
        older = core.Projection!;
        await Key();
        await Key();
        newer = core.Projection!;
        Check(core.LingeringCount == 1 && IsInstanceValid(older) && IsInstanceValid(newer),
            "active and lingering copies present before room transition");
        player.Reparent(other);
        await Frames(4);
        Check(core.LingeringCount == 0 && !core.Deployed && !IsInstanceValid(older) && !IsInstanceValid(newer),
            "changing rooms clears both active and lingering copies");
        player.Reparent(room);
        await Frames(4);
        // Reparent 使 EffectController 退树并清空效果。按战斗场景的恢复入口重建核心与已选卡。
        Check(player.EffectController.GetEffect<ReplicaCoreEffect>() == null, "tree exit unloaded core before restoration");
        manager.RestoreBuildState(player);
        core = player.EffectController.GetEffect<ReplicaCoreEffect>()!;
        Check(core.EffectiveDeployRange == 720 && core.LingeringCount == 0
            && player.EffectController.GetEffect<ReplicaLingerEffect>()?.CurrentStacks == 2
            && player.EffectController.GetEffect<ReplicaEnergyEffect>()?.CurrentStacks == 3
            && player.EffectController.GetEffect(Card(2).EffectId) == null, "restore active tiers only, without old copies");
        Aim(player, Vector2.Up * 240);
        await Key();
        older = core.Projection!;
        await Key();
        Check(core.LingeringCount == 1 && IsInstanceValid(older), "restored residual active before core switch");
        Check(manager.EquipCore(player, manager.CorePool.Single(c => c.CoreId == "MachineCore")), "switch away with residual copy");
        await Frames(5);
        Check(!IsInstanceValid(older) && manager.EquipCore(player, manager.CorePool.Single(c => c.CoreId == "ReplicaCore")),
            "switch cancels residual copy and permits reinstall");
        core = player.EffectController.GetEffect<ReplicaCoreEffect>()!;
        Check(core.EffectiveDeployRange == 720, "reinstalled core reads existing tier II range");
        manager.ClearBuildState();
    }
}
#endif
