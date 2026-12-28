using System.Linq;
using System.Threading.Tasks;
using Godot;
using Kuros.Actors.Enemies;
using Kuros.Actors.Enemies.Attacks;
using Kuros.Actors.Heroes;
using Kuros.Builds.BuildCore;
using Kuros.Core;
using Kuros.Effects;
using Kuros.Fx;

public partial class ReplicaCoreProbe
{
    private async Task FeedbackChecks(Node2D room, Node2D other, SamplePlayer player, ReplicaCoreEffect core)
    {
        // 两类投影都从正式核心入口部署。物理射击要跨过投影后命中背后的玩家。
        foreach (bool enemy in new[] { false, true })
        {
            player.GlobalPosition = Vector2.Zero;
            player.RestoreHealth(player.MaxHealth);
            if (enemy)
            {
                var copy = await Summon(room, player, core, "Normal_guard3");
                copy.StateMachine.ProcessMode = ProcessModeEnum.Disabled;
                foreach (var movement in copy.GetChildren().OfType<EnemyChaseMovement>())
                    movement.ProcessMode = ProcessModeEnum.Disabled;
            }
            else await Key();
            var actor = core.Projection!;
            var label = enemy ? "guard3" : "twin";
            var origin = actor.GlobalPosition;
            player.GlobalPosition = origin + Vector2.Right * 980;
            var guard = Guard(room, origin + Vector2.Left * 600, 2);
            var remote = Guard(other, guard.GlobalPosition, 2);
            guard.FlipFacing(true);
            var ally = GD.Load<PackedScene>("res://scenes/actors/characters/Enemy_Normal_guard3.tscn")
                .Instantiate<SampleEnemy>();
            ally.ConfigureCombat(new AttackProfile(player, null, TargetableFactions.Enemy));
            ally.Position = room.ToLocal(origin + Vector2.Down * 1500);
            room.AddChild(ally);
            await Frames(25);

            var hit = actor.FindChildren("*", "", true, false).OfType<Area2D>().SingleOrDefault(a =>
                (a.CollisionLayer & IPassThroughHitReceiver.FeedbackLayer) != 0);
            Check(hit != null && DamageDispatcher.ResolveDamageReceiver(hit, TargetableFactions.Player)
                is IPassThroughHitReceiver receiver && receiver.FeedbackArea == hit, label + " has an isolated pass-through area");
            hit!.Name = "RenamedFeedback";
            var material = (ShaderMaterial)actor.VisualGroup!.Material;
            float Disruption() => material.GetShaderParameter("disruption").AsSingle();
            int hp = actor.CurrentHealth, events = 0;
            actor.DamageTakenDetailed += (_, _, _) => events++;
            DamageDispatcher.DealDamage(hit, 10, attacker: player);
            DamageDispatcher.DealDamage(hit, 10, attacker: ally);
            DamageDispatcher.DealDamage(hit, 10, attacker: remote);
            DamageDispatcher.DealDamage(hit, 0, attacker: guard);
            DamageDispatcher.DealDamage(hit, 10, attacker: guard, allowedFactions: TargetableFactions.Enemy);
            Check(Disruption() == 1 && !actor.AcceptsAttackContact, label + " ignores player, ally, foreign room, zero and excluded faction");
            var move = guard.FindChildren("*", "", true, false).OfType<EnemyMoveAttack>().Single();
            var melee = move.GetNode<Area2D>(move.DamageAreaPath);
            DamageDispatcher.DealDamageFromArea(melee, 12, guard, TargetableFactions.Player);
            Check(Disruption() == 1, label + " melee miss");
            guard.GlobalPosition = origin;
            float charge = core.Battery;
            DamageDispatcher.DealDamageFromArea(melee, 12, guard, TargetableFactions.Player, passThroughStunSeconds: 2);
            Check(Disruption() == 0 && core.Battery == charge && guard.CombatTarget == player,
                label + " melee disrupts without retarget or extra drain");
            guard.GlobalPosition = origin + Vector2.Left * 600;
            await Frames(5);
            float phase = Disruption();
            Check(phase is > 0 and < 1 && !DamageDispatcher.DealDamage(hit, 10, attacker: guard)
                && Disruption() == phase, label + " no attack consumption or restarting disruption");
            Capture(label + "-disrupted");
            await Frames(25);
            Check(Disruption() == 1, label + " signal recovers");

            var blast = GD.Load<PackedScene>("res://resources/effects/BoomDmgEffect.tscn").Instantiate<BoomDmgEffect>();
            blast.Attacker = guard;
            blast.Position = room.ToLocal(origin);
            room.AddChild(blast);
            await Frames(3);
            Check(Disruption() < 1 && actor.GlobalPosition.IsEqualApprox(origin), label + " explosion cannot displace projection");
            await Frames(25);

            var tea = GD.Load<PackedScene>("res://resources/effects/TeapotBrokenEffect.tscn").Instantiate<SlowHitAreaEffect>();
            tea.Attacker = guard;
            tea.Position = room.ToLocal(origin);
            room.AddChild(tea);
            await Frames(4);
            Check(Disruption() < 1, label + " area with player-only body mask still passes feedback");
            tea.Free();
            await Frames(25);

            player.GlobalPosition = origin + new Vector2(950, 950);
            var beam = GD.Load<PackedScene>("res://shaders/laser_beamA.tscn").Instantiate<LaserBeamA>();
            beam.Attacker = guard;
            beam.Position = room.ToLocal(guard.GlobalPosition);
            room.AddChild(beam);
            beam._Process(beam.BeamDelay + beam.GrowDuration + .01);
            Check(Disruption() == 0 && Mathf.IsEqualApprox(beam.CurrentLength, beam.MaxLength),
                label + " beam disrupts and continues to full length");
            beam.Free();
            await Frames(25);

            player.GlobalPosition = origin + Vector2.Right * 600;
            ((MainCharacter)player).ClearHitInvincibility();
            await Frames(4);
            var bullet = GD.Load<PackedScene>("res://shaders/enemy_bullet.tscn").Instantiate<EnemyBullet>();
            bullet.Attacker = guard;
            bullet.Position = room.ToLocal(guard.GlobalPosition);
            int damage = bullet.Damage;
            int playerHp = player.CurrentHealth;
            room.AddChild(bullet);
            for (int i = 0; i < 30 && Disruption() >= 1; ++i) await Frames();
            Check(Disruption() < 1 && IsInstanceValid(bullet) && !bullet.IsQueuedForDeletion() &&
                player.CurrentHealth == playerHp, label + " projectile passes through before hitting owner");
            await Frames(40);
            Check(player.CurrentHealth == playerHp - damage && events == 0 && actor.CurrentHealth == hp
                && actor.GlobalPosition.IsEqualApprox(origin) && core.Deployed, label + " only owner takes the bullet");
            guard.QueueFree();
            remote.QueueFree();
            ally.QueueFree();
            await Key();
            Check(!IsInstanceValid(hit), label + " recall removes contact");
            await Frames(195);
        }
        await CheckModelFeedback(room, player, core);
    }

