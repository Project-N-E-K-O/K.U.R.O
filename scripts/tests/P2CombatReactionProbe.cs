using System.Linq;
using System.Threading.Tasks;
using Godot;
using Kuros.Companions;
using Kuros.Companions.States;
using Kuros.Core;
using Kuros.Effects;
using Kuros.Fx;
using Kuros.Actors.Enemies.States;

public partial class P2TaskProbe
{
    private partial class AlternativeStunVisual : StunVisualEffect
    {
        public override void Play() => Show();
        public override void Stop() => Hide();
    }

    private void CheckStunVisuals(SampleEnemy enemy, StunVisualEffect foreign)
    {
        var frozen = enemy.FindChildren("*", "", true, false).OfType<EnemyFrozenState>().Single();
        var original = frozen.StunEffect!;
        frozen.Enter();
        Check(original is StunStars && original.Visible, "guard plays its configured visual");
        frozen.Exit();
        frozen.StunEffect = null;
        frozen.Enter();
        Check(!original.Visible && frozen.GetRemainingTime() > 0, "empty slot preserves freeze without visuals");
        frozen.Exit();
        frozen.StunEffect = foreign;
        frozen.Enter();
        Check(!foreign.Visible, "foreign actor visual is ignored");
        frozen.Exit();
        var mount = new Node2D { Name = "Offset", Scale = new(2, .7f) };
        enemy.AddChild(mount);
        var alternative = new AlternativeStunVisual { Name = "Halo", Visible = false };
        mount.AddChild(alternative);
        frozen.StunEffect = alternative;
        frozen.Enter();
        Check(alternative.Visible && !original.Visible, "alternate effect plays under a transformed mount");
        frozen.StunEffect = original;
        frozen.Exit();
        Check(!alternative.Visible, "interruption stops the actual playing instance");
        frozen.StunEffect = alternative;
        frozen.Enter();
        enemy.RemoveChild(mount);
        Check(!alternative.Visible, "unloading mount stops active effect");
        mount.Free();
        frozen.Exit();
        frozen.StunEffect = original;
        enemy.FrozenStateRemainingTime = 0;
    }

