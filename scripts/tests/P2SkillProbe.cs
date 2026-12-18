using System.Linq;
using System.Threading.Tasks;
using Godot;
using Kuros.Companions;
using Kuros.Fx;
using Kuros.Core;
using Kuros.Core.Effects;
using Kuros.Environments;
using Kuros.Scenes;
using Kuros.Systems.Challenges;

public partial class P2TaskProbe
{
    private async Task CheckModularSkills(Node2D world, SamplePlayer player, P2CompanionController partner,
        P2SupportExecutor original, P2CommandController commands)
    {
        var start = player.GlobalPosition;
        int hp = player.CurrentHealth;
        var cursor = commands.VirtualCursor;
        var skills = original.SupportSkills;
        Check(skills.Any(s=>s.Handler is P2FlightSkillHandler) && skills.All(s => s?.Handler != null) && original.AvailableSlots == 3
            && !original.EquipSlot(0, skills[0].SkillId), "production catalog loads, in-run changes locked");
        var heal = (P2SupportSkillDefinition)skills.Single(s => s.Handler is P2HealSkillHandler).Duplicate();
        // 冷却回归使用独立副本，允许编辑器临时调整正式资源的冷却。
        heal.CooldownSeconds = 60;
        var shield = (P2SupportSkillDefinition)skills.Single(s => s.Handler is P2ShieldSkillHandler).Duplicate();
        shield.CooldownSeconds = 60;
        var guard = skills.Single(s => s.Handler is P2GuardSkillHandler);
        var taunt = skills.Single(s => s.Handler is P2DecoySkillHandler);
        var intrusion = skills.Single(s => s.Handler is P2IntrusionSkillHandler);
        heal.ShowInCommandWheel = true;
        heal.AllowDecisionBridge = true;
        var rules = GD.Load<P2ProgressionRules>("res://resources/companions/Progression.tres");
        Check(original.Progression == rules && skills.All(s => rules.Find(s.SkillId) == s), "shared skill catalog");
        var healthDefinition = rules.Find(heal.SkillId)!;
        CheckStandaloneHealingEffects();
        await CheckHealingBranches(healthDefinition);
        partner.GlobalPosition = start;
        var exec = new P2SupportExecutor {
            Name = "OtherSkillSet", AllowLoadoutChanges = true,
            Progression = new() { Skills = new() { heal, shield, guard, taunt, intrusion } },
            EquippedSkills = new() { heal, shield, guard }
        };
        partner.AddChild(exec);
        Check(exec.GetSlot(0) != heal && exec.GetSlot(0)!.Handler != heal.Handler
            && exec.GetSlot(0)!.Branches.Count == 0, "standalone loadout uses isolated runtime copies");
        commands.Skills = exec;
        var aim = partner.GlobalPosition + Vector2.Right * 500;
        P2SkillChoice Select(P2SupportSkillDefinition skill) => exec.ManualChoices(aim).Single(o => o.Skill.SkillId == skill.SkillId);
        Check(exec.ManualChoices(aim).Count() == 1 && !exec.EquipSlot(1, heal.SkillId)
            && !exec.EquipSlot(3, taunt.SkillId) && !original.HasEquippedSkill(heal.SkillId),
            "automatic heal excluded from manual choices even with wheel flag");
        var request = new P2SkillChoice(exec.GetSlot(0)!, heal.DisplayName, aim);
        player.RestoreHealth(player.MaxHealth / 4);
        await Frames(15);
        Check(player.CurrentHealth == player.MaxHealth / 4 && exec.GetSupportSkillCooldownRemainingSeconds(heal.SkillId) == 0,
            "exact quarter does not trigger");
        Input.ActionPress(commands.ActionName);
        await Frames(30);
        Check(commands.Menu.Visible && !commands.Menu.GetChildren().OfType<Label>().Any(l => l.Visible && l.Text == heal.DisplayName),
            "automatic heal cannot be forced into wheel");
        Input.ActionRelease(commands.ActionName);
        await Frames(2);
        partner.Tasks?.Cancel();
        int low = player.MaxHealth / 4 - 1;
        partner.GlobalPosition = player.GlobalPosition + Vector2.Right * 850;
        player.RestoreHealth(low);
        Check(!exec.TryManual(request) && !exec.TryExecute(SupportDecision.TriggerSupportSkill("local","automatic",heal.SkillId)),
            "manual and spoofed automatic casts denied");
        await Until(() => partner.Treatment != null && PlayingOnPartner(partner, "move"));
        Check(player.CurrentHealth == low && !player.IsDowned && partner.GlobalPosition.DistanceTo(player.GlobalPosition) > 320,
            "basic heal approaches with move before healing");
        await Until(() => PlayingOnPartner(partner, "action"));
        await Frames(12);
        Check(player.CurrentHealth == low && !player.IsDowned && exec.TotalHealFromSkills == 0
            && exec.GetSupportSkillCooldownRemainingSeconds(heal.SkillId) == 0
            && Mathf.IsEqualApprox(partner.GlobalPosition.DistanceTo(player.GlobalPosition), partner.Treatment!.Settings.StandOff),
            "basic heal winds up at side without spending cooldown or reviving");
        Check(exec.EquipSlot(0,"") && partner.Treatment == null && player.CurrentHealth == low,
            "unequip interrupts basic windup without healing");
        Check(exec.EquipSlot(0,heal.SkillId), "reequip interrupted heal");
        await Until(() => partner.Treatment is { Acting: true });
        player.GlobalPosition += Vector2.Down * 16;
        await Until(() => player.CurrentHealth > low, 55);
        player.GlobalPosition -= Vector2.Down * 16;
        Check(PlayingOnPartner(partner,"action") && !player.IsDowned && partner.Treatment == null,
            "basic heal resolves once during action while patient can move");
        Check(player.GetChildren().OfType<HealingParticles>().Any(), "direct healing emits a burst");
        Check(player.CurrentHealth == low + 30 && exec.TotalHealFromSkills == 30 &&
            exec.GetSupportSkillCooldownRemainingSeconds(heal.SkillId) > 59, "automatic 30 HP and 60s cooldown");
        player.RestoreHealth(1);
        Check(exec.EquipSlot(0,"") && exec.EquipSlot(0,heal.SkillId), "reequip healing");
        await Frames(12);
        Check(player.CurrentHealth == 1, "cooldown survives reequip");
        player.RestoreHealth(hp);
        var controller = ChargeShieldController.GetOrCreate(player);
        var otherOwner = new object();
        controller.Apply(otherOwner, 3, null, null, 1, Colors.White, 0, 1);
        var equippedShield = exec.GetSlot(1)!;
        exec.CastAutomatic(equippedShield);
        Check(controller.Charges == 3 && exec.GetSupportSkillCooldownRemainingSeconds(shield.SkillId) == 0, "weaker shield cannot erase existing charges");
        controller.ClearIfOwned(otherOwner);
        Check(!exec.TryManual(new P2SkillChoice(equippedShield, "shield", aim)), "shield is automatic only");
        Check(exec.EquipSlot(1, "") && !exec.ManualChoices(aim).Any(c => c.Skill.SkillId == taunt.SkillId),
            "remove shield before branch checks and exclude automatic decoy");

        await CheckShields(world, player, partner, shield);
        await CheckDecoys(world, player, partner, taunt, guard);
        var enemy = GD.Load<PackedScene>("res://scenes/actors/characters/Enemy_Normal_guard1.tscn").Instantiate<SampleEnemy>();
        enemy.Name = "AlternateGuard";
        enemy.Position = world.ToLocal(partner.GlobalPosition + Vector2.Right * 450);
        world.AddChild(enemy);
        enemy.AllowDistraction = true;
        aim = partner.GlobalPosition + Vector2.Right * 500;
        Check(exec.TryManual(Select(guard)) && partner.Guard != null, "guard installs a temporary area");
        var area = partner.Guard!;
        Check(DamageDispatcher.ResolveDamageReceiver(area, TargetableFactions.Player) == area &&
            DamageDispatcher.DealDamage(area, 10, attacker: enemy, attackDirection: Vector2.Left)
            && !DamageDispatcher.DealDamage(area, 10, attacker: enemy, attackDirection: Vector2.Right)
            && !DamageDispatcher.DealDamage(area, 10, attacker: player, attackDirection: Vector2.Left)
            && !DamageDispatcher.DealDamage(area, 10, attacker: enemy, attackDirection: Vector2.Left, bypassDirectionCheck: true),
            "guard filters front, back, friendly and area contact");
        partner.Stun(.12f);
        await Frames(3);
        Check(!IsInstanceValid(area) && partner.Guard == null,
            "stun removes guard collision");
        enemy.QueueFree();
        await Until(() => partner.IsCompanionAvailable);

        Check(exec.EquipSlot(2, intrusion.SkillId)
            && !exec.TryExecute(SupportDecision.TriggerSupportSkill("manual", "spoof", intrusion.SkillId))
            && !exec.ManualChoices(aim).Any(c => c.Skill.SkillId == intrusion.SkillId), "intrusion requires a real command and authorized room");
        var packed = GD.Load<PackedScene>("res://scenes/newlevels/C_challenge_01.tscn");
        var timer = GD.Load<ChallengeDefinition>("res://resources/challenges/TimedClear.tres");
        var rooms = new[] { packed.Instantiate<Node2D>(), packed.Instantiate<Node2D>() };
        for (int i = 0; i < rooms.Length; i++)
        {
            var room = rooms[i];
            room.Name = $"RenamedSuite{i}";
            room.Position = new(8000 + i * 7200, 4500);
            if (i==1) room.GetNode<ChallengeRoomController>("Challenge").Definitions = new() { timer };
            world.AddChild(room);
            RoomScope2D.Attach(room, new Rect2(room.GlobalPosition - new Vector2(3000, 1500), new Vector2(6000, 3000)));
        }
        await Frames(4);
        var chest = rooms[0].GetNode<RewardChest>("RewardChest");
        var challenge = rooms[0].GetNode<ChallengeRoomController>("Challenge");
        var twin = rooms[1].GetNode<ChallengeRoomController>("Challenge");
        var profile = chest.RewardProfile!;
        var before = challenge.Run!;
        var sibling = twin.Run;
        var tasks = partner.Tasks!;
        var policy = (ChallengeChestAccess)chest.AccessPolicy!;
        var target = chest.GetChildren().OfType<CompanionChestTarget>().Single();
        var canvas = GetViewport().CanvasTransform;
        player.GlobalPosition = chest.GlobalPosition + Vector2.Left*720;
        partner.GlobalPosition = target.Point;
        Check(tasks.TryCommand(P2TaskKind.HoldPosition,target.Point), "approach for read-only preview");
        await Frames(6);
        Check(commands.ChallengeBubble!.Visible && !commands.IsConfirming(player)
            && !chest.IsInteractionAvailable(player), "Yui alone reads challenge without cracking");
        tasks.Cancel();
        partner.GlobalPosition = player.GlobalPosition;
        await Frames(4);
        Check(!commands.ChallengeBubble.Visible, "read-only preview closes on leaving");
        var definition = rules.Find(intrusion.SkillId)!;
        var equipped = definition.CreateSkill(definition.Branches.Single().Id);
        original.AllowLoadoutChanges = true;
        original.Progression = new() { Skills = new() { equipped } };
        Check(original.EquipSlot(0,equipped.SkillId) && tasks.Cracking?.AllowChallengeRefresh == true
            && policy.CanRefresh, "refresh branch active and alternate challenge available");
        commands.Skills = original;
        GetViewport().CanvasTransform = new Transform2D(0,cursor!.Value-target.GlobalPosition);
        commands.VirtualCursor = cursor;
        async Task Tap(string action)
        {
            Input.ActionPress(action);
            await Frames(3);
            Input.ActionRelease(action);
            await Frames(4);
        }
        await Tap(commands.ActionName);
        await Until(()=>commands.IsConfirming(player));
        await Frames(4);
        if (DisplayServer.GetName() != "headless") SavePreview("refresh");
        await Tap(commands.CancelAction);
        Check(!policy.Refreshed && challenge.Run==before && !commands.IsConfirming(player),
            "cancel leaves refresh available");
        await Tap(commands.ActionName);
        await Until(()=>commands.IsConfirming(player));
        await Frames(4);
        Input.ActionPress(chest.ActionName);
        await Frames(10);
        Check(policy.Refreshed && challenge.Run != before && challenge.CanStart && !policy.CanRefresh
            && chest.RewardProfile==profile && twin.Run==sibling, "held confirm rerolls only one chest without starting or changing rewards");
        Input.ActionRelease(chest.ActionName);
        await Frames(5);
        await Tap(chest.ActionName);
        Check(challenge.Run!.State == ChallengeState.Running && !commands.IsConfirming(player),
            "fresh confirm starts from a distance inside arena");
        original.EquipSlot(0,"");
        original.Progression = rules;
        original.AllowLoadoutChanges=false;
        GetViewport().CanvasTransform=canvas;
        foreach (var room in rooms) room.QueueFree();
        player.GlobalPosition = start;
        partner.SnapToPlayer();
        commands.Skills = original;
        exec.QueueFree();
        await Frames(5);
        var flight = skills.Single(s=>s.Handler is P2FlightSkillHandler);
        var flightDefinition = rules.Find(flight.SkillId)!;
        var rescue = flightDefinition.CreateSkill(flightDefinition.Branches.Single().Id);
        original.Progression = new() { Skills = new() { rescue } };
        original.AllowLoadoutChanges = true;
        Check(original.EquipSlot(0,flight.SkillId), "equip flight");
        partner.GlobalPosition = player.GlobalPosition+Vector2.Right*700;
        var startVisual = player.FlightVisuals.First().Position;
        var playerOrigins = player.FlightVisuals.Select(n => n.Position).ToArray();
        var partnerOrigins = partner.FlightVisuals.Select(n => n.Position).ToArray();
        var shadowScale = player.FlightShadow!.Scale;
        var partnerShadowScale = partner.FlightShadow!.Scale;
        var playerSort = player.YSortEnabled;
        var originalPlayerIndex = player.GetIndex();
        var originalPartnerIndex = partner.GetIndex();
        var originalZ = (player.ZIndex, partner.ZIndex);
        var partnerSort = partner.YSortEnabled;
        var settings = (P2FlightSkillHandler)rescue.Handler!;
        commands.VirtualCursor = new Vector2(3,3);
        Input.ActionPress(commands.ActionName);
        await Frames(30);
        Check(commands.Menu.Position.IsEqualApprox(Vector2.Zero), "wheel moves inside near edge");
        commands.VirtualCursor = new Vector2(-150,100);
        await Frames(3);
        Check(P2CommandController.AimWorld(player).IsEqualApprox(player.GetCanvasTransform().AffineInverse()*new Vector2(3,3)),
            "wheel direction does not move the aim point");
        if (DisplayServer.GetName() != "headless") SavePreview("flight-wheel");
        Input.ActionRelease(commands.ActionName);
        await Frames(3);
        commands.VirtualCursor = cursor;
        Check(!player.InCompanionFlight && partner.Flight!=null, "wheel release orders flight to approach player");
        await Until(()=>player.InCompanionFlight);
        Check(partner.InCarryPose, "carrier enters its own flight state");
        Check(partner.GetIndex() < player.GetIndex() && originalZ == (player.ZIndex, partner.ZIndex),
            "player draws in front of carrier without changing Z");
        Check(PlayingOnPartner(partner, "flight_carry"), "flight_carry animation on partner and outlines");
        bool FacingMatches() =>
            (partner.GetNode<Node2D>(partner.SpritePath).Scale.X > 0) == player.FacingRight
            && partner.GetNode<Node2D>(partner.OutlinePath).GetChildren().OfType<Node2D>()
                .All(n => (n.Scale.X > 0) == player.FacingRight);
        Check(FacingMatches(), "carrier matches player facing on takeoff");
        bool InFlightPose() => player.StateMachine.CurrentState is Kuros.Actors.Heroes.States.PlayerFlightState
            && player is Kuros.Actors.Heroes.MainCharacter hero && hero.CurrentAnimationName == "idle_holding_item";
        Check(InFlightPose() && !player.StateMachine.ChangeState("Dash") && !player.StateMachine.ChangeState("Attack")
            && !player.StateMachine.ChangeState("Hit") && !player.StateMachine.ChangeState("IdleHolding"),
            "flight exclusively owns the holding animation even with empty hands");
        await Frames(6);
        Check(player.FlightVisuals.First().Position.Y < startVisual.Y
            && player.FlightVisuals.First().Position.Y > startVisual.Y - settings.Lift
            && original.GetSupportSkillCooldownRemainingSeconds(flight.SkillId)>0,"flight lifts visuals and begins cooldown");
        var beforeMove = player.GlobalPosition;
        Input.ActionPress("move_right");
        await Frames(6);
        Check(player.FlightVisuals.First().Rotation > 0, "right launch trails to the left");
        Check(player.FacingRight && FacingMatches(), "carrier and outlines face right");
        Check(partner.GlobalPosition.IsEqualApprox(player.GlobalPosition), "carrier tracks moving player in the same frame");
        Check(partner.FlightVisuals.All(n=>n.Rotation > 0 && n.Rotation <= Mathf.DegToRad(settings.CarrierMaxAngle)),
            "carrier leans forward around the grip on launch");
        await Frames(12);
        Input.ActionRelease("move_right");
        await Frames(3);
        Check(InFlightPose() && player.GlobalPosition.X > beforeMove.X, "flight moves without entering walk or run");
        var lift = player.GlobalTransform.BasisXform(Vector2.Up * settings.Lift);
        Check(playerOrigins.Length == 2 && partnerOrigins.Length == 2
            && player.FlightVisuals.Select((n,i)=>n.Position.IsEqualApprox(player.FlightPivot!.Position
                + (playerOrigins[i]-player.FlightPivot.Position).Rotated(n.Rotation)+Vector2.Up*settings.Lift)
                && Mathf.IsEqualApprox(n.Rotation,player.FlightVisuals.First().Rotation)).All(x=>x)
            && partner.FlightVisuals.Select((n,i)=>partner.ToGlobal(n.Position +
                (partner.FlightGripPivot!.Position-partnerOrigins[i]).Rotated(n.Rotation))
                .IsEqualApprox(player.FlightPivot!.GlobalPosition+lift)).All(x=>x)
            && partner.GlobalPosition.IsEqualApprox(player.GlobalPosition)
            && player.FlightShadow.Scale.IsEqualApprox(shadowScale*settings.ShadowMinScale)
            && partner.FlightShadow.Scale.IsEqualApprox(partnerShadowScale*settings.ShadowMinScale),
            "both outlines and sprites rise together over grounded shadows");
        Check(!player.YSortEnabled && !partner.YSortEnabled, "carry sorts each actor from the common ground point");
        if (DisplayServer.GetName() != "headless")
        {
            var view = GetViewport().CanvasTransform;
            GetViewport().CanvasTransform = new Transform2D(0, GetViewport().GetVisibleRect().GetCenter() - player.GlobalPosition + Vector2.Down*250);
            SavePreview("flight-carry");
            var sorted = world.YSortEnabled;
            world.YSortEnabled = true;
            var chair = GD.Load<PackedScene>("res://scenes/items/Furniture_A_chairOfficeA.tscn").Instantiate<Node2D>();
            chair.Name = "BehindCarry";
            chair.Position = world.ToLocal(player.GlobalPosition + Vector2.Up * 355);
            world.AddChild(chair);
            await Frames(3);
            GetViewport().CanvasTransform = new Transform2D(0, GetViewport().GetVisibleRect().GetCenter() - player.GlobalPosition + Vector2.Down*250);
            SavePreview("flight-chair");
            player.YSortEnabled = playerSort;
            partner.YSortEnabled = partnerSort;
            SavePreview("flight-chair-control");
            player.YSortEnabled = partner.YSortEnabled = false;
            chair.Free();
            world.YSortEnabled = sorted;
            GetViewport().CanvasTransform = view;
        }
        Check(player.FlightVisuals.First().Rotation < 0, "braking swings past vertical");
        Input.ActionPress("move_left");
        await Frames(7);
        Check(!player.FacingRight && FacingMatches(), "carrier and outlines turn left together");
        Check(player.FlightVisuals.First().Rotation < 0 && player.FlightVisuals.First().Scale.X != 0,
            "reverse movement keeps the swing and facing transform");
        Input.ActionRelease("move_left");
        await Frames(40);
        Check(!player.FacingRight && FacingMatches(), "carrier retains facing when hovering");
        player.GlobalPosition = beforeMove;
        var cart = GD.Load<PackedScene>("res://scenes/items/Furniture_B_luggageCartA.tscn")
            .Instantiate<Kuros.Items.World.RigidBodyWorldItemEntity>();
        cart.Name = "FlightLanding";
        cart.Position = world.ToLocal(player.GlobalPosition + Vector2.Right*600);
        world.AddChild(cart);
        var wall = new StaticBody2D { Position = cart.Position+Vector2.Right*500 };
        wall.AddChild(new CollisionShape2D { Shape = new RectangleShape2D { Size = new(50,500) } });
        world.AddChild(wall);
        var fixture = new Node2D { Name = "ShiftedFixture", Position = new Vector2(50, 120) };
        world.AddChild(fixture);
        var barrier = GD.Load<PackedScene>("res://scenes/environments/partitionA.tscn").Instantiate<Node2D>();
        barrier.Name = "LowDivider";
        barrier.Position = fixture.ToLocal(start + Vector2.Down * 800);
        fixture.AddChild(barrier);
        var lowBody = barrier.GetChildren().OfType<StaticBody2D>().Single();
        var gate = GD.Load<PackedScene>("res://scenes/environments/gate.tscn").Instantiate<CharacterBody2D>();
        gate.Position = fixture.ToLocal(start + Vector2.Up * 1000);
        fixture.AddChild(gate);
        var guardScene = GD.Load<PackedScene>("res://scenes/actors/characters/Enemy_Normal_guard1.tscn");
        var flyingGuard = guardScene.Instantiate<SampleEnemy>();
        var twinGuard = guardScene.Instantiate<SampleEnemy>();
        twinGuard.AllowFlyOver = false;
        foreach (var instance in new[] { flyingGuard, twinGuard })
        {
            instance.Position = new Vector2(-3000, instance == flyingGuard ? 0 : 900);
            fixture.AddChild(instance);
        }
        await Frames(5);
        var body = cart.PlatformCollisionBody!;
        Check(player.GetCollisionExceptions().Contains(body) && !player.GetCollisionExceptions().Contains(wall),
            "flight ignores furniture and preserves walls");
        Check(player.GetCollisionExceptions().Contains(lowBody) && player.GetCollisionExceptions().Contains(flyingGuard)
            && !player.GetCollisionExceptions().Contains(twinGuard) && !player.GetCollisionExceptions().Contains(gate),
            "late partition and enemy pass while identical opted-out enemy and gate block");
        Check(!player.TestMove(player.GlobalTransform, Vector2.Down*1500)
            && player.TestMove(player.GlobalTransform, Vector2.Up*1500), "actual flight sweep crosses divider and stops at gate");
        cart.AllowFlyOver = false;
        flyingGuard.AllowFlyOver = false;
        Check(!player.GetCollisionExceptions().Contains(body) && !player.GetCollisionExceptions().Contains(flyingGuard),
            "disabling flight permission restores only the requested bodies");
        cart.AllowFlyOver = true;
        flyingGuard.QueueFree();
        twinGuard.QueueFree();
        await Frames(3);
        player.GlobalPosition = cart.PlatformGroundPosition;
        await Until(()=>player.FlightVisuals.First().Position.Y > startVisual.Y-settings.Lift+1,340);
        Check(InFlightPose() && player.InCompanionFlight && partner.InCarryPose, "descent keeps the carry pose until touchdown");
        await Until(()=>!player.InCompanionFlight,340);
        Check(player.GetIndex() == originalPlayerIndex && partner.GetIndex() == originalPartnerIndex,
            "touchdown restores sibling order");
        Check(!partner.InCarryPose && partner.FlightVisuals.All(n=>Mathf.IsZeroApprox(n.Rotation)),
            "carrier releases on touchdown before separation");
        Check(player.FlightVisuals.First().Position.IsEqualApprox(startVisual) && !InFlightPose()
            && partner.Flight != null && player.FlightShadow.Scale.IsEqualApprox(shadowScale), "touchdown releases player before separation");
        await Until(()=>partner.Flight==null);
        Check(player.YSortEnabled == playerSort && partner.YSortEnabled == partnerSort
            && player.FlightVisuals.All(n=>Mathf.IsZeroApprox(n.Rotation)), "landing restores actor sorting and rotation");
        Check(partner.FlightVisuals.Select((n,i)=>n.Position.IsEqualApprox(partnerOrigins[i])).All(x=>x)
            && !partner.GlobalPosition.IsEqualApprox(player.GlobalPosition), "partner separates and restores pose");
        await Frames(6);
        Check(!IsInstanceValid(cart) || cart.IsQueuedForDeletion() || !cart.IsPickupAvailable, "landing breaks destructible furniture");
        Check(player.RequestFlightRescue?.Invoke()==false, "automatic rescue shares flight cooldown");
        wall.QueueFree();
        Check(!player.GetCollisionExceptions().Contains(lowBody), "normal landing restores divider collision");
        player.GlobalPosition=start;
        await Until(()=>original.GetSupportSkillCooldownRemainingSeconds(flight.SkillId)<=0,340);
        foreach (var (hit, frames, direction) in new[] { (false, 35, 0), (true, 10, 0), (true, 35, 1), (true, 35, -1) })
        {
            player.GlobalPosition = start;
            Check(player.RequestFlightRescue?.Invoke()==true, "start flight for early landing");
            var move = direction > 0 ? "move_right" : "move_left";
            await Frames(frames - 5);
            if (direction != 0) Input.ActionPress(move);
            await Frames(5);
            if (direction != 0) Input.ActionRelease(move);
            float shadowBeforeLanding = player.FlightShadow.Scale.X;
            var releasePose = partner.FlightVisuals.Select(n => n.GlobalPosition).ToArray();
            var releaseRoot = partner.GlobalPosition;
            var ground = partner.FlightShadow.GlobalPosition;
            var shadowOrigin = partner.FlightShadow.Position;
            var releaseShadow = partner.FlightShadow.Scale;
            Vector2 Drift() => partner.FlightVisuals[0].GlobalPosition - releasePose[0];
            if (hit)
            {
                Check(player.TakeDamage(1), "player takes damage in flight");
                Check(player.StateMachine.CurrentState is Kuros.Actors.Heroes.States.PlayerHitState
                    && partner.InHitPose && !partner.InCarryPose, "damage immediately interrupts both flight poses");
                Check(PlayingOnPartner(partner, "flight_carry_hit"), "release animation on partner and outlines");
                await Frames(2);
                Check(Drift().IsZeroApprox(), "release pauses before recoil");
            }
            else
            {
                Input.ActionPress(commands.ActionName);
                await Frames(2);
                Input.ActionRelease(commands.ActionName);
            }
            await Frames(hit ? 4 : 6);
            Check(player.InCompanionFlight && (hit ? partner.InHitPose : partner.InCarryPose)
                && player.FlightShadow.Scale.X > shadowBeforeLanding && player.FlightShadow.Scale.X < shadowScale.X,
                hit ? "damage drops player from current height" : "tap starts gradual descent");
            if (hit)
                Check(Drift().Y < 0 && partner.FlightShadow.Scale.X < releaseShadow.X,
                    "carrier rises as player drops");
            await Until(()=>!player.InCompanionFlight, 24);
            Check(partner.Flight != null && player.FlightShadow.Scale.IsEqualApprox(shadowScale)
                && !player.GetCollisionExceptions().Contains(lowBody), "early touchdown restores player before separation");
            if (hit)
            {
                Check(partner.InHitPose && Drift().Y < 0, "touchdown does not interrupt recoil");
                bool held = true;
                int heldFrames = 0;
                float peak = 0;
                while (heldFrames < 50 && partner.InHitPose)
                {
                    var drift = Drift();
                    peak = Mathf.Max(peak, -drift.Y);
                    held &= partner.GlobalPosition.IsEqualApprox(releaseRoot)
                        && PlayingOnPartner(partner, "flight_carry_hit")
                        && partner.FlightVisuals.Select((n,i) => n.GlobalPosition.DistanceTo(releasePose[i]+drift) < .01f).All(x=>x)
                        && partner.FlightShadow.GlobalPosition.DistanceTo(ground + Vector2.Right * drift.X) < .01f;
                    heldFrames++;
                    await Frames();
                }
                Check(heldFrames > 18 && held && !partner.InHitPose && partner.Flight != null,
                    "recoil moves visuals and shadow together without moving the collision root");
                Check(direction == 0 ? Mathf.Abs(Drift().X) < .01f : direction * Drift().X > 0,
                    "release inherits horizontal movement direction");
                Check(peak > -Drift().Y && Drift().Y < 0, "carrier settles below peak before returning");
                float airborneShadow = partner.FlightShadow.Scale.X;
                await Frames(6);
                Check(partner.FlightShadow.Scale.X > airborneShadow
                    && partner.FlightShadow.Scale.X < partnerShadowScale.X, "carrier returns gradually after release");
            }
            await Until(()=>partner.Flight==null, 40);
            Check(partner.FlightVisuals.Select((n,i)=>n.Position.IsEqualApprox(partnerOrigins[i])).All(x=>x)
                && partner.FlightShadow.Position.IsEqualApprox(shadowOrigin)
                && partner.FlightShadow.Scale.IsEqualApprox(partnerShadowScale), "separation restores carrier visuals");
            await Until(()=>original.GetSupportSkillCooldownRemainingSeconds(flight.SkillId)<=0,680);
        }
        player.GlobalPosition = start;
        Check(player.RequestFlightRescue?.Invoke()==true, "start flight for interrupted recoil");
        var groundOrigin = partner.FlightShadow.Position;
        Input.ActionPress("move_right");
        await Frames(12);
        Input.ActionRelease("move_right");
        Check(player.TakeDamage(1), "interrupt a moving flight");
        await Frames(7);
        Check(partner.FlightShadow.Position.X > groundOrigin.X, "moving release offsets the shadow");
        original.EquipSlot(0,"");
        Check(!player.InCompanionFlight && partner.Flight == null
            && partner.FlightShadow.Position.IsEqualApprox(groundOrigin)
            && partner.FlightShadow.Scale.IsEqualApprox(partnerShadowScale)
            && partner.FlightVisuals.Select((n,i)=>n.Position.IsEqualApprox(partnerOrigins[i])).All(x=>x),
            "unequipping during recoil restores sprite, outlines and shadow");
        Check(original.EquipSlot(0,flight.SkillId), "re-equip flight after interrupted recoil");
        await Until(()=>original.GetSupportSkillCooldownRemainingSeconds(flight.SkillId)<=0,680);
        Check(player.RequestFlightRescue?.Invoke()==true && player.InCompanionFlight, "rescue lifts player before falling");
        var center = PlatformCarryPhysics.BodyGroundPosition(lowBody);
        player.GlobalPosition += center - PlatformCarryPhysics.BodyGroundPosition(player);
        await Frames(3);
        Input.ActionPress("move_right");
        await Frames(3);
        Input.ActionRelease("move_right");
        original.EquipSlot(0,"");
        Check(!player.InCompanionFlight && partner.Flight==null && !partner.InCarryPose
            && partner.FlightVisuals.All(n=>Mathf.IsZeroApprox(n.Rotation)) && player.FlightVisuals.All(n=>Mathf.IsZeroApprox(n.Rotation)),
            "unequipping ends rescue and clears swing");
        Check(player.YSortEnabled == playerSort && partner.YSortEnabled == partnerSort, "interrupted rescue restores actor sorting");
        Check(player.GetIndex() == originalPlayerIndex && partner.GetIndex() == originalPartnerIndex,
            "interrupted rescue restores sibling order");
        Check(!InFlightPose() && partner.FlightShadow.Scale.IsEqualApprox(partnerShadowScale)
            && player.FlightVisuals.Select((n,i)=>n.Position.IsEqualApprox(playerOrigins[i])).All(x=>x)
            && partner.FlightVisuals.Select((n,i)=>n.Position.IsEqualApprox(partnerOrigins[i])).All(x=>x),
            "interrupted ascent restores all original transforms");
        Check(!player.GetCollisionExceptions().Contains(lowBody)
            && PlatformCarryPhysics.BodyGroundPosition(player).DistanceTo(center) > 200
            && !player.TestMove(player.GlobalTransform, Vector2.Zero, null, 0.08f, true),
            "interruption inside a partition finds a clear landing before restoring collision");
        fixture.QueueFree();
        player.GlobalPosition = start;
        partner.SnapToPlayer();
        original.Progression = rules;
        original.AllowLoadoutChanges = false;
        await Frames(4);
        Check(original.AvailableSlots == 3 && original.EquippedSupportSkillId == "" && original.GetActiveShieldPoints() == 0,
            "unloading the second loadout leaves the first executor untouched");
    }