    private async Task CheckModelFeedback(Node2D room, SamplePlayer player, ReplicaCoreEffect core)
    {
        player.GlobalPosition = Vector2.Zero;
        using var probe = new CircleShape2D { Radius = 2 };
        foreach (var model in core.Catalog!.Models)
        {
            core.State.Battery = 1;
            core.State.Sample = model;
            await Key(32);
            var actor = (SampleEnemy)core.Projection!;
            var source = actor.CombatHitArea!;
            var hit = actor.FindChildren("*", "", true, false).OfType<Area2D>().SingleOrDefault(a =>
                a.CollisionLayer == IPassThroughHitReceiver.FeedbackLayer);
            var guard = Guard(room, new Vector2(3500, 0), 2);
            var material = (ShaderMaterial)actor.VisualGroup!.Material;
            bool PassesAtSource()
            {
                bool permanentImmunity = actor.GetType() == typeof(EnemyF1RogueAI);
                var original = source.GetChildren().OfType<CollisionShape2D>().Single(s => permanentImmunity || !s.Disabled);
                var copy = hit?.GetChildren().OfType<CollisionShape2D>().SingleOrDefault(s => !s.Disabled);
                if (original.Disabled != permanentImmunity || copy == null || copy.Shape != original.Shape ||
                    copy.GlobalPosition.DistanceTo(original.GlobalPosition) > .1f ||
                    material.GetShaderParameter("disruption").AsSingle() != 1) return false;
                var hp = actor.CurrentHealth;
                DamageDispatcher.NotifyPassThroughHits(guard, 2, TargetableFactions.Player, probe,
                    new Transform2D(0, original.GlobalPosition), area => area == hit);
                return material.GetShaderParameter("disruption").AsSingle() == 0 && hp == actor.CurrentHealth;
            }
            actor.FlipFacing(!actor.FacingRight);
            await Frames(22);
            Check(PassesAtSource(), model.Label + " physical feedback follows native hit area");
            if (actor is EnemyE1GeishaBase geisha)
            {
                geisha.EnterSpiderForm();
                await Frames(22);
                Check(PassesAtSource(), model.Label + " spider feedback uses new shape");
            }
            else if (model == core.Catalog.Models[0])
            {
                var shape = source.GetChildren().OfType<CollisionShape2D>().Single();
                shape.Position += new Vector2(250, 70);
                await Frames(22);
                Check(PassesAtSource(), model.Label + " follows moving shape inside the area");
                shape.Disabled = true;
                await Frames(22);
                DamageDispatcher.NotifyPassThroughHits(guard, 2, TargetableFactions.Player, probe,
                    new Transform2D(0, shape.GlobalPosition), area => area == hit);
                Check(material.GetShaderParameter("disruption").AsSingle() == 1, model.Label + " respects temporary immunity");
            }
            guard.QueueFree();
            await Key();
        }
    }
}
