#if DEBUG
using System.Linq;
using System.Threading.Tasks;
using Godot;
using Kuros.Builds.BuildCore;
using Kuros.Builds.Replica;
using Kuros.Core;
using Kuros.Managers;
using Kuros.Systems;

public partial class ReplicaCoreProbe
{
    private async Task PlayerCardChecks(Node2D room, Node2D other, SamplePlayer player, ReplicaCoreEffect core, ShaderMaterial disk)
    {
        var manager = BuildSelectionManager.Instance;
        BuildEffectDefinition Card(int n) => manager.FindEffectById($"BuildReplica_B_{n:000}")!;
        void Pick(int n, string group = "B")
        {
            string id = $"BuildReplica_{group}_{n:000}";
            var card = manager.FindEffectById(id);
            Check(card != null && manager.DebugPick(player, manager.EffectPool.IndexOf(card))
                && player.EffectController.GetEffect(id) != null, $"{id} selected via build manager");
        }

        Pick(1);
        await Key();
        var twin = (PlayerReplica)core.Projection!;
        player.FlipFacing(true);
        player.BasicAttackMultiplier = 2;
        int damage = Mathf.RoundToInt(player.AttackDamage * player.BasicAttackMultiplier);
        int half = Mathf.RoundToInt(damage * .5f);
        int Loss(SampleEnemy guard) => guard.MaxHealth - guard.CurrentHealth;
        var front = Guard(room, new(130, -240));
        var ownerTarget = Guard(room, new(130, 0));
        await Frames(5);
        float charge = core.Battery;
        player.PerformAttackCheck();
        await Frames(15);
        Check(Loss(front) == half && Loss(ownerTarget) == damage && Mathf.Abs(charge - core.Battery - .025f) < .002f,
            "B001 separate hits do not produce free drain");
        twin.GlobalPosition = new(0, -140);
        ownerTarget.GlobalPosition = new(130, -70);
        front.QueueFree();
        await Frames(5);
        charge = core.Battery;
        player.PerformAttackCheck();
        await Frames(30);
        Check(Loss(ownerTarget) == 2 * damage + half && core.Battery == charge, "B001 same target gives free window");
        player.PerformAttackCheck();
        await Frames(18);
        Check(Mathf.Abs(charge - core.Battery - .02f) < .003f, "B001 free window expires at 0.6s despite repeated hits");
        ownerTarget.QueueFree();
        await Key();
        await Key();
        Check(core.State.PincerCooldown > 2, "B001 re-deploy cannot reset cooldown");
        twin = (PlayerReplica)core.Projection!;
        Pick(2);
        var rear = Guard(room, new(-130, -240));
        front = Guard(room, new(130, -240));
        var remote = Guard(other, new(130, -240));
        await Frames(4);
        player.PerformAttackCheck();
        await Frames(15);
        Check(Loss(rear) == 0 && Loss(front) == half && Loss(remote) == 0, "B002 prioritizes front and ignores other rooms");
        front.QueueFree();
        await Frames(4);
        player.PerformAttackCheck();
        Check(!twin.FacingRight && player.FacingRight, "B002 reverses only the replica at the strike");
        Capture("player-rear");
        await Frames(15);
        Check(Loss(rear) == half && Loss(remote) == 0, "B002 single mirrored punch without damage bonus");
        remote.QueueFree();
        Pick(3);
        rear.TestInvincible = true;
        charge = core.Battery;
        player.PerformAttackCheck();
        await Frames(24);
        Check(Mathf.Abs(charge - core.Battery - .04f) < .002f, "B003 ignores rejected contact");
        rear.TestInvincible = false;
        charge = core.Battery;
        player.PerformAttackCheck();
        await Frames(60);
        player.PerformAttackCheck();
        await Frames(60);
        Check(Mathf.Abs(charge - core.Battery - .17f) < .002f, "B003 I refreshes to 1.5s without doubling");
        await Frames(36);
        charge = core.Battery;
        await Frames(30);
        Check(Mathf.Abs(charge - core.Battery - .05f) < .002f, "B003 reduction expires");
        Pick(3);
        Pick(3);
        charge = core.Battery;
        player.PerformAttackCheck();
        await Frames(30);
        Check(Mathf.Abs(charge - core.Battery - .0325f) < .002f, "B003 III drains 6.5% per second");
        rear.QueueFree();
        await Key();
        Pick(1);
        Pick(1);
        core.State.Battery = 1;

        var cards = manager.EffectPool.Where(c => c.EffectId.StartsWith("BuildReplica_B_")).ToList();
        Check(cards.Count == 7 && cards.Select(c => c.EffectId).Distinct().Count() == 7 &&
            cards.All(c => c.BuildClass == "Replica" && c.Icon?.ResourcePath == "res://assets/art/godot_icon.png"
                && c.Weight == 10 && c.GetTierValues()?.Length == c.MaxStacks
                && !c.BuildDescriptionWithValues(0).Contains('{'))
            && cards.Count(c => c.Rarity == BuildRarity.Common) == 3
            && cards.Count(c => c.Rarity == BuildRarity.Rare) == 2
            && cards.Count(c => c.Rarity == BuildRarity.Epic) == 2
            && cards.Select(c => c.FamilyKey).Distinct().Count() == 7,
            "seven player projection cards, independent families, resolved tiers, icon and rarities");
        await PreviewCards(Card, "player-cards", 1, 4, 5);
        Pick(4);
        Check(Card(4).MaxStacks == 1 && !manager.HasUpgradeableCard, "B004 is complete after one pick");
        Pick(5, "A");
        Aim(player, new(85, 0));
        await Key();
        Check(core.Projection is PlayerReplica { Attached: false } && core.Projection.GlobalPosition.X > 239,
            "B004 inner empty space still deploys at the original minimum");
        await Key();
        Aim(player, new(0, -300));
        await Key();
        twin = (PlayerReplica)core.Projection!;
        Check(twin.Attached && twin.GlobalPosition == player.GlobalPosition && twin.CollisionLayer == 0 &&
            twin.CollisionMask == 0 && ReplicaFeedbackArea.LureArea(twin, player) == null,
            "B004 points at the body, no blocking, lure or feedback area");
        await Key(12, "move_right");
        Check(twin.GlobalPosition.DistanceTo(player.GlobalPosition) < .1f && player.GlobalPosition.X > 20,
            "B004 attached layer follows the moving player");
        Capture("player-attached");
        player.GlobalPosition = Vector2.Zero;
        player.FlipFacing(true);
        front = Guard(room, new(130, 0));
        rear = Guard(room, new(-130, 0));
        await Frames(8);
        Check(!front.Distracted && !rear.Distracted, "B004 attached layer never lures with A005");
        front.TestInvincible = true;
        player.PerformAttackCheck();
        await Frames(15);
        Check(Loss(rear) == 0 && Loss(front) == 0, "B004 occupied front rejects hit without triggering rear");
        front.TestInvincible = false;
        charge = core.Battery;
        player.PerformAttackCheck();
        await Frames(15);
        Check(Loss(front) == damage + half && Loss(rear) == 0 && charge == core.Battery,
            $"B004 + B001 attached front hit at external ratio, loss {Loss(front)}, wanted {damage + half}");
        front.QueueFree();
        await Frames(4);
        player.PerformAttackCheck();
        await Frames(15);
        Check(Loss(rear) == half && player.FacingRight,
            "B004 + B002 rear-only hit uses external damage");
        rear.QueueFree();

        Pick(5);
        player.IgnoreHitStateOnDamage = true;
        player.DamageMergeWindow = 0;
        int hp = player.CurrentHealth;
        Check(player.TakeDamage(1) && player.CurrentHealth == hp - 1 && core.State.SwapCooldown == 0,
            "B005 attached cannot grant free immunity");
        await Key();
        Aim(player, Vector2.Right * 380);
        await Key();
        twin = (PlayerReplica)core.Projection!;
        var start = player.GlobalPosition;
        var dest = twin.GlobalPosition;
        bool Block(GameActor.DamageEventArgs hit) => hit.IsBlocked = true;
        player.DamageIntercepted += Block;
        Check(!player.TakeDamage(1) && player.GlobalPosition == start && core.State.SwapCooldown == 0,
            "B005 guard installed after card resolves first");
        player.DamageIntercepted -= Block;
        player.TestInvincible = true;
        Check(!player.TakeDamage(1) && player.GlobalPosition == start && core.State.SwapCooldown == 0,
            "B005 invulnerability costs no cooldown");
        player.TestInvincible = false;
        var wall = new StaticBody2D { Position = room.ToLocal((start + dest) * .5f) };
        wall.AddChild(new CollisionShape2D { Shape = new RectangleShape2D { Size = new(26, 250) } });
        room.AddChild(wall);
        await Frames(4);
        Check(player.TakeDamage(1) && player.GlobalPosition == start && twin.GlobalPosition == dest &&
            core.State.SwapCooldown == 0, "B005 cannot cross a solid wall");
        wall.QueueFree();
        rear = Guard(room, dest + Vector2.Left * 130);
        await Frames(4);
        player.PerformAttackCheck();
        hp = player.CurrentHealth;
        Check(!twin.FacingRight && !player.TakeDamage(4) && player.CurrentHealth == hp &&
            player.GlobalPosition == dest && twin.GlobalPosition == start && !player.FacingRight &&
            core.State.SwapCooldown == 16, "B005 swaps through a character and copies rear-attack facing, 16s cooldown");
        Check(player.TakeDamage(1) && player.CurrentHealth == hp - 1 && player.GlobalPosition == dest,
            "B005 cancels precisely one hit");
        rear.QueueFree();
        await Key();
        player.GlobalPosition = Vector2.Zero;
        player.FlipFacing(true);
        await Key();
        Check(player.TakeDamage(1) && core.State.SwapCooldown > 15 && player.GlobalPosition == Vector2.Zero,
            "B005 cooldown survives recall and redeploy");
        await Key();
        Pick(5);
        core.State.Battery = 1;
        Pick(6);
        PlayerReplica[] Twins() => room.GetChildren().OfType<PlayerReplica>().Where(AttackContext.Live).ToArray();
        PlayerReplica OtherTwin() => Twins().Single(t => t != core.Projection);
        Aim(player, Vector2.Right * 400);
        await Key();
        twin = (PlayerReplica)core.Projection!;
        var extra = OtherTwin();
        Check(twin.GlobalPosition.DistanceTo(new(400, 0)) < .1f && extra.GlobalPosition.DistanceTo(new(-400, 0)) < .1f,
            "B006 mirrors first deployment around the owner");
        charge = core.Battery;
        await Frames(30);
        Capture("player-double");
        Check(Mathf.Abs(charge - core.Battery - .06f) < .002f, "B006 pair drains 12% per second");
        front = Guard(room, twin.GlobalPosition + new Vector2(130, 0));
        rear = Guard(room, extra.GlobalPosition + new Vector2(130, 0));
        await Frames(4);
        player.PerformAttackCheck();
        await Frames(15);
        Check(Loss(front) == half && Loss(rear) == half, "B006 both external strikes retain full replica damage");
        front.QueueFree();
        rear.QueueFree();
        twin.GlobalPosition = new(0, -240);
        extra.GlobalPosition = new(0, -380);
        core.State.PincerCooldown = 0;
        var shared = Guard(room, new(130, -310));
        await Frames(4);
        player.PerformAttackCheck();
        await Frames(15);
        Check(Loss(shared) == 2 * half && core.State.PincerCooldown == 0,
            "B001 two replicas sharing a target without their owner do not trigger pincer");
        shared.QueueFree();
        twin.GlobalPosition = new(400, 0);
        await Frames(3);
        // 模拟走位使第二具比第一具更近。换位时两个落点都在合法区域。
        extra.GlobalPosition = new(-260, 0);
        core.State.SwapCooldown = 0;
        await Frames(3);
        Check(!player.TakeDamage(1) && player.GlobalPosition.DistanceTo(new(-260, 0)) < .1f &&
            core.State.SwapCooldown == 12 && extra.GlobalPosition.IsZeroApprox(), "B005 II prefers nearest safe replica");
        await Key();
        Check(Twins().Length == 0, "B006 pair recalled together");
        player.GlobalPosition = Vector2.Zero;
        var blocker = new StaticBody2D { Position = room.ToLocal(new(-400, 0)) };
        blocker.AddChild(new CollisionShape2D { Shape = new RectangleShape2D { Size = new(150, 150) } });
        room.AddChild(blocker);
        await Frames(4);
        Aim(player, Vector2.Right * 400);
        await Key();
        extra = OtherTwin();
        float distance = (extra.GlobalPosition / new Vector2(1, core.DeployVerticalRatio)).Length();
        Check(distance >= 239.9f && distance <= 480.1f && extra.GlobalPosition.X < 0 &&
            extra.GlobalPosition.DistanceTo(new(-400, 0)) > 75, "B006 blocked mirror searches inside the annulus");
        await Key();
        blocker.QueueFree();
        // 左侧、上方、下方都封闭，只留一副脚位。
        var enclosure = new StaticBody2D { Position = room.ToLocal(Vector2.Zero) };
        void Obstacle(Vector2 at, Vector2 size) => enclosure.AddChild(new CollisionShape2D
            { Position = at, Shape = new RectangleShape2D { Size = size } });
        Obstacle(new(-420, 0), new(640, 1100));
        Obstacle(new(190, 270), new(1200, 420));
        Obstacle(new(190, -270), new(1200, 420));
        Obstacle(new(190, 0), new(190, 130));
        room.AddChild(enclosure);
        await Frames(4);
        await Key();
        Check(core.Deployed && Twins().Length == 1, "B006 no legal second position keeps only the first");
        bool PlayerPortrait() => disk.GetShaderParameter("deployed").AsBool()
            && disk.GetShaderParameter("portrait_index").AsInt32() == 0;
        Check(PlayerPortrait(), "B006 fallback uses the player portrait when the mirror is blocked");
        charge = core.Battery;
        await Frames(30);
        Check(Mathf.Abs(charge - core.Battery - .05f) < .002f, "B006 single deployment keeps 10% per second");
        await Key();
        enclosure.QueueFree();
        await Frames(3);
        Aim(player, new(0, -120));
        await Key();
        Check(Twins().Length == 2 && Twins().All(t => t.Attached && t.GlobalPosition == player.GlobalPosition),
            "B004 and B006 attach both layers");
        await Frames(24);
        Check(PlayerPortrait(), "B004 and B006 use the same player portrait for two attached layers");
        Capture("player-layers");
        front = Guard(room, new(130, 0));
        front.DamageMergeWindow = 0;
        int layer = half;
        await Frames(4);
        core.State.PincerCooldown = 0;
        charge = core.Battery;
        player.PerformAttackCheck();
        await Frames(7);
        Check(Loss(front) == damage + layer, "attached second strike has not landed by 0.117s");
        await Frames(4);
        Check(Loss(front) == damage + 2 * layer, "attached second strike uses same target after 0.15s");
        await Frames(49);
        Check(charge == core.Battery, "B001 III still free after one second");
        for (int i = 0; i < 3; i++)
        {
            player.PerformAttackCheck();
            await Frames(60);
        }
        Check(core.State.PincerCooldown == 0 && Mathf.Abs(charge - core.Battery - .2184f) < .001f,
            $"four seconds, 1.2s free then 2.8s at 7.8% per second, spent {charge - core.Battery}, cooldown {core.State.PincerCooldown}");
        int prior = Loss(front);
        player.PerformAttackCheck();
        Check(core.State.PincerCooldown == 4, "pincer re-arms at 4s");
        await Key();
        await Frames(15);
        Check(Loss(front) == prior + damage + layer, "unassisted recall cancels queued follow-up");
        front.QueueFree();
        await Frames(5);
        Aim(player, Vector2.Up * 240);
        await Summon(room, player, core, "Normal_guard3");
        charge = core.Battery;
        await Frames(30);
        Check(Twins().Length == 0 && Mathf.Abs(charge - core.Battery - .04f) < .002f,
            "B cards leave guard3 deployment and 8% drain unchanged");
        await Key();

        core.State.Battery = 1;
        player.GlobalPosition = Vector2.Zero;
        Aim(player, Vector2.Right * 400);
        await Key();
        twin = (PlayerReplica)core.Projection!;
        extra = OtherTwin();
        extra.GlobalPosition = Vector2.Left * 260;
        wall = new StaticBody2D { Position = room.ToLocal(new(-130, 0)) };
        wall.AddChild(new CollisionShape2D { Shape = new RectangleShape2D { Size = new(26, 250) } });
        room.AddChild(wall);
        core.State.SwapCooldown = 0;
        await Frames(4);
        Check(!player.TakeDamage(1) && player.GlobalPosition.DistanceTo(new(400, 0)) < .1f,
            "B005 if the nearest path is blocked, the farther safe replica takes the hit");
        wall.QueueFree();
        await Key();
        player.GlobalPosition = Vector2.Zero;
        Pick(6, "A");
        core.State.PincerCooldown = 0;
        Aim(player, new(0, -160));
        await Key();
        var old = Twins();
        await Key();
        Check(old.Length == 2 && core.LingeringCount == 2 && !core.Deployed, "A006 retains both attached layers");
        Aim(player, Vector2.Down * 260);
        await Key();
        twin = (PlayerReplica)core.Projection!;
        Check(!twin.Attached && Twins().Count(t => t.Attached) == 2, "two residual layers plus two external replicas");
        front = Guard(room, new(130, 0));
        front.DamageMergeWindow = 0;
        player.FlipFacing(true);
        await Frames(5);
        charge = core.Battery;
        player.PerformAttackCheck();
        await Frames(15);
        Check(Twins().Length == 4 && Loss(front) == damage + 2 * layer && charge == core.Battery &&
            core.State.PincerCooldown is > 3.7f and < 3.8f,
            $"lingering layers feed one pincer, bodies {Twins().Length}, damage {Loss(front)}/{damage + 2 * layer}, charge {core.Battery}/{charge}, cooldown {core.State.PincerCooldown}");
        DamageDispatcher.DealDamage(ReplicaFeedbackArea.LureArea(twin, player)!, 10, attacker: front);
        Check(Mathf.IsEqualApprox(charge - core.Battery, .04f), "A005 hit still spends 4% during pincer immunity");
        await Frames(59);
        charge = core.Battery;
        await Frames(12);
        Check(old.All(t => !IsInstanceValid(t)) && Twins().Length == 2 && core.LingeringCount == 0 &&
            Mathf.Abs(charge - core.Battery - .0156f) < .002f,
            "lingering B003 persists for its remaining time and stacks multiplicatively with 12% group drain");
        front.QueueFree();
        await Key();
        core.State.SwapCooldown = 0;
        Check(player.TakeDamage(1) && core.State.SwapCooldown == 0, "B005 cannot swap with residual pair");
        Aim(player, Vector2.Right * 400);
        await Key();
        Check(!player.TakeDamage(1) && core.State.SwapCooldown == 12 && core.LingeringCount == 2,
            "current pair alone permits swap");
        var previous = Twins();
        double timer = core.State.PincerCooldown;
        player.Reparent(other);
        await Frames(4);
        Check(previous.Length == 4 && previous.All(t => !IsInstanceValid(t)), "switching rooms releases all four bodies");
        player.Reparent(room);
        await Frames(4);
        manager.RestoreBuildState(player);
        core = player.EffectController.GetEffect<ReplicaCoreEffect>()!;
        Check(core.State.SwapCooldown > 11 && timer > 1 && core.State.PincerCooldown > 1 && !core.Deployed
            && core.LingeringCount == 0 && player.EffectController.GetEffect<ReplicaAttachEffect>()?.CurrentStacks == 1,
            "both cooldowns and tiers restored without restoring bodies");
        player.GlobalPosition = Vector2.Zero;
        Aim(player, Vector2.Right * 400);
        await Key();
        Check(Twins().Length == 2 && player.TakeDamage(1), "restored cooldown prevents immediate immune hit");
        twin = (PlayerReplica)core.Projection!;
        twin.GlobalPosition = new(140, 0);
        extra = OtherTwin();
        wall = new StaticBody2D { Position = room.ToLocal(new(205, 0)) };
        wall.AddChild(new CollisionShape2D { Shape = new RectangleShape2D { Size = new(28, 120) } });
        room.AddChild(wall);
        await Frames(4);
        start = extra.GlobalPosition;
        await Key(16, "move_right");
        Check(player.GlobalPosition.X < 10 && extra.GlobalPosition.X - start.X > 50,
            $"first replica at a wall cannot consume the second replica's input, owner {player.GlobalPosition}, second moved {extra.GlobalPosition - start}");
        core.State.Battery = .002f;
        await Frames(5);
        Check(core.Exhausted && Twins().Length == 0 && core.LingeringCount == 0,
            "exhaustion removes both copies without residuals");
        manager.ClearBuildState();
    }
}
#endif
