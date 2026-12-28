using System.Linq;
using System.Threading.Tasks;
using Godot;
using Kuros.Actors.Enemies.Attacks;
using Kuros.Companions;
using Kuros.Core;
using Kuros.Effects;
using Kuros.Fx;
using Kuros.Scenes;

public partial class P2TaskProbe
{
    private async Task CheckHologram(Node2D world, SamplePlayer player, P2CompanionController partner,
        P2SupportSkillDefinition definition)
    {
        // 使用正式技能与攻击场景。让玩家留在攻击范围外，只推进要验证的命中窗口。
        var origin = player.GlobalPosition + Vector2.Right * 3000;
        partner.GlobalPosition = origin;
        var group = new Node2D { Position = new(123, -75), Rotation = .17f };
        world.AddChild(group);
        SampleEnemy Spawn(string file)
        {
            var enemy = GD.Load<PackedScene>($"res://scenes/actors/characters/{file}.tscn").Instantiate<SampleEnemy>();
            enemy.Position = group.ToLocal(origin + Vector2.Left * 450);
            group.AddChild(enemy);
            enemy.SetPhysicsProcess(false);
            enemy.StateMachine!.ProcessMode = ProcessModeEnum.Disabled;
            enemy.FlipFacing(true);
            return enemy;
        }
        var guard = Spawn("Enemy_Normal_guard2");
        var probe = new P2SupportExecutor { EquippedSkills = new() { definition.CreateSkill("") } };
        partner.AddChild(probe);
        var slot = probe.GetSlot(0)!;
        probe.CastAutomatic(slot);
        probe.SetPhysicsProcess(false);
        var effect = partner.GetChildren().OfType<YuiHologram>().Single();
        var mat = (ShaderMaterial)effect.Material;
        float Reveal() => mat.GetShaderParameter("reveal").AsSingle();
        float Hit() => mat.GetShaderParameter("disruption").AsSingle();
        var area = partner.SkillHitArea!;
        var oldName = area.Name;
        area.Name = "AlternateReceiver";
        var mirror = ((P2DecoySkillHandler)slot.Handler!).Hologram!.Scene!.Instantiate<YuiHologram>();
        mirror.Projection!.Name = "AlternateRig";
        mirror.Scale = new Vector2(-.8f, .8f);
        group.AddChild(mirror);
        Check(guard.CombatTarget == partner && Reveal() == 0 && Hit() == 1 && mirror.Material != mat,
            "hologram begins attracting during scan, independent materials");
        effect._Process(effect.RevealSeconds * .5);
        DamageDispatcher.DealDamage(area, 5, attacker: player);
        DamageDispatcher.DealDamage(area, 0, attacker: guard);
        DamageDispatcher.DealDamage(area, 5, attacker: guard, allowedFactions: TargetableFactions.Enemy);
        Check(Mathf.IsEqualApprox(Reveal(), .5f) && Hit() == 1, "scan ignores player, zero damage and excluded faction");
        bool Attack() => DamageDispatcher.DealDamage(area, guard.AttackDamage, attacker: guard);
        Check(!Attack() && Hit() == 0 && Mathf.IsEqualApprox(Reveal(), .5f) && !partner.IsStunned
            && ((ShaderMaterial)mirror.Material).GetShaderParameter("disruption").AsSingle() == 1,
            "enemy hit interrupts signal only on struck hologram and passes through");
        mirror.Free();
        effect._Process(effect.HitSeconds * .5);
        Check(!Attack() && Mathf.IsEqualApprox(Hit(), .5f), "repeated hit cannot restart disruption");
        effect._Process(effect.HitSeconds * .5);
        Check(Hit() == 1 && !Attack() && Hit() == 1, "stable interval after recovery");
        effect._Process(effect.HitInterval - (double)effect.HitSeconds);
        Check(Reveal() == 1 && !Attack() && Hit() == 0, "next hit accepted at configured interval");
        void Recover() => effect._Process(Mathf.Max(effect.HitInterval, effect.HitSeconds));
        Recover();

        var otherRoom = new RoomScope2D { Bounds = new Rect2(world.ToLocal(guard.GlobalPosition) - Vector2.One * 100, new Vector2(200, 200)) };
        world.AddChild(otherRoom);
        Check(!Attack() && Hit() == 1, "out-of-room attacker cannot disrupt hologram");
        otherRoom.Free();

        var move = guard.FindChildren("*", "", true, false).OfType<EnemyMoveAttack>().Single();
        var melee = move.GetNode<Area2D>(move.DamageAreaPath);
        guard.GlobalPosition = origin + Vector2.Left * 1500;
        DamageDispatcher.DealDamageFromArea(melee, guard.AttackDamage, guard);
        Check(Hit() == 1, "guard attack away from projection has no feedback");
        guard.GlobalPosition = origin;
        DamageDispatcher.DealDamageFromArea(melee, guard.AttackDamage, guard, passThroughStunSeconds: 1f);
        Check(Hit() == 0 && guard.CombatTarget == partner && partner.IsDecoyActive
            && !partner.IsHit && !partner.IsStunned, "stunning attack only disrupts the renamed projection area");
        Recover();
        guard.GlobalPosition = origin + Vector2.Left * 600;
        var boom = GD.Load<PackedScene>("res://resources/effects/BoomDmgEffect.tscn");
        foreach (var source in new GameActor[] { guard, player })
        {
            var blast = boom.Instantiate<BoomDmgEffect>();
            blast.Attacker = source;
            var offset = source == guard ? Vector2.Up * (blast.Radius * blast.VerticalSquash + 1) : Vector2.Zero;
            blast.Position = group.ToLocal(origin + offset);
            group.AddChild(blast);
            await Frames(2);
            Check(Hit() == 1, "hologram ignores " + (source == guard ? "outside ellipse" : "friendly explosion"));
        }
        var missile = GD.Load<PackedScene>("res://resources/effects/EnemyPrinterMachineMissile01AttackEffect.tscn")
            .Instantiate<EnemyMissileProjectile>();
        missile.Attacker = guard;
        group.AddChild(missile);
        missile._PhysicsProcess(0);
        missile._PhysicsProcess(missile.RiseDuration);
        missile._PhysicsProcess(missile.FallDuration);
        await Frames(2);
        Check(Hit() < 1 && partner.GlobalPosition.IsEqualApprox(origin), "missile blast preserves source and cannot push hologram");
        Recover();
        var paper = GD.Load<PackedScene>("res://shaders/enemy_paperBullet.tscn").Instantiate<EnemyPaperBullet>();
        paper.Attacker = guard;
        paper.Position = world.ToLocal(guard.GlobalPosition);
        world.AddChild(paper);
        await Until(() => Hit() < 1, 40);
        await Until(() => paper.GlobalPosition.X > origin.X, 40);
        Check(!paper.IsQueuedForDeletion() && !partner.IsStunned, "paper bullet disrupts and passes through projection");
        paper.Free();
        Recover();

        var beam = GD.Load<PackedScene>("res://shaders/laser_beamA.tscn").Instantiate<LaserBeamA>();
        beam.Attacker = guard;
        beam.Position = world.ToLocal(guard.GlobalPosition);
        world.AddChild(beam);
        beam._Process(beam.BeamDelay + beam.GrowDuration + .01);
        Check(Hit() == 0 && Mathf.IsEqualApprox(beam.CurrentLength, beam.MaxLength),
            "laser crosses hologram without truncation");
        Recover();
        beam._Process(.01);
        Check(Hit() == 1, "one laser only notifies once");
        beam.Free();

        var tea = GD.Load<PackedScene>("res://resources/effects/TeapotBrokenEffect.tscn").Instantiate<SlowHitAreaEffect>();
        tea.Attacker = guard;
        tea.Position = group.ToLocal(origin);
        group.AddChild(tea);
        await Frames(4);
        Check(Hit() < 1, "teapot area detects projection on entry");
        Recover();
        tea._Process(tea.DamageInterval * .5);
        Check(Hit() == 1, "teapot contact waits for damage tick");
        tea._Process(tea.DamageInterval * .5);
        Check(Hit() == 0, "teapot damage tick disrupts projection again");
        tea.Free();
        Recover();

        var trap = GD.Load<PackedScene>("res://resources/effects/InterferenceZone.tscn").Instantiate<InterferenceZone>();
        trap.Attacker = guard;
        trap.Position = group.ToLocal(origin);
        group.AddChild(trap);
        trap._PhysicsProcess(0);
        Check(Hit() == 1, "trap warning does not disrupt projection");
        trap._Process(trap.WarningDuration);
        await Frames(4);
        Check(Hit() < 1, "armed trap detects projection");
        Recover();
        trap._Process(trap.TriggerFadeDuration + .01);
        trap._PhysicsProcess(.01);
        Check(Hit() == 1 && !trap.IsQueuedForDeletion(), "projection does not consume trap or repeat contact");
        trap.Free();

        var wall = GD.Load<PackedScene>("res://resources/effects/FireWallC_1.tscn").Instantiate<ContactDamageBarrier>();
        wall.Attacker = guard;
        wall.Position = group.ToLocal(origin);
        group.AddChild(wall);
        wall._PhysicsProcess(.01);
        Check(Hit() == 0, "wall detects contact with projection");
        Recover();
        wall._PhysicsProcess(wall.ContactDamageInterval * .5);
        Check(Hit() == 1, "wall contact respects interval");
        wall._PhysicsProcess(wall.ContactDamageInterval);
        Check(Hit() == 0, "projection does not destroy wall");
        wall.Free();
        Recover();

        var wave = GD.Load<PackedScene>("res://resources/effects/RingShockwave.tscn").Instantiate<ShockwaveController>();
        wave.Attacker = guard;
        wave.Position = world.ToLocal(origin);
        world.AddChild(wave);
        wave._PhysicsProcess(wave.TargetHitRadius * 2 / wave.ExpandSpeed);
        Check(Hit() == 0 && !partner.IsStunned, "shockwave crosses projection");
        Recover();
        wave._PhysicsProcess(.01);
        Check(Hit() == 1, "shockwave only triggers once");
        wave.Free();
        var fragments = new Node2D { Position = world.ToLocal(origin) };
        world.AddChild(fragments);
        var burst = GD.Load<PackedScene>("res://resources/effects/smash_effect_small.tscn").Instantiate<ParticleBurst>();
        burst.Attacker = guard;
        fragments.AddChild(burst);
        burst._Process(burst.SpawnDuration);
        var stones = fragments.GetChildren().OfType<ParabolicProjectile>().ToArray();
        Check(stones.Length > 0 && stones.All(s => s.Attacker == guard), "burst forwards actual attacker to falling stones");
        fragments.Free();
        guard.Free();

        var ball = Spawn("Enemy_D1_corpDoneA");
        probe._PhysicsProcess(0);
        var pinball = ball.FindChildren("*", "", true, false).OfType<EnemyPinballAttack>().Single();
        Check(ball.CombatTarget == partner && pinball.TryStart(), "pinball targets projection");
        pinball.Tick(pinball.WarmupDuration + .01);
        ball.GlobalPosition = origin;
        await Frames(4);
        pinball._PhysicsProcess(.01);
        Check(Hit() < 1 && ball.Velocity.X > 0, "pinball hits without reflecting off projection");
        pinball.Cancel();
        ball.Free();
        Recover();

        foreach (bool dodge in new[] { true, false })
        {
            var enemy = Spawn("Enemy_E1_geishaB");
            probe._PhysicsProcess(0);
            var slash = enemy.FindChildren("*", "", true, false).OfType<EnemyE1GeishaBlinkStrikeAttack>().Single();
            Check(enemy.CombatTarget == partner && slash.TryStart(), "geisha locks projection");
            slash._PhysicsProcess(slash.WarmupDuration);
            slash.Tick(slash.WarmupDuration + .01);
            Check(Hit() == 1, "geisha movement alone causes no disruption");
            if (dodge) partner.GlobalPosition += Vector2.Down * (slash.CorridorHalfWidth + 100);
            slash.TriggerAnimationHit();
            Check((Hit() == 0) == !dodge && !partner.IsStunned && partner.IsDecoyActive,
                "geisha sweep checks actual corridor at hit frame, dodge=" + dodge);
            partner.GlobalPosition = origin;
            slash.Cancel();
            enemy.Free();
        }
        probe.Free();
        area.Name = oldName;
        Check(!partner.IsDecoyActive && (partner.SkillHitArea!.CollisionLayer & IPassThroughHitReceiver.FeedbackLayer) != 0
            && effect.IsQueuedForDeletion(), "unload releases hologram and retains companion contact");
        group.Free();
        partner.GlobalPosition = player.GlobalPosition;
        await Frames(2);
    }
}