    private void CheckStandaloneHealingEffects()
    {
        var prop = new Node2D { Name = "Fountain", Rotation = .45f, Scale = new(.7f, 1.3f) };
        AddChild(prop);
        var anchor = new Marker2D { Name = "Outlet", Position = new(32, -14) };
        prop.AddChild(anchor);
        var scene = GD.Load<PackedScene>("res://resources/effects/HealingArea.tscn");
        var first = scene.Instantiate<HealingParticles>();
        var second = scene.Instantiate<HealingParticles>();
        first.Radius = 75;
        anchor.AddChild(first);
        prop.AddChild(second);
        prop.Position += new Vector2(10, -20);
        Check(first.Loop && first.ShowRing && first.GlobalTransform.IsEqualApprox(anchor.GlobalTransform)
            && second.Radius != first.Radius, "independent area effects follow arbitrary transformed anchors");
        first.DepthRatio = .6f;
        float depth = first.Radius * first.DepthRatio;
        first.ProjectionHeight = depth;
        Check(!first.TryGetTangentAngle(out _), "no cone at the ellipse boundary");
        first.ProjectionHeight = depth * 2;
        Check(first.TryGetTangentAngle(out float angle) && angle < 0 &&
            Mathf.IsEqualApprox(Mathf.Sin(angle), -.5f), "tangent contacts the upper arc");
        foreach (float theta in new[] { angle, Mathf.Pi - angle })
        {
            var point = new Vector2(first.Radius * Mathf.Cos(theta), depth * Mathf.Sin(theta));
            var normal = new Vector2(point.X / (first.Radius * first.Radius), point.Y / (depth * depth));
            Check(Mathf.Abs(normal.Dot(point - Vector2.Up * first.ProjectionHeight)) < .00001f,
                "projection edge perpendicular to ellipse normal");
        }
        first.Free();
        Check(IsInstanceValid(second) && second.IsInsideTree(), "interrupting one effect preserves the other");
        prop.Free();
        Check(!IsInstanceValid(second), "unloading ordinary prop releases loop");
    }

