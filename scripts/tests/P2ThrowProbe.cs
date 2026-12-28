using System.Linq;
using System.Threading.Tasks;
using Godot;
using Kuros.Actors.Enemies.Attacks;
using Kuros.Companions;
using Kuros.Core;
using Kuros.Core.Events;
using Kuros.Items;
using Kuros.Items.World;
using Kuros.Scenes;
using Kuros.Systems.Inventory;

public partial class P2TaskProbe
{
    private async Task CheckThrowSupport(Node2D world, SamplePlayer player, P2CompanionController partner,
        P2SupportSkillDefinition definition)
    {
        // 与治疗、护盾相同，在独立副本上验证 15 秒冷却，允许 Inspector 临时调短试玩。
        definition = (P2SupportSkillDefinition)definition.Duplicate();
        definition.CooldownSeconds = 15;
        var origin = player.GlobalPosition;
        float speed = partner.FollowSpeed;
        float roamSpeed = partner.FreeRoamSpeed;
        partner.FollowSpeed = partner.FreeRoamSpeed = 10;
        partner.GlobalPosition = origin + Vector2.Right * 300;
        var layout = new Node2D { Name = "SideRoom", Position = new(-300, 160), Rotation = .15f };
        world.AddChild(layout);
        var room = new RoomScope2D { Bounds = new Rect2(-800, -500, 1600, 1000) };
        world.AddChild(room);
        room.GlobalPosition = origin;
        var other = new RoomScope2D { Bounds = room.Bounds };
        world.AddChild(other);
        other.GlobalPosition = origin + Vector2.Right * room.Bounds.Size.X;

        SampleEnemy Spawn(Vector2 offset)
        {
            var guard = GD.Load<PackedScene>("res://scenes/actors/characters/Enemy_Normal_guard1.tscn").Instantiate<SampleEnemy>();
            guard.Position = layout.ToLocal(origin + offset);
            layout.AddChild(guard);
            // 保留 GameActor 的伤害合并计时，仅禁用自主走位与选招。
            foreach (var movement in guard.GetChildren().OfType<EnemyChaseMovement>())
                movement.ProcessMode = ProcessModeEnum.Disabled;
            guard.StateMachine!.ProcessMode = ProcessModeEnum.Disabled;
            return guard;
        }
        var close = Spawn(new(100, 130));
        var far = Spawn(new(470, -90));
        var inventory = player.InventoryComponent!;
        var previous = inventory.QuickBar;
        int selected = inventory.SelectedQuickBarSlot;
        var bar = new InventoryContainer { Name = "SupportItems", SlotCount = inventory.GetUnlockedWeaponSlots() };
        world.AddChild(bar);
        inventory.SetQuickBar(bar);
        inventory.SelectedQuickBarSlot = 0;
        var weapon = (ItemDefinition)GD.Load<ItemDefinition>("res://resources/items/Weapon_Throw_MetalSpike.tres").Duplicate();
        weapon.EffectEntries = new(); // 只检查飞行碰撞，避免落地陷阱影响后续测试。
        var held = new InventoryItemStack(weapon, 1);
        var first = new InventoryItemStack(weapon, 1);
        var second = new InventoryItemStack(weapon, 1);
        bar.SetStack(0, held);
        bar.SetStack(1, first);
        bar.SetStack(2, second);
        var furniture = new InventoryItemStack(new ItemDefinition { IsThrowable = true }, 1);
        bar.SetStack(1, furniture);
        inventory.ReservedQuickBarSlots.Add(2);
        Check(!ThrowWeaponLauncher.CanLaunchForSupport(player, 0, held)
            && !ThrowWeaponLauncher.CanLaunchForSupport(player, 1, furniture)
            && !ThrowWeaponLauncher.CanLaunchForSupport(player, 2, second), "throw excludes held, furniture and reserved slots");
        bar.SetStack(1, first);
        inventory.ReservedQuickBarSlots.Remove(2);
        var anchor = partner.Tasks!.Carrier!.HeldVisualAnchor!;
        int visuals = anchor.GetChildCount();
        P2SupportExecutor Equip(string branch)
        {
            var skill = definition.CreateSkill(branch);
            var next = new P2SupportExecutor { AllowLoadoutChanges = true, EquippedSkills = new() { skill } };
            partner.AddChild(next);
            return next;
        }
        var shield = GD.Load<P2SupportSkillDefinition>("res://resources/companions/skills/Shield.tres");
        var priority = new P2SupportExecutor { EquippedSkills = new() { definition, shield } };
        partner.AddChild(priority);
        await Until(() => partner.Treatment != null);
        Check(partner.Treatment!.Settings is P2ShieldSkillHandler && !first.IsThrowOnCooldown,
            "later shield slot takes priority over ready throw");
        priority.Free();
        var probe = Equip("");
        var equipped = probe.GetSlot(0)!;
        Check(equipped.Handler is P2ThrowSkillHandler { CounterOnly: false, EvaluateLast: true }
            && !probe.ManualChoices(origin).Any() && !probe.TryManual(new(equipped, "throw", origin))
            && !probe.TryExecute(SupportDecision.TriggerSupportSkill("local", "automatic", definition.SkillId)),
            "throw is automatic only");
        await Until(() => partner.Treatment?.Acting == true);
        Check(Mathf.IsEqualApprox(partner.GlobalPosition.Y, close.GlobalPosition.Y)
            && anchor.GetChildCount() > visuals && !first.IsThrowOnCooldown,
            "throw aligns with enemy nearest player and shows weapon before impact");
        inventory.SelectedQuickBarSlot = 1;
        await Until(() => partner.Treatment == null, 5);
        Check(!first.IsThrowOnCooldown && !second.IsThrowOnCooldown && anchor.GetChildCount() == visuals,
            "player takes priority during windup without substitute or cooldown");
        inventory.SelectedQuickBarSlot = 0;
        await Until(() => partner.Treatment?.Acting == true);
        bar.SetStack(1, new(weapon, 1));
        await Until(() => partner.Treatment == null, 5);
        Check(!first.IsThrowOnCooldown && !bar.GetStack(1)!.IsThrowOnCooldown, "same item replacement invalidates exact stack");
        bar.SetStack(1, first);
        await Until(() => partner.Treatment?.Acting == true);
        close.GlobalPosition = other.GlobalPosition;
        await Until(() => partner.Treatment == null, 5);
        Check(!first.IsThrowOnCooldown && !second.IsThrowOnCooldown, "target leaving room cancels without redirecting");
        close.GlobalPosition = origin + new Vector2(100, 130);
        await Until(() => partner.Treatment?.Acting == true);
        partner.Stun(.2f);
        await Frames(3);
        Check(partner.Treatment == null && !first.IsThrowOnCooldown && anchor.GetChildCount() == visuals,
            "stun releases temporary throw visual and leaves weapon ready");
        await Until(() => partner.Treatment?.Acting == true);
        close.Free();
        await Until(() => partner.Treatment == null, 5);
        Check(!first.IsThrowOnCooldown && !second.IsThrowOnCooldown && anchor.GetChildCount() == visuals,
            "unloaded target cancels pending throw even with a second reachable enemy");
        close = Spawn(new(100, 130));
        await Until(() => first.IsThrowOnCooldown);
        Check(!held.IsThrowOnCooldown && !second.IsThrowOnCooldown && first.Quantity == 1 && bar.GetStack(1) == first
            && inventory.SelectedQuickBarSlot == 0
            && probe.GetSupportSkillCooldownRemainingSeconds(definition.SkillId) is > 14.9f and <= 15f,
            "successful throw starts both weapon and support cooldowns");
        var copy = FindChildren("*", "", true, false).OfType<RigidBodyWorldItemEntity>()
            .Single(n => n.IsDisposableCopy && n.LastDroppedBy == player && n.IsInThrowLifecycle);
        Check(copy.GlobalPosition.DistanceTo(partner.GlobalPosition) < 1 && copy.OverrideThrowDistance > 0,
            "throw originates at companion with player attribution");
        first.ThrowCooldownRemaining = 0;
        // 只推进支援计时，避免场景中的敌人和飞行道具也跳过 15 秒。
        probe._PhysicsProcess(14);
        Check(partner.Treatment == null && probe.GetSupportSkillCooldownRemainingSeconds(definition.SkillId) > 0,
            "ready weapons cannot bypass the support cooldown");
        probe._PhysicsProcess(1);
        await Until(() => second.IsThrowOnCooldown);
        Check(!first.IsThrowOnCooldown && !held.IsThrowOnCooldown && probe.TotalDecisionApplied == 2,
            "next action rotates to second weapon even if first is ready");
        probe._PhysicsProcess(definition.CooldownSeconds);
        await Until(() => partner.Treatment?.Acting == true);
        Check(probe.EquipSlot(0, "") && partner.Treatment == null && !first.IsThrowOnCooldown,
            "unequip aborts pending throw");
        probe.Free();
        close.Free();
        await Frames(3);
        probe = Equip(definition.Branches.Single(b => b.OverrideHandler is P2ThrowSkillHandler { CounterOnly: true }).Id);
        await Frames(20);
        Check(partner.Treatment == null && !first.IsThrowOnCooldown && anchor.GetChildCount() == visuals,
            "counter throw waits without a window");
        var attack = new EnemyAttackTemplate {
            StunInterruptOnDamage = true, InterruptDamageSources = DamageSourceFilter.Throwable,
            MaxAllowedAngleToPlayer = 180, StunDuringWarmup = false
        };
        far.AddChild(attack);
        attack.Initialize(far);
        Check(attack.TryStart() && !far.CanInterruptWith(DamageSource.ThrowImpact), "disabled phase is not a counter window");
        await Frames(15);
        Check(partner.Treatment == null, "non-interruptible attack cannot start counter throw");
        attack.StunDuringWarmup = true;
        Check(ThrowWeaponLauncher.CanLaunchForSupport(player, 1, first) && partner.CanApproachForSupport &&
            Mathf.Abs(far.GlobalPosition.X - partner.GlobalPosition.X) <= ThrowWeaponLauncher.SupportRange(player, first)
            && P2SupportPath.IsPointClear(player, room, new(partner.GlobalPosition.X, far.GlobalPosition.Y)),
            "counter fixture has a usable weapon and reachable target");
        Check(far.CanInterruptWith(DamageSource.ThrowImpact) && !far.CanInterruptWith(DamageSource.DirectAttack),
            "counter query uses the running attack's actual damage filter");
        int counters = 0;
        void Record(GameActor target, GameActor? attacker)
        {
            if (target == far && attacker == player) counters++;
        }
        CombatChallengeEvents.CounterSucceeded += Record;
        try
        {
            int hp = far.CurrentHealth;
            await Until(() => partner.Treatment?.Acting == true);
            attack.Cancel(clearCooldown: true);
            await Until(() => first.IsThrowOnCooldown);
            Check(!far.CanInterruptWith(DamageSource.ThrowImpact) && probe.TotalDecisionApplied == 1,
                "closing the window during windup still launches at locked target");
            await Frames(65);
            Check(far.CurrentHealth < hp && counters == 0, "late impact damages the original target without counter credit");
            first.ThrowCooldownRemaining = 0;
            Check(attack.TryStart(), "counter window can reopen");
            probe._PhysicsProcess(definition.CooldownSeconds);
            await Until(() => first.IsThrowOnCooldown);
            Check(attack.IsRunning && counters == 0, "throw launch does not grant a counter");
            await Until(() => !attack.IsRunning, 50);
            Check(counters == 1 && !far.CanInterruptWith(DamageSource.ThrowImpact),
                "real throw impact interrupts the active attack and credits player once");
        }
        finally { CombatChallengeEvents.CounterSucceeded -= Record; }
        probe.Free();

        // 普通「前往」到点后只能从实际停下的位置出手。保留自由行动时的纵向对齐用例。
        far.Free();
        var tasks = partner.Tasks!;
        var standbyPoint = new Vector2(partner.GlobalPosition.X, origin.Y);
        float slowSpeed = partner.FollowSpeed;
        partner.FollowSpeed = speed;
        Check(tasks.TryCommand(P2TaskKind.HoldPosition, standbyPoint, allowStandbySupport: true),
            "normal standby command accepted before throw");
        long standbyId = tasks.TaskId;
        await Until(() => tasks.Stage == P2TaskStage.Holding);
        var atRest = partner.GlobalPosition;
        bool HoldingHere() => tasks.Active && tasks.TaskId == standbyId && tasks.Kind == P2TaskKind.HoldPosition
            && tasks.Stage == P2TaskStage.Holding && tasks.OrderPosition.IsEqualApprox(standbyPoint)
            && partner.GlobalPosition.IsEqualApprox(atRest);
        first.ThrowCooldownRemaining = 0;
        probe = Equip("");
        var settings = (P2ThrowSkillHandler)probe.GetSlot(0)!.Handler!;
        float dx = ThrowWeaponLauncher.SupportRange(player, first) / 2;
        var enemy = Spawn(atRest - origin + new Vector2(dx, settings.RowTolerance + 1));
        await Frames(20);
        Check(HoldingHere() && partner.Treatment == null && probe.TotalDecisionApplied == 0 && !first.IsThrowOnCooldown,
            "standby skips an out-of-row target without aligning or consuming a weapon");
        enemy.GlobalPosition = atRest + new Vector2(dx, settings.RowTolerance / 2);
        await Until(() => !HoldingHere() || partner.Treatment?.Acting == true);
        Check(HoldingHere() && anchor.GetChildCount() > visuals && !first.IsThrowOnCooldown,
            "standby winds up in place for an enemy inside row tolerance");
        await Until(() => !HoldingHere() || first.IsThrowOnCooldown);
        Check(HoldingHere() && probe.TotalDecisionApplied == 1 && anchor.GetChildCount() == visuals,
            "stationary throw preserves the original standby point and task id");
        probe.Free();
        tasks.Cancel();
        partner.FollowSpeed = slowSpeed;
        room.Free();
        other.Free();
        await Frames(35);
        enemy.Free();
        await CheckSupportBoomerang(player, bar);
        await CheckThrownCompanion(layout, player, partner, definition, Spawn);
        layout.Free();
        inventory.QuickBar = previous;
        inventory.SelectedQuickBarSlot = selected;
        bar.Free();
        partner.FollowSpeed = speed;
        partner.FreeRoamSpeed = roamSpeed;
        partner.GlobalPosition = origin;
        await Until(() => partner.CanApproachForSupport);
    }
}
