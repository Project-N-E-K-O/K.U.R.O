using System.Linq;
using System.Threading.Tasks;
using Godot;
using Kuros.Actors.Enemies.Attacks;
using Kuros.Companions;
using Kuros.Scenes;

public partial class P2TaskProbe
{
    private async Task CheckStunAttacks()
    {
        var heroScene = GD.Load<PackedScene>("res://scenes/actors/characters/main_character.tscn");
        var partnerScene = GD.Load<PackedScene>("res://scenes/actors/characters/P2.tscn");
        await Strike<EnemySimpleMeleeAttack>("Enemy_Normal_guard5", false, true);
        foreach (var (heroHit, partnerHit) in new[] { (false, true), (true, false), (true, true), (false, false) })
        {
            await Strike<EnemyGuard5ShieldStanceAttack>("Enemy_Normal_guard5", heroHit, partnerHit);
            await Strike<EnemyE1GeishaFlashStrikeAttack>("Enemy_E1_geishaA", heroHit, partnerHit);
            await Strike<EnemySmashAttack>("Enemy_B2_fat02", heroHit, partnerHit);
        }

        async Task Strike<T>(string scene, bool heroHit, bool partnerHit) where T : EnemyAttackTemplate
        {
            var label = $"{typeof(T).Name} player={heroHit} partner={partnerHit}";
            var world = new Node2D { Name = "StrikeRoom", Position = new(3500, -700), Scale = Vector2.One * .85f };
            AddChild(world);
            try
            {
                var hero = heroScene.Instantiate<SamplePlayer>();
                hero.Name = "Target";
                world.AddChild(hero);
                hero.SetPhysicsProcess(false);
                hero.StateMachine!.SetPhysicsProcess(false);
                var partner = partnerScene.Instantiate<P2CompanionController>();
                partner.PlayerPath = new NodePath("../Target");
                partner.GetNode<P2DialogueController>("AI_Dialogue").EnableHints = false;
                world.AddChild(partner);
                partner.SetPhysicsProcess(false);
                partner.SkillHitArea!.Name = "PartnerContact";
                var enemy = GD.Load<PackedScene>($"res://scenes/actors/characters/{scene}.tscn").Instantiate<SampleEnemy>();
                var attack = enemy.FindChildren("*", "", true, false).OfType<T>().Single();
                // 保留正式伤害区和攻击脚本。只手动推进该招，避免检测区的自动选招先行出手。
                attack.Effects = new();
                if (attack.GetParent() is EnemyAttackController controller)
                    controller.PlayerDetectionAreaPath = new NodePath();
                if (attack is EnemySmashAttack smash)
                {
                    smash.TriggerAreaPath = new NodePath();
                    smash.MinDashTimeBeforeSmash = 0;
                }
                world.AddChild(enemy);
                enemy.SetPhysicsProcess(false);
                enemy.StateMachine!.ProcessMode = ProcessModeEnum.Disabled;
                enemy.FlipFacing(true);
                var area = attack.GetNode<Area2D>(attack.DamageAreaPath);
                var shape = area.GetChildren().OfType<CollisionShape2D>().Single(s => !s.Disabled);
                hero.GlobalPosition = shape.GlobalPosition;
                var outside = world.ToGlobal(new Vector2(0, 3000));
                partner.GlobalPosition = outside;
                await Frames(4);
                Check(enemy.IsPlayerWithinDetectionRange() && attack.TryStart(), label + " starts on the player");
                if (attack is EnemyE1GeishaFlashStrikeAttack flash)
                    flash._PhysicsProcess(flash.WarmupDuration + flash.HoldSeconds + .01);
                else
                    attack.Tick(attack.WarmupDuration + .01);
                Check(attack.CurrentPhase == EnemyAttackTemplate.AttackPhase.Active, label + " opens hit window");

                // 玩家躲开后，等攻击朝向和碰撞区更新，再按当前伤害区摆放同伴。
                hero.GlobalPosition = heroHit ? shape.GlobalPosition : outside;
                await Frames(3);
                partner.GlobalPosition = partnerHit ? shape.GlobalPosition : outside;
                await Frames(3);
                Check(hero.IsHitByArea(area) == heroHit && area.OverlapsArea(partner.SkillHitArea) == partnerHit
                    && !partner.IsStunned && !partner.IsHit, label + " actual overlap before animation hit");
                if (!heroHit && attack is EnemyGuard5ShieldStanceAttack charge) charge.PlayerStunSeconds = .35f;
                int health = hero.CurrentHealth;
                attack.TriggerAnimationHit();
                Check((hero.CurrentHealth < health) == heroHit, label + " independently checks player damage");
                float duration = attack switch {
                    EnemyGuard5ShieldStanceAttack guard => guard.PlayerStunSeconds,
                    EnemyE1GeishaFlashStrikeAttack strike => strike.StunSeconds,
                    EnemySmashAttack slam => slam.AppliedStunDuration,
                    _ => 0
                };
                bool stun = partnerHit && duration > 0;
                Check(partner.IsStunned == stun && partner.IsHit == (partnerHit && !stun)
                    && (!partnerHit || PlayingOnPartner(partner, stun ? "stun" : "hit")), label + " partner reaction");
                if (stun)
                {
                    partner._PhysicsProcess(duration - .01f);
                    Check(partner.IsStunned, label + " respects attack stun duration");
                    partner._PhysicsProcess(.02);
                    Check(!partner.IsStunned && !partner.IsHit, label + " recovers without a delayed hit");
                }
                attack.Cancel();
            }
            finally
            {
                world.Free();
                await Frames(2);
            }
        }
    }
}