    private async Task CheckDecoys(Node2D world, SamplePlayer player, P2CompanionController partner,
        P2SupportSkillDefinition definition, P2SupportSkillDefinition guard)
    {
        var sprite = partner.GetNode<CanvasItem>(partner.SpritePath);
        var outline = partner.GetNode<CanvasItem>(partner.OutlinePath);
        var guards = GD.Load<PackedScene>("res://scenes/actors/characters/Enemy_Normal_guard1.tscn");
        var tasks = partner.Tasks!;
        const double frame = 1.0 / 60;
        foreach (string branch in new[] { "", "flash", "explode" })
        foreach (string ending in new[] { "expiry", "recall", "last-frame", "move", "guard", "unequip", "room", "unload" })
        {
            string label = $"decoy {(branch == "" ? "base" : branch)} {ending}";
            partner.GlobalPosition = player.GlobalPosition;
            var group = new Node2D { Position = new(123, -75), Rotation = .25f };
            world.AddChild(group);
            SampleEnemy Spawn(float offset)
            {
                var enemy = guards.Instantiate<SampleEnemy>();
                enemy.Position = group.ToLocal(partner.GlobalPosition + Vector2.Right * offset);
                group.AddChild(enemy);
                enemy.SetPhysicsProcess(false);
                enemy.StateMachine!.ProcessMode = ProcessModeEnum.Disabled;
                return enemy;
            }
            var near = Spawn(240);
            var far = Spawn(780);
            int hp = near.CurrentHealth, farHp = far.CurrentHealth;
            var skill = definition.CreateSkill(branch);
            skill.CooldownSeconds = 45;
            var probe = new P2SupportExecutor { AllowLoadoutChanges = true, EquippedSkills = new() { skill } };
            if (ending == "guard") probe.EquippedSkills.Add(guard);
            partner.AddChild(probe);
            var slot = probe.GetSlot(0)!;
            if (branch == "" && ending == "expiry")
            {
                await Until(() => partner.Treatment is { Acting: true });
                Check(!partner.IsDecoyActive && !near.Distracted, "decoy windup precedes projection");
                await Until(() => partner.IsDecoyActive);
            }
            else probe.CastAutomatic(slot);
            probe.SetPhysicsProcess(false);
            var origin = partner.GlobalPosition;
            near.GlobalPosition = origin + Vector2.Right * 240;
            far.GlobalPosition = origin + Vector2.Right * 780;
            var projection = partner.GetChildren().OfType<CanvasItem>().Single(node =>
                node.SceneFilePath == ((P2DecoySkillHandler)slot.Handler!).HologramScene!.ResourcePath);
            Check(projection.Visible && !sprite.Visible && !outline.Visible, label + " projection replaces actor");
            partner.Stun(.2f);
            Check(partner.IsDecoyActive && near.CombatTarget == partner && !partner.IsStunned
                && !tasks.TryCommand(P2TaskKind.None) && partner.IsDecoyActive, label + " attracts and rejects invalid orders");

            int flashes = 0, explosions = 0;
            void Count(Node node)
            {
                if (node is Kuros.Effects.DiscoFlashRays) flashes++;
                if (node is BoomDmgEffect) explosions++;
            }
            world.ChildEnteredTree += Count;
            // 用执行器时钟精确推进到 60 Hz 的最后一帧，不依赖渲染帧率。
            probe._PhysicsProcess(ending is "recall" or "move" ? 0 : 8 - frame);
            Check(partner.IsDecoyActive && flashes + explosions == 0, label + " still active before end");
            RoomScope2D? scope = null;
            switch (ending)
            {
                case "expiry":
                    probe._PhysicsProcess(frame);
                    Check(!partner.IsDecoyActive && tasks.TryCommand(P2TaskKind.Recall), label + " recall after expiry");
                    tasks.Cancel();
                    break;
                case "guard":
                    Check(probe.TryManual(new P2SkillChoice(probe.GetSlot(1)!, "guard", origin + Vector2.Right))
                        && partner.Guard != null, label + " manual guard accepted");
                    break;
                case "room":
                    scope = new RoomScope2D { Bounds = new Rect2(world.ToLocal(origin) - Vector2.One * 2000, Vector2.One * 4000) };
                    world.AddChild(scope);
                    probe._PhysicsProcess(frame);
                    break;
                case "unequip": Check(probe.EquipSlot(0, ""), label); break;
                case "unload": probe.Free(); break;
                default:
                    Check(tasks.TryCommand(ending == "move" ? P2TaskKind.MoveTo : P2TaskKind.Recall,
                        origin + Vector2.Left * 400), label + " accepted");
                    tasks.Cancel();
                    break;
            }
            Check(!partner.IsDecoyActive && !near.Distracted && !far.Distracted && sprite.Visible && outline.Visible
                && !projection.Visible && projection.IsQueuedForDeletion(), label + " immediate cleanup");
            if (IsInstanceValid(probe))
            {
                probe._PhysicsProcess(frame * 2);
                probe.Free();
            }
            await Frames(2);
            world.ChildEnteredTree -= Count;
            bool attack = ending is "expiry" or "recall" or "last-frame" or "move" or "guard";
            bool flash = attack && branch == "flash", boom = attack && branch == "explode";
            Check(flashes == (flash ? 1 : 0) && explosions == (boom ? 1 : 0)
                && (near.EffectController?.GetEffect("yui_decoy_stun") is FreezeEffect { Duration: 3 }) == flash
                && near.CurrentHealth == hp - (boom ? 20 : 0)
                && far.CurrentHealth == farHp && far.EffectController?.GetEffect("yui_decoy_stun") == null,
                label + " effect count, stun, damage and range");
            if (boom)
                Check(near.TryConsumeKnockbackRequest(out var direction, out float distance, out float duration, .1f)
                    && direction.X > .99f && distance == 300 && Mathf.IsEqualApprox(duration, .35f), label + " knockback");
            scope?.Free();
            group.Free();
        }
        partner.GlobalPosition = player.GlobalPosition;
    }

