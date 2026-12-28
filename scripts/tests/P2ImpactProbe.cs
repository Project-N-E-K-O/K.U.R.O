using System.Linq;
using System.Threading.Tasks;
using Godot;
using Kuros.Actors.Enemies.Attacks;
using Kuros.Companions;
using Kuros.Companions.States;
using Kuros.Core;

public partial class P2TaskProbe
{
    private async Task CheckImpact()
    {
        var room = new Node2D { Name = "DashRoom", Position = new(-1700, 350), Scale = Vector2.One * .85f };
        AddChild(room);
        try
        {
            var hero = GD.Load<PackedScene>("res://scenes/actors/characters/main_character.tscn").Instantiate<SamplePlayer>();
            hero.Name = "Runner";
            hero.Position = Vector2.Right * 2400;
            room.AddChild(hero);
            hero.SetPhysicsProcess(false);
            hero.StateMachine!.SetPhysicsProcess(false);
            var partner = GD.Load<PackedScene>("res://scenes/actors/characters/P2.tscn").Instantiate<P2CompanionController>();
            partner.PlayerPath = new NodePath("../Runner");
            partner.GetNode<P2DialogueController>("AI_Dialogue").EnableHints = false;
            partner.HitInvincibilityDuration = 0; // 同一招的去重不能依赖受击保护。
            room.AddChild(partner);
            partner.SetPhysicsProcess(false);
            partner.SkillHitArea!.Name = "DashContact";
            var reaction = partner.CombatReaction!;
            reaction.HitsToStun = 3;
            reaction.KnockbackMultiplier = 1.5f;
            var hit = partner.FindChildren("*", "", true, false).OfType<P2HitState>().Single();
            bool Held() => partner.AnimationEntry("hit") is { } entry && Mathf.IsZeroApprox(entry.Call("get_time_scale").AsSingle());
            float TimeInHit() => partner.AnimationEntry("hit")!.Call("get_track_time").AsSingle();

            var guard = GD.Load<PackedScene>("res://scenes/actors/characters/Enemy_Normal_guard1.tscn").Instantiate<SampleEnemy>();
            var punch = guard.FindChildren("*", "", true, false).OfType<EnemyOnePunchAttack>().Single();
            punch.Effects = new();
            punch.TriggerAreaPath = new NodePath();
            ((EnemyAttackController)punch.GetParent()).PlayerDetectionAreaPath = new NodePath();
            room.AddChild(guard);
            guard.SetPhysicsProcess(false);
            guard.StateMachine!.ProcessMode = ProcessModeEnum.Disabled;
            guard.GetChildren().OfType<EnemyChaseMovement>().Single().SetPhysicsProcess(false);
            guard.FlipFacing(true);
            var area = punch.GetNode<Area2D>(punch.DamageAreaPath);
            var shape = area.GetChildren().OfType<CollisionShape2D>().Single();
            var start = guard.GlobalPosition;
            var origin = shape.GlobalPosition + Vector2.Right * (punch.DashDistance * .4f);
            partner.GlobalPosition = origin;
            await Frames(4);
            int health = hero.CurrentHealth;
            Check(guard.IsPlayerWithinDetectionRange() && punch.TryStart(), "Guard1 targets the distant player");
            punch._PhysicsProcess(punch.SnapshotDelaySeconds + .01);
            punch.Tick(punch.WarmupDuration + .01);
            Check(punch.IsDashing && !area.OverlapsArea(partner.SkillHitArea), "punch starts clear of the partner");

            // 一次移动跨过同伴，起点和采样终点均不重叠，只有扫掠检测能命中。
            guard.GlobalPosition += guard.Velocity * (punch.ActiveDuration * .8f);
            await Frames(2);
            Check(!area.OverlapsArea(partner.SkillHitArea) && !hero.IsHitByArea(area), "only the swept path crosses Yui");
            punch._PhysicsProcess(1.0 / 60);
            Check(punch.IsDashing && partner.IsHit && reaction.IsKnockedBack && reaction.HitCount == 1
                && hero.CurrentHealth == health, "Guard1 hits Yui in transit without stopping or damaging the player");
            partner.SetPhysicsProcess(true);
            await Until(Held, 25);
            await Frames(3);
            Check(Held() && Mathf.IsEqualApprox(TimeInHit(), hit.HitImpactDuration) && reaction.IsKnockedBack,
                "ordinary hit holds the maximum recoil pose during displacement");
            await Until(() => !reaction.IsKnockedBack, 30);
            var expected = origin + Vector2.Right * (punch.KnockbackDistance * reaction.KnockbackMultiplier);
            Check(partner.GlobalPosition.DistanceTo(expected) < .1f,
                "partner knockback travels 1.5 times the attack distance in world pixels");
            await Frames(3);
            Check(partner.IsHit && TimeInHit() > hit.HitImpactDuration, "hit resumes the recovery segment");
            await Until(() => !partner.IsHit, 30);

            // 故意在恢复行动后才结算同一拳的终点，排除 Hit 状态本身的保护。
            partner.SetPhysicsProcess(false);
            guard.GlobalPosition = start + Vector2.Right * punch.DashDistance;
            partner.GlobalPosition = shape.GlobalPosition;
            await Frames(3);
            Check(area.OverlapsArea(partner.SkillHitArea), "partner re-enters the same punch at its endpoint");
            punch._PhysicsProcess(1.0 / 60);
            Check(punch.IsDashFinished && !partner.IsHit && reaction.HitCount == 1 && hero.CurrentHealth == health,
                "one punch cannot hit the same partner twice at the endpoint");
            punch.Cancel();

            partner.SetPhysicsProcess(true);
            partner.OnAttackPassed(10, guard, TargetableFactions.Player, impact: new PassThroughImpact(Vector2.Right, 90, .45f));
            await Until(Held, 25);
            var interrupted = partner.GlobalPosition;
            partner.Stun(.3f);
            await Frames(4);
            Check(!reaction.IsKnockedBack && partner.GlobalPosition.IsEqualApprox(interrupted)
                && partner.AnimationEntry("stun")?.Call("get_track_time").AsSingle() > 0,
                "stun stops knockback and releases the held animation");
        }
        finally
        {
            room.Free();
            await Frames(2);
        }
    }
}