    private async Task CheckCombatReactions()
    {
        var room = new Node2D { Position = new(1400, -630), Scale = Vector2.One * .83f };
        AddChild(room);
        try
        {
            var hero = GD.Load<PackedScene>("res://scenes/actors/characters/main_character.tscn").Instantiate<SamplePlayer>();
            hero.Name = "Leader";
            room.AddChild(hero);
            var scene = GD.Load<PackedScene>("res://scenes/actors/characters/P2.tscn");
            P2CompanionController AddPartner(string name)
            {
                var actor = scene.Instantiate<P2CompanionController>();
                actor.Name = name;
                actor.PlayerPath = new NodePath("../Leader");
                actor.EnableFreeRoam = false;
                actor.GetNode<P2DialogueController>("AI_Dialogue").EnableHints = false;
                room.AddChild(actor);
                return actor;
            }
            var partner = AddPartner("First");
            var copy = AddPartner("Second");
            var combat = partner.CombatReaction!;
            combat.Name = "Reaction";
            partner.SkillHitArea!.Name = "Contact";
            var stars = (StunStars)partner.FindChildren("*", "", true, false).OfType<P2StunState>().Single().StunEffect!;
            var otherStars = copy.FindChildren("*", "", true, false).OfType<P2StunState>().Single().StunEffect!;
            stars.Name = "Orbit";
            var sprites = stars.GetChildren().OfType<Sprite2D>().ToArray();
            Check(sprites.Length == 3 && !stars.IsPhysicsProcessing() && stars.Position == new Vector2(0, -872)
                && stars.OrbitRadius == new Vector2(215, 48) && stars.OrbitSeconds == 1.1f, "Yui preserves the original orbit and starts idle");
            var tasks = partner.Tasks!;
            var point = hero.GlobalPosition + Vector2.Right * 820;
            partner.GlobalPosition = point;
            Check(tasks.TryCommand(P2TaskKind.HoldPosition, point, allowStandbySupport: true), "defend a post for hit accumulation");
            await Until(() => tasks.CanSupportInPlace);
            long id = tasks.TaskId;
            Check(combat.HitsToStun == 3 && combat.HitWindowSeconds == 6 && combat.AccumulatedStunDuration == 3,
                "production reaction defaults are three valid hits in six seconds for three seconds of stun");
            partner.TakeDamage(1);
            partner.TakeDamage(90);
            Check(partner.IsHit && combat.HitCount == 1 && copy.CombatReaction!.HitCount == 0 && !stars.Visible,
                "repeated callbacks, damage amount and other partners do not inflate hit count");
            await Until(() => !partner.IsHit);
            partner.TakeDamage(1);
            Check(!partner.IsHit && combat.HitCount == 1, "post-hit protection rejects another count");
            await Frames(34);
            partner.TakeDamage(100);
            Check(partner.IsHit && combat.HitCount == 2 && !stars.Visible, "second hit has no count indicator");
            await Until(() => !partner.IsHit);
            await Frames(34);
            partner.OnAttackPassed(1, null, TargetableFactions.Player,
                impact: new(Vector2.Left, 90, .55f));
            Check(partner.IsHit && !partner.IsStunned && combat.IsKnockedBack, "threshold impact plays before stun");
            await Frames(30);
            Check(partner.IsHit && !partner.IsStunned, "threshold waits for the displacement and recovery");
            await Until(() => partner.IsStunned);
            var stunnedAt = partner.GlobalPosition;
            Check(!partner.IsHit && PlayingOnPartner(partner, "stun") && stars.IsVisibleInTree() && combat.HitCount == 0
                && !partner.IsCompanionAvailable && !tasks.TryCommand(P2TaskKind.Recall)
                && !tasks.Skills!.ManualChoices(point).Any(), "stun blocks commands and active skills");
            partner.TakeDamage(10);
            var start = sprites[0].Position;
            await Frames(15);
            Check(!sprites[0].Position.IsEqualApprox(start) && !otherStars.Visible && !otherStars.IsPhysicsProcessing(),
                "only the stunned instance animates its stars");
            if (DisplayServer.GetName() != "headless")
            {
                var camera = new Camera2D();
                AddChild(camera);
                camera.GlobalPosition = stunnedAt + Vector2.Up * 120;
                camera.Zoom = Vector2.One * (GetViewportRect().Size.Y / 350);
                camera.MakeCurrent();
                camera.ForceUpdateScroll();
                SavePreview("partner-stunned");
                camera.Free();
            }
            await Frames(155);
            Check(partner.IsStunned && partner.GlobalPosition.IsEqualApprox(stunnedAt) && combat.HitCount == 0,
                "stun remains stationary and immune to new counts for the configured duration");
            await Until(() => !partner.IsStunned, 16);
            Check(!stars.Visible && !stars.IsPhysicsProcessing() && tasks.TaskId == id, "orbit ends without replacing the interrupted order");
            await Until(() => tasks.CanSupportInPlace);
            await Frames(34);
            partner.HitInvincibilityDuration = 0;
            combat.HitWindowSeconds = 1.1f;
            partner.TakeDamage(1);
            await Frames(42);
            partner.TakeDamage(1);
            await Frames(38);
            Check(combat.HitCount == 1, "sliding window expires only the oldest accepted hit");
            partner.OnAttackPassed(1, null, TargetableFactions.Player, stunSeconds: .2f);
            Check(partner.IsStunned && !partner.IsHit && combat.HitCount == 0, "direct attack stun bypasses hit and resets accumulation");
            Check(stars.Visible && sprites[0].Position.IsEqualApprox(new Vector2(215, 0)), "re-entry resets orbit phase");
            var detached = GD.Load<PackedScene>("res://resources/effects/StunStars.tscn").Instantiate<StunStars>();
            room.AddChild(detached);
            detached.Play();
            room.RemoveChild(detached);
            Check(!detached.Visible && !detached.IsPhysicsProcessing() && stars.Visible, "unloading an active orbit stops only that instance");
            detached.Free();
            await Until(() => !partner.IsStunned);

            var enemy = GD.Load<PackedScene>("res://scenes/actors/characters/Enemy_Normal_guard1.tscn").Instantiate<SampleEnemy>();
            enemy.Position = room.ToLocal(point + Vector2.Left * 1100);
            room.AddChild(enemy);
            enemy.SetPhysicsProcess(false);
            enemy.StateMachine!.ProcessMode = ProcessModeEnum.Disabled;
            enemy.GetChildren().OfType<EnemyChaseMovement>().Single().SetPhysicsProcess(false);
            CheckStunVisuals(enemy, stars);
            var pool = GD.Load<PackedScene>("res://resources/effects/TeapotBrokenEffect.tscn").Instantiate<SlowHitAreaEffect>();
            pool.Position = room.ToLocal(partner.GlobalPosition);
            pool.Attacker = enemy;
            pool.DamagePerTick = 0;
            room.AddChild(pool);
            await Frames(6);
            Check(Mathf.IsEqualApprox(combat.SpeedMultiplier, 1 - pool.SpeedSlowPercent / 100f)
                && !partner.IsHit && combat.HitCount == 0, "real hazard slows without inventing damage");
            pool.Free();
            await Frames(4);
            Check(combat.SpeedMultiplier == 1, "removing a slow area restores movement speed");
            enemy.ApplyEffect(new SlowOnHitEffect { SlowDuration = .9f, SlowPercent = 70 });
            DamageDispatcher.DealDamage(partner.SkillHitArea, 5, attacker: enemy);
            Check(partner.IsHit && Mathf.IsEqualApprox(combat.SpeedMultiplier, .3f), "hit inherits active enemy slow");
            await Frames(58);
            Check(combat.SpeedMultiplier == 1, "timed slow ends independently of hit");
            partner.SnapToPlayer();
            Check(combat.HitCount == 0 && !combat.IsKnockedBack, "transfer resets combat state");

            partner.GlobalPosition = point;
            Check(tasks.TryCommand(P2TaskKind.HoldPosition, point, allowStandbySupport: true), "resume post before blast");
            await Until(() => tasks.CanSupportInPlace);
            var wall = new StaticBody2D { Position = room.ToLocal(point + Vector2.Right * 150) };
            wall.AddChild(new CollisionShape2D { Shape = new RectangleShape2D { Size = new(12, 500) } });
            room.AddChild(wall);
            await Frames(3);
            var blast = GD.Load<PackedScene>("res://resources/effects/BoomDmgEffect.tscn").Instantiate<BoomDmgEffect>();
            blast.Attacker = enemy;
            blast.Position = room.ToLocal(point + Vector2.Left * (blast.Radius * .5f));
            blast.KnockbackDistance = 500;
            blast.KnockbackDuration = .4f;
            room.AddChild(blast);
            await Until(() => partner.IsHit, 10);
            await Until(() => !combat.IsKnockedBack, 12);
            Check(partner.GlobalPosition.X > point.X && partner.GlobalPosition.X < wall.GlobalPosition.X
                && combat.HitCount == 1 && combat.SpeedMultiplier == 1, "blast hits once and sweeps the transformed hurtbox against the wall");
            await Until(() => tasks.CanSupportInPlace);
            combat.Free();
            partner.TakeDamage(1);
            Check(partner.IsHit && !partner.IsStunned, "missing reaction component preserves ordinary hit");
            await Until(() => !partner.IsHit);
            var second = GD.Load<PackedScene>("res://scenes/actors/characters/Enemy_Normal_guard2.tscn").Instantiate<SampleEnemy>();
            second.Position = enemy.Position + Vector2.Left * 600;
            room.AddChild(second);
            enemy.StateMachine.ProcessMode = ProcessModeEnum.Inherit;
            foreach (var guard in new[] { enemy, second })
            {
                var state = guard.FindChildren("*", "", true, false).OfType<EnemyFrozenState>().Single();
                state.FrozenDuration = 1;
                Check(guard.StateMachine!.ChangeState(state.Name) && state.StunEffect is StunStars { Visible: true },
                    "guard scene binds its own orbit on state transition");
            }
            await Frames(15);
            if (DisplayServer.GetName() != "headless")
            {
                var camera = new Camera2D();
                AddChild(camera);
                camera.GlobalPosition = (enemy.GlobalPosition + second.GlobalPosition) / 2 + Vector2.Up * 230;
                camera.MakeCurrent();
                camera.ForceUpdateScroll();
                SavePreview("guards-stunned");
                camera.Free();
            }
        }
        finally
        {
            room.Free();
            await Frames(2);
        }
    }
}