    private async Task CheckShields(Node2D world, SamplePlayer player, P2CompanionController partner, P2SupportSkillDefinition shield)
    {
        var controller = ChargeShieldController.GetOrCreate(player);
        var start = player.GlobalPosition;
        partner.GlobalPosition = start;
        var enemies = new[] { Vector2.Left, Vector2.Right }.Select(direction => {
            var enemy = GD.Load<PackedScene>("res://scenes/actors/characters/Enemy_Normal_guard1.tscn").Instantiate<SampleEnemy>();
            enemy.Position = world.ToLocal(start + direction * 240);
            world.AddChild(enemy);
            enemy.SetPhysicsProcess(false);
            enemy.StateMachine!.ProcessMode = ProcessModeEnum.Disabled;
            return enemy;
        }).ToArray();
        P2SupportExecutor Equip(string branch)
        {
            var skill = shield.CreateSkill(branch);
            var probe = new P2SupportExecutor { EquippedSkills = new() { skill } };
            partner.AddChild(probe);
            return probe;
        }
        partner.GlobalPosition = start + Vector2.Right * 850;
        var basic = Equip("");
        var settings = (P2ShieldSkillHandler)basic.GetSlot(0)!.Handler!;
        Check(settings.IdleSeconds == 10 && settings.ImmunitySeconds == 1 && settings.ActiveEffect != null, "base shield timing and ring");
        settings.IdleSeconds = .25f;
        await Until(() => partner.Treatment?.Settings == settings && PlayingOnPartner(partner, "move"));
        Check(!controller.IsActive && basic.GetSupportSkillCooldownRemainingSeconds(shield.SkillId) == 0,
            "shield approaches without spending cooldown");
        await Until(() => partner.Treatment is { Acting: true });
        Check(!controller.IsActive && PlayingOnPartner(partner, "action")
            && Mathf.IsEqualApprox(partner.GlobalPosition.DistanceTo(player.GlobalPosition), settings.StandOff),
            "shield winds up at player side");
        var otherOwner = new object();
        controller.Apply(otherOwner, 2, null, null, 1, Colors.White, 0, 1);
        await Frames(2);
        Check(partner.Treatment == null && controller.Charges == 2
            && basic.GetSupportSkillCooldownRemainingSeconds(shield.SkillId) == 0, "replacement interrupts shield windup");
        controller.ClearIfOwned(otherOwner);
        await Until(() => controller.IsActive);
        Check(PlayingOnPartner(partner, "action") && basic.GetSupportSkillCooldownRemainingSeconds(shield.SkillId) > 59,
            "shield and cooldown start during action");
        Check(basic.GetShieldRemainingSeconds() > 0, "shield reports unused time");
        await Frames(20);
        Check(!controller.IsActive, "unused shield expires");
        basic.Free();

        var originalPositions = enemies.Select(e => e.GlobalPosition).ToArray();
        var replaced = Equip("");
        await Until(() => controller.IsActive);
        controller.Apply(otherOwner, 2, null, null, 1, Colors.White, 0, 1);
        replaced.Free();
        Check(controller.Charges == 2, "unequip preserves replacement shield");
        controller.ClearIfOwned(otherOwner);

        var shock = Equip("boost");
        var health = enemies.Select(e => e.CurrentHealth).ToArray();
        var speeds = enemies.Select(e => e.Speed).ToArray();
        await Until(() => controller.IsActive);
        var electric = (P2ShieldSkillHandler)shock.GetSlot(0)!.Handler!;
        var radius = electric.ShockRadius;
        Check(Kuros.Fx.ShieldEllipse.Contains(Vector2.Right * radius, radius, electric.ShockDepthRatio)
            && !Kuros.Fx.ShieldEllipse.Contains(Vector2.Down * radius * .71f, radius, electric.ShockDepthRatio)
            && controller.RingRadius > 0, "electric shield uses projected range and actual ring");
        foreach (var delta in new[] { new Vector2(180, -95), new Vector2(-20, 10), Vector2.Zero, new Vector2(30, 0) })
        {
            var edge = Kuros.Fx.ShieldEllipse.Nearest(delta, 100, 50);
            var normal = new Vector2(edge.X, 4 * edge.Y);
            Check(Mathf.IsEqualApprox(edge.Dot(normal), 10000)
                && Mathf.Abs(normal.Normalized().Cross((delta - edge).Normalized())) < .001f
                && edge.X * delta.X >= 0 && edge.Y * delta.Y >= 0, "arc starts at nearest ellipse point");
        }
        foreach (var enemy in enemies) enemy.ProcessMode = ProcessModeEnum.Disabled;
        enemies[0].GlobalPosition = player.GlobalPosition + Vector2.Up * radius * .85f;
        enemies[1].GlobalPosition = player.GlobalPosition + Vector2.Down * radius * .85f;
        await Frames(68);
        Check(!player.GetChildren().OfType<Kuros.Fx.ShieldDischarge>().Any()
            && enemies.Select(e=>e.CurrentHealth).SequenceEqual(health), $"empty pulse outside depth {radius * electric.ShockDepthRatio} at {enemies[0].GlobalPosition - player.GlobalPosition}, {enemies[1].GlobalPosition - player.GlobalPosition}");
        enemies[0].GlobalPosition = start + new Vector2(-510, -155);
        enemies[1].GlobalPosition = start + new Vector2(520, 110);
        await Frames(40);
        Check(enemies.Select(e=>e.CurrentHealth).SequenceEqual(health), "no immediate shock before next pulse");
        await Until(() => enemies.All(e => e.EffectController?.GetEffect("yui_shield_slow") != null), 32);
        await Frames(5);
        Check(enemies.Select((e,i)=>Mathf.IsEqualApprox(e.Speed, speeds[i]*.7f)).All(ok=>ok)
            && player.GetChildren().OfType<Kuros.Fx.ShieldDischarge>().Single().TargetCount == enemies.Length, "one arc per target and both slowed");
        if (DisplayServer.GetName() != "headless")
        {
            var view = GetViewport().CanvasTransform;
            GetViewport().CanvasTransform = new Transform2D(0, GetViewport().GetVisibleRect().GetCenter() - player.GetVisualAnchorWorld());
            SavePreview("shield-shock");
            GetViewport().CanvasTransform = view;
        }
        foreach (var enemy in enemies) enemy.ProcessMode = ProcessModeEnum.Inherit;
        await Frames(20);
        Check(enemies.Select((e,i)=>e.CurrentHealth == health[i]-10).All(ok=>ok), "ten shock damage per target");
        shock.Free();
        await Frames(45);
        Check(!controller.IsActive && !player.GetChildren().OfType<Kuros.Fx.ShieldDischarge>().Any()
            && enemies.Select((e,i)=>Mathf.IsEqualApprox(e.Speed,speeds[i])).All(ok=>ok), "unequip releases arcs and slow expires");

        for (int i = 0; i < enemies.Length; i++) enemies[i].GlobalPosition = originalPositions[i];
        var counter = Equip("quick");
        var retaliation = (P2ShieldSkillHandler)counter.GetSlot(0)!.Handler!;
        Check(retaliation.IdleSeconds == 5 && retaliation.StunSeconds == 3, "counter shield timing");
        retaliation.IdleSeconds = .3f;
        await Until(() => controller.IsActive);
        await Frames(12);
        int hp = player.CurrentHealth;
        player.TakeDamage(4, start, enemies[0]);
        await Frames(14);
        Check(controller.WindowRemaining > 0 && enemies[0].EffectController?.GetEffect("yui_shield_stun") == null,
            "late ranged block keeps full window without stun");
        player.TakeDamage(8, start, enemies[1], Kuros.Core.Events.DamageSource.MeleeContact);
        Check(enemies[1].EffectController?.GetEffect("yui_shield_stun") is FreezeEffect { Duration: 3 }
            && player.CurrentHealth == hp && counter.TotalShieldAbsorbedDamage == 12, "melee counter stuns only attacker");
        await Frames(50);
        Check(!controller.IsActive, "second block does not extend immunity");
        counter.Free();
        foreach (var enemy in enemies) enemy.Free();
    }

    private async Task CheckHealingBranches(P2SupportSkillDefinition definition)
    {
        var saves = Kuros.Managers.SaveManager.Instance!;
        var old = saves.CurrentGameData;
        saves.SetCurrentGameData(new Kuros.Managers.GameSaveData());
        saves.BeginRun();
        var root = new Node2D { Position = new(250, 110), Scale = new(.8f,.8f) };
        AddChild(root);
        var hero = GD.Load<PackedScene>("res://scenes/actors/characters/main_character.tscn").Instantiate<SamplePlayer>();
        hero.Name = "Patient";
        root.AddChild(hero);
        var ally = GD.Load<PackedScene>("res://scenes/actors/characters/P2.tscn").Instantiate<P2CompanionController>();
        ally.PlayerPath = new NodePath("../Patient");
        ally.EnableFreeRoam = false;
        ally.GetNode<P2DialogueController>("AI_Dialogue").EnableHints = false;
        root.AddChild(ally);
        var executor = ally.Tasks!.Skills!;
        executor.AllowLoadoutChanges = true;
        void Equip(int branch)
        {
            var skill = definition.CreateSkill(definition.Branches[branch].Id);
            skill.CooldownSeconds = 60;
            executor.Progression = new() { Skills = new() { skill } };
            Check(executor.EquipSlot(0,skill.SkillId), "branch equipped " + branch);
        }
        P2HealingField? Field() => ally.GetChildren().OfType<P2HealingField>().FirstOrDefault(f=>!f.IsQueuedForDeletion());
        Equip(1);
        int threshold = hero.MaxHealth / 3;
        hero.RestoreHealth(threshold);
        await Frames(15);
        Check(Field() == null, "exact third does not start field");
        ally.GlobalPosition = hero.GlobalPosition + Vector2.Right * 650;
        Check(ally.Tasks.TryCommand(P2TaskKind.HoldPosition,ally.GlobalPosition), "explicit order before field");
        hero.RestoreHealth(threshold - 1);
        await Frames(12);
        Check(Field() == null && ally.Tasks.Active, "does not abandon explicit orders");
        var resting = ally.FlightVisuals.Select(v => v.Position).ToArray();
        var shadow = ally.FlightShadow!;
        var shadowScale = shadow.Scale;
        bool Restored() => ally.FlightVisuals.Select((v,i) => v.Position.IsEqualApprox(resting[i])).All(x => x)
            && shadow.Scale.IsEqualApprox(shadowScale);
        ally.Tasks.Cancel();
        await Until(()=>Field() != null);
        var field = Field()!;
        var stream = field.GetChildren().OfType<HealingParticles>().Single();
        Check(stream is { ZAsRelative: false, ZIndex: 3, GroundRing: { ZAsRelative: false, ZIndex: 1 } }
            && stream.GroundRing.GlobalTransform.IsEqualApprox(stream.GlobalTransform),
            "absolute ground and projection layers share the footprint");
        stream._Process(3);
        Check(!stream.IsQueuedForDeletion() && stream.Radius == field.Radius, "field particles loop at gameplay radius");
        Check(ally.GlobalPosition.DistanceTo(hero.GlobalPosition) < 100 && field.GlobalPosition.IsEqualApprox(ally.GlobalPosition)
            && field.GlobalScale.IsEqualApprox(Vector2.One), "field centered on companion with world radius");
        var origin = hero.GlobalPosition;
        executor._PhysicsProcess(1);
        Check(hero.CurrentHealth == threshold + 5, "first tick crosses threshold");
        Check(stream.ProjectionHeight > 0 && shadow.Scale.X < shadowScale.X &&
            ally.FlightVisuals.Select((v,i) => v.GlobalPosition.IsEqualApprox(
                ally.ToGlobal(resting[i]) + Vector2.Up * stream.ProjectionHeight)).All(x => x),
            "healing projection lifts sprite and outlines by world height");
        Check(stream.DepthRatio == field.DepthRatio && field.Contains(field.GlobalPosition + Vector2.Right * field.Radius * .9f)
            && !field.Contains(field.GlobalPosition + Vector2.Down * (field.Radius * stream.DepthRatio + 1)),
            "healing footprint matches projected ellipse");
        var burst = hero.GetChildren().OfType<HealingParticles>().Single();
        Check(!burst.ZAsRelative && burst.ZIndex == 3, "healing tick stays at absolute Z 3");
        Check(burst.GlobalPosition.IsEqualApprox(hero.GetVisualAnchorWorld()) && burst.GlobalScale.IsEqualApprox(Vector2.One),
            "healing particles use transformed patient anchor and world size");
        burst._Process(3);
        Check(burst.IsQueuedForDeletion(), "single burst expires");
        hero.GlobalPosition += Vector2.Right * 500;
        executor._PhysicsProcess(1);
        Check(hero.CurrentHealth == threshold + 5 && field.GlobalPosition.IsEqualApprox(ally.GlobalPosition),
            "outside misses tick and field stays with companion");
        Check(!hero.GetChildren().OfType<HealingParticles>().Any(p => !p.IsQueuedForDeletion()),
            "outside tick emits no burst");
        await Frames(35);
        Check(ally.GlobalPosition.DistanceTo(hero.GlobalPosition) < field.Radius &&
            field.GlobalPosition.IsEqualApprox(ally.GlobalPosition), "companion follows above threshold and brings field back");
        origin = hero.GlobalPosition;
        if (DisplayServer.GetName() != "headless")
        {
            var previous = GetViewport().GetCamera2D();
            var camera = new Camera2D();
            AddChild(camera);
            camera.GlobalPosition = origin + Vector2.Up * stream.ProjectionHeight * .5f;
            camera.Zoom = Vector2.One * (GetViewportRect().Size.Y / (stream.ProjectionHeight + 560));
            camera.MakeCurrent();
            camera.ForceUpdateScroll();
            SavePreview("healing-projection");
            camera.Free();
            previous?.MakeCurrent();
        }
        executor._PhysicsProcess(8);
        Check(Restored(), "healing end restores visuals and shadow");
        Check(hero.CurrentHealth == threshold - 1 + 54 && Field() == null && !executor.ShouldFollowForHealing(),
            "reentry and final tick without catch-up, follow released");
        hero.RestoreHealth(1);
        ally.GlobalPosition = origin;
        executor._PhysicsProcess(51);
        Check(Field() != null, "field ready after cooldown");
        var bounds = new Rect2(origin - new Vector2(1200, 900), new Vector2(2400, 1800));
        executor._PhysicsProcess(.5);
        Check(!Restored(), "second field lifts before room exit");
        Check(!((P2HealingFieldHandler)executor.GetSlot(0)!.Handler!).Automatic(executor),
            "an active projection rejects a second cast at low health even without cooldown checks");
        RoomScope2D.Attach(root, bounds);
        executor._PhysicsProcess(1);
        Check(Field() == null && hero.CurrentHealth == 1 && Restored(),
            $"room change cancels field before healing (ended={Field() == null}, hp={hero.CurrentHealth}, restored={Restored()})");
        await Frames(2);
        Check(!IsInstanceValid(stream), "field particles released with field");
        executor._PhysicsProcess(60);
        executor._PhysicsProcess(.5);
        Check(Field() != null && !Restored() && executor.EquipSlot(0,"") && Field() == null && Restored(), "unequip ends field");
        Equip(0);
        executor._PhysicsProcess(65);
        Check(hero.CurrentHealth == 1, "revival replaces normal healing");
        var card = GD.Load<Kuros.Systems.BuildEffectDefinition>("res://resources/builds/BuildNormal_A_006.tres");
        var cardScene = card.EffectEntries.Single().Scene;
        var guard = hero.EffectController.AddEffectFromScene(cardScene) as RevivalEffect;
        Check(guard is { HealthRatio: 1, Duration: 0 }, "full revival card inherits the shared effect");
        bool sawZero = false;
        hero.HealthChanged += (current,_) => sawZero |= current == 0;
        int healingBefore = executor.TotalHealFromSkills;
        Check(hero.TakeDamage(10000,bypassMergeWindow:true) && hero.CurrentHealth == hero.MaxHealth
            && !hero.IsDeadOrDying && !sawZero && executor.TotalHealFromSkills == healingBefore
            && saves.ActiveRun!.UsedRevivals.Count == 1, "card revives at full health without consuming companion rescue");
        hero.EffectController.RemoveEffect(guard!);
        var reapplied = hero.EffectController.AddEffectFromScene(cardScene) as RevivalEffect;
        reapplied!.Tick(65);
        await Until(() => hero is not Kuros.Actors.Heroes.MainCharacter { IsHitInvincible: true });
        await Until(() => !hero.GetChildren().OfType<HealingParticles>().Any());
        saves.ActiveRun!.EnterFloor(new Kuros.Systems.Stage.StageConfig { Floor = 2 });
        Check(ally.Tasks.TryCommand(P2TaskKind.MoveTo,origin + Vector2.Right * 500), "task before lethal hit");
        ally.Stun(4);
        ally.GlobalPosition = origin + Vector2.Right * 750;
        Check(hero.TakeDamage(10000,bypassMergeWindow:true) && !hero.IsDeadOrDying && sawZero && hero.IsDowned
            && hero.CurrentHealth == 0 && !ally.Tasks.Active && !ally.IsStunned
            && saves.ActiveRun!.UsedRevivals.Count == 2 && hero.StateMachine.CurrentState?.Name == "Downed"
            && ally.GlobalPosition.DistanceTo(hero.GlobalPosition) > 500, "rescue reserves once before death without teleporting");
        hero.RestoreHealth(hero.MaxHealth);
        Check(!hero.TakeDamage(10000,bypassMergeWindow:true) && hero.CurrentHealth == 0
            && !hero.StateMachine.ChangeState("Idle"), "downed rejects ordinary healing, damage and movement");
        await Frames(5);
        Check(PlayingOnPartner(ally,"move") && ally.GlobalPosition.DistanceTo(hero.GlobalPosition) < 750
            && hero is Kuros.Actors.Heroes.MainCharacter { CurrentAnimationName: "death" }, "rescue approaches during death animation");
        await Until(() => PlayingOnPartner(ally,"action"), 100);
        void RescuePreview(string file)
        {
            if (DisplayServer.GetName() == "headless") return;
            var previous = GetViewport().GetCamera2D();
            var camera = new Camera2D();
            AddChild(camera);
            camera.GlobalPosition = (hero.GlobalPosition + ally.GlobalPosition) / 2 + Vector2.Up * 145;
            camera.Zoom = Vector2.One * (GetViewportRect().Size.Y / 650);
            camera.MakeCurrent();
            camera.ForceUpdateScroll();
            SavePreview(file);
            camera.Free();
            previous?.MakeCurrent();
        }
        await Frames(15);
        Check(hero.IsDowned && hero.CurrentHealth == 0 && !hero.GetChildren().OfType<HealingParticles>().Any()
            && Mathf.IsEqualApprox(ally.GlobalPosition.DistanceTo(hero.GlobalPosition), ally.Treatment!.Settings.StandOff),
            "action windup beside downed player does not heal early");
        RescuePreview("rescue-downed");
        await Until(() => !hero.IsDowned, 40);
        Check(hero.CurrentHealth == hero.MaxHealth/2 && hero.StateMachine.CurrentState?.Name == "Idle"
            && !hero.IsDeadOrDying && PlayingOnPartner(ally,"action"), "action impact revives at half before recovery ends");
        Check(hero.GetChildren().OfType<HealingParticles>().Any(), "revival emits healing particles");
        Check(!hero.TakeDamage(10000,bypassMergeWindow:true), "recovery protection blocks immediate lethal hit");
        if (DisplayServer.GetName() != "headless")
        {
            await Frames(12);
            RescuePreview("rescue-healed");
        }
        Check(executor.EquipSlot(0,""), "remove spent revival");
        Equip(0);
        await Until(() => hero is not Kuros.Actors.Heroes.MainCharacter { IsHitInvincible: true });
        saves.ActiveRun!.EnterFloor(new Kuros.Systems.Stage.StageConfig { Floor = 3 });
        Check(hero.TakeDamage(10000,bypassMergeWindow:true) && hero.IsDeadOrDying,
            "third lethal hit kills after both revivals are spent");
        root.Free();
        saves.BeginRun();
        var solo = GD.Load<PackedScene>("res://scenes/actors/characters/main_character.tscn").Instantiate<SamplePlayer>();
        AddChild(solo);
        var custom = (RevivalEffect)solo.EffectController.AddEffectFromScene(cardScene)!;
        custom.HealthRatio = .75f;
        Check(solo.TakeDamage(10000, bypassMergeWindow:true) && solo.CurrentHealth == Mathf.RoundToInt(solo.MaxHealth * .75f)
            && !solo.IsDeadOrDying, "new run restores the card charge and honors a custom ratio without a companion");
        solo.Free();
        foreach (string interruption in new[] { "lethal during basic", "unequip", "unload", "timeout" })
        {
            saves.BeginRun();
            var patient = GD.Load<PackedScene>("res://scenes/actors/characters/main_character.tscn").Instantiate<SamplePlayer>();
            patient.Name = "RescueTarget";
            AddChild(patient);
            var helper = GD.Load<PackedScene>("res://scenes/actors/characters/P2.tscn").Instantiate<P2CompanionController>();
            helper.PlayerPath = new NodePath("../RescueTarget");
            AddChild(helper);
            var support = helper.Tasks!.Skills!;
            support.AllowLoadoutChanges = true;
            if (interruption == "lethal during basic")
            {
                support.Progression = new() { Skills = new() { definition } };
                Check(support.EquipSlot(0, definition.SkillId), "equip basic healing without revival");
                patient.RestoreHealth(1);
                await Until(() => helper.Treatment is { Acting: true });
                Check(patient.TakeDamage(10000, bypassMergeWindow:true) && patient.IsDeadOrDying && !patient.IsDowned,
                    "ordinary healing does not protect against lethal damage");
                await Frames(34);
                Check(helper.Treatment == null && patient.CurrentHealth == 0 && support.TotalHealFromSkills == 0
                    && saves.ActiveRun!.UsedRevivals.Count == 0 && support.GetSupportSkillCooldownRemainingSeconds(definition.SkillId) == 0,
                    "death interrupts basic heal without a late tick, cooldown or revival charge");
                helper.Free();
                patient.Free();
                continue;
            }
            var revive = definition.CreateSkill(definition.Branches[0].Id);
            support.Progression = new() { Skills = new() { revive } };
            Check(support.EquipSlot(0,revive.SkillId) && patient.TakeDamage(10000,bypassMergeWindow:true)
                && patient.IsDowned, "reserved rescue before " + interruption);
            if (interruption == "unload") helper.Free();
            else if (interruption == "unequip") Check(support.EquipSlot(0,""), "interrupt rescue by unequipping");
            else helper.ProcessMode = ProcessModeEnum.Disabled;
            await Until(() => !patient.IsDowned, 230);
            Check(!patient.IsDeadOrDying && patient.CurrentHealth == patient.MaxHealth/2
                && saves.ActiveRun!.UsedRevivals.Count == 1, "player finishes reserved rescue after " + interruption);
            if (IsInstanceValid(helper)) helper.Free();
            patient.Free();
        }
        saves.SetCurrentGameData(old);
        await Frames(2);
    }
}
