using System;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using Kuros.Companions;
using Kuros.Core;
using Kuros.Fx;
using Kuros.Items.Pickups;
using Kuros.Items.World;
using Kuros.Scenes;
using Kuros.Systems.AI;

public partial class P2TaskProbe : Node2D
{
    private bool _isolated;
    private int _checks;
    private async Task Frames(int count = 1)
    {
        for (int i = 0; i < count; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
    }
    private static bool PlayingOnPartner(P2CompanionController partner, string expected)
    {
        var sprite = partner.ResolveSpineSprite();
        if (sprite == null || partner.VisualGroup is not { OutlineEnabled: true }) return false;
        var state = sprite.Call("get_state").AsGodotObject();
        var entry = state?.Call("get_current", 0).AsGodotObject();
        var animation = entry?.Call("get_animation").AsGodotObject();
        return animation?.Call("get_name").AsString() == expected;
    }

    private void SavePreview(string fileName)
    {
        // 离屏窗口可能停止自动绘制。主动提交当前帧，避免一直等待 FramePostDraw。
        RenderingServer.ForceDraw(false);
        using var image = GetViewport().GetTexture().GetImage();
        if (image == null || image.IsEmpty() || image.SavePng($"res://.godot/p2-check/{fileName}.png") != Error.Ok)
            throw new InvalidOperationException($"Failed to capture {fileName}");
    }
    private async Task Until(Func<bool> condition, int limit = 200)
    {
        for (int i = 0; i < limit && !condition(); i++) await Frames();
        if (!condition()) throw new InvalidOperationException("Timed out waiting for companion");
    }
    private void Check(bool ok, string message)
    {
        if (!ok) throw new InvalidOperationException(message);
        _checks++;
        GD.Print("[P2Probe] PASS " + message);
    }

    public override void _EnterTree()
    {
        _isolated = OS.GetEnvironment("APPDATA").Replace('\\','/').Contains("/.godot/p2-check/", StringComparison.OrdinalIgnoreCase);
        if (!_isolated) return;
        if (GetNodeOrNull<EnemyStageWarmer>("/root/EnemyStageWarmer") is {} enemies) enemies.EnemySceneDirs = new();
        if (GetNodeOrNull<ParticleEffectWarmer>("/root/ParticleEffectWarmer") is {} particles) particles.ScenesToWarm = new();
    }

    public override async void _Ready()
    {
        if (!_isolated) { GD.PushError("Run via RunP2Checks.ps1"); GetTree().Quit(1); return; }
        try
        {
            if (OS.GetCmdlineUserArgs().Contains("--map-console")) await CheckMapConsole();
            else if (OS.GetCmdlineUserArgs().Contains("--healing"))
            {
                CheckStandaloneHealingEffects();
                await CheckHealingBranches(GD.Load<P2SupportSkillDefinition>("res://resources/companions/skills/Heal.tres"));
            }
            else
            {
                bool combatOnly = OS.GetCmdlineUserArgs().Contains("--combat-reaction");
                if (!combatOnly) await Run();
                await CheckStunAttacks();
                await CheckImpact();
                await CheckCombatReactions();
                if (!combatOnly) await CheckDialogueLifecycle();
            }
            // 让已卸载的场景与脚本资源在引擎关闭 Mono 前释放。
            await Frames(2);
            GC.Collect();
            GC.WaitForPendingFinalizers();
            await Frames(5);
            GD.Print($"[P2Probe] COMPLETE {_checks} checks");
            GetTree().Quit();
        }
        catch (Exception error) { GD.PushError("[P2Probe] FAIL " + error); GetTree().Quit(1); }
    }

    private async Task Run()
    {
        await CheckMarkerScenes();
        await CheckLeverPreview();
        await CheckDecoyRescue();
        var world = new Node2D { Name = "OtherWorld" };
        AddChild(world);
        var player = GD.Load<PackedScene>("res://scenes/actors/characters/main_character.tscn").Instantiate<SamplePlayer>();
        player.Name = "Hero";
        world.AddChild(player);
        var p2 = GD.Load<PackedScene>("res://scenes/actors/characters/P2.tscn").Instantiate<P2CompanionController>();
        p2.Name = "Partner";
        var rig = p2.ResolveSpineSprite()!;
        p2.VisualGroup!.Name = "PartnerVisual";
        rig.Name = "PartnerRig";
        p2.PlayerPath = new NodePath("../Hero");
        p2.EnableFreeRoam = false;
        p2.FollowSpeed = 4000;
        p2.FollowSmoothing = 25;
        p2.HitInvincibilityDuration = .2f;
        var dialogue = p2.GetNode<P2DialogueController>("AI_Dialogue");
        // 只测指令 HUD，避免随机闲聊的 Dialogic 时间线跨测试场景存活。
        dialogue.EnableHints = false;
        var brain = p2.GetNode<P2SupportBrain>("AI_Brain");
        brain.EvaluateIntervalSeconds = 0.1f;
        world.AddChild(p2);
        brain.EnableAiDecisionBridge = false;
        var tasks = p2.Tasks!;
        var commands = p2.GetNode<P2CommandController>("Commands");
        var cursor = GetViewport().GetVisibleRect().GetCenter();
        commands.VirtualCursor = cursor;
        var exec = p2.GetNode<P2SupportExecutor>("AI_Executor");
        var provider = p2.GetNode<GameStateProvider>("GameStateProvider");
        await Frames(5);
        Check(tasks.CanCommand && commands.Companion == p2 && tasks.Carrier != null && p2.Player == player && provider.Companion == p2,
            "production scene bindings work under renamed nodes");
        Check(p2.ResolveSpineSprite() == rig && p2.FindChildren("*", "SpineSprite").Count == 1
            && rig.IsAncestorOf(tasks.Carrier!.HeldVisualAnchor) && !p2.VisualGroup.IsAncestorOf(p2.FlightShadow)
            && p2.VisualGroup.Material is ShaderMaterial, "single companion rig with held item anchor and separate shadow");
        Check(InputMap.HasAction(InputActions.CompanionCommand) && commands.KeyHint?.ActionName == commands.ActionName
            && InputActions.RebindableActions.Any(pair => pair.Action == commands.ActionName), "companion action is rebindable");
        Check(exec.EquippedSupportSkillId == "" && !exec.TryExecute(SupportDecision.TriggerSupportSkill("probe", "empty"))
            && !exec.TryExecute(SupportDecision.FetchWeapon("probe", "automatic")), "empty loadout and no automatic fetch");
        await CheckStandbySupport(world, player, p2, commands);
        await CheckStandbyRescue();
        await CheckThrowSupport(world, player, p2, exec.SupportSkills.Single(s => s.Handler is P2ThrowSkillHandler));
        await CheckModularSkills(world, player, p2, exec, commands);
        var poses = p2.GetNode<Kuros.Systems.FSM.StateMachine>(p2.StateMachinePath);
        var wasFollowing = p2.IsFollowingMode;
        p2.TriggerAction();
        Check(poses.CurrentState.Name == "Action" && wasFollowing == p2.IsFollowingMode, "instant action does not change follow mode");
        await Until(()=>poses.CurrentState.Name != "Action");
        Check(tasks.TryCommand(P2TaskKind.MoveTo, new Vector2(400, 0)), "standalone scene accepts movement");
        await Until(() => !tasks.Active);
        Check(tasks.Stage == P2TaskStage.Completed && p2.GlobalPosition.DistanceTo(new Vector2(400,0)) < 50, "movement really arrives");
        exec.AllowLoadoutChanges = true;
        Check(exec.EquipSlot(0, exec.SupportSkills.Single(s=>s.Handler is P2IntrusionSkillHandler).SkillId), "equip cracking");
        await CheckLeverRoom(world, player, p2);
        await CheckSharedChests(world, player, p2);
        exec.EquipSlot(0,"");
        exec.AllowLoadoutChanges = false;
        var leftRoom = new Node2D { Position = new Vector2(-1000, -500) };
        world.AddChild(leftRoom);
        var rightRoom = new Node2D { Position = new Vector2(1100, -500) };
        world.AddChild(rightRoom);
        RoomScope2D.Attach(leftRoom, new Rect2(-1000, -500, 2100, 1500));
        RoomScope2D.Attach(rightRoom, new Rect2(1100, -500, 2100, 1500));
        var target = new CompanionInteractable2D {
            Name = "CustomSwitch", Mode = CompanionInteractable2D.InteractionMode.Hold, Reach = 30
        };
        leftRoom.AddChild(target);
        target.GlobalPosition = new Vector2(900, 0);
        var other = new CompanionInteractable2D { Position = new Vector2(400, 500) };
        rightRoom.AddChild(other);
        int starts = 0, stops = 0;
        target.Activated += _ => starts++;
        target.Released += _ => stops++;
        p2.MoveRangeMax = 100;
        Check(tasks.TryCommand(P2TaskKind.HoldInteract, target: target) && starts == 0, "acceptance does not activate at a distance");
        await Until(() => target.Holder == p2);
        await Frames(20);
        Check(starts == 1 && stops == 0 && tasks.Stage == P2TaskStage.Holding, "continuous use survives roam leash");
        Check(!tasks.BlocksSupport, "stationary order permits support without giving up movement");
        Check(!tasks.TryCommand(P2TaskKind.Interact, target: other) && !tasks.TryCommand(P2TaskKind.MoveTo, other.GlobalPosition)
            && target.Holder == p2, "cross-room requests cannot interrupt a valid order");
        Check(!exec.TryExecute(SupportDecision.FetchWeapon("late", "old")) && target.Holder == p2, "delayed legacy decision rejected");
        var bridge = p2.GetNode<P2SupportDecisionBridge>("AI_DecisionBridge");
        Check(!bridge.TryBuildDecisionFromAiDecision(new AiDecision { IsValid = true, Intent = "attack" }, out _, out _)
            && bridge.TryBuildDecisionFromAiDecision(new AiDecision { IsValid = true, Intent = "loot" }, out var suggest, out _)
            && suggest.Intent == "show_hint" && target.Holder == p2, "model cannot attack or commandeer pickup");
        Coin SpawnCoin(Vector2 position, bool allowed = true)
        {
            var drop = GD.Load<PackedScene>("res://resources/effects/Coin.tscn").Instantiate<Coin>();
            drop.AllowCompanionPickup = allowed;
            drop.Position = leftRoom.ToLocal(position);
            leftRoom.AddChild(drop);
            return drop;
        }
        // 吸附范围外的金币仍需等同伴空闲后主动前往。
        Coin PlaceCoin() => SpawnCoin(new Vector2(450, 0));
        int beforeHold = player.GetGold();
        var holdPoint = p2.GlobalPosition;
        var magnet = SpawnCoin(holdPoint + Vector2.Down * 200);
        var denied = SpawnCoin(holdPoint, false);
        var across = SpawnCoin(new Vector2(1110, 0));
        await Frames(13);
        Check(magnet.GlobalPosition.DistanceTo(holdPoint) < 200 && !magnet.IsCollected,
            "a real coin moves toward the stationary collector far from its owner");
        await Frames(12);
        Check(player.GetGold() == beforeHold + 1 && target.Holder == p2 && holdPoint.IsEqualApprox(p2.GlobalPosition)
            && !denied.IsCollected && !across.IsCollected, "passive pickup respects permission and room without releasing the lever");
        denied.QueueFree();
        across.QueueFree();
        var coin = PlaceCoin();
        brain.CoinSearchRadius = 1000;
        await Frames(18);
        Check(!coin.IsCollected && starts == 1 && stops == 0, "coins never interrupt hold");
        int health = player.CurrentHealth;
        var hitArea = p2.SkillHitArea!;
        DamageDispatcher.DealDamage(hitArea, 123, attacker: player);
        DamageDispatcher.DealDamage(hitArea, 0, allowedFactions: TargetableFactions.Player);
        Check(!p2.IsHit && !p2.IsStunned && target.Holder == p2 && stops == 0,
            "friendly and zero damage leave the partner on the lever");
        bool intercepted = DamageDispatcher.DealDamage(hitArea, 123, allowedFactions: TargetableFactions.Player);
        var state = provider.CaptureGameState().Companions.Single();
        Check(!intercepted && stops == 1 && target.Holder == null && !tasks.Active && health == player.CurrentHealth,
            "damage passes through the partner and releases the lever once");
        Check(p2.IsHit && !p2.IsStunned && PlayingOnPartner(p2, "hit") && !state.Stunned && !state.Available
            && !tasks.TryCommand(P2TaskKind.MoveTo, Vector2.Zero), "hit blocks commands without reporting stun to AI");
        await Frames(3);
        Check(p2.IsHit && p2.GlobalPosition.IsEqualApprox(holdPoint), "follow stays paused during an ordinary hit");
        var duringStun = SpawnCoin(p2.GlobalPosition);
        duringStun.PickupDelay = 0;
        p2.Stun(0.45f);
        state = provider.CaptureGameState().Companions.Single();
        Check(!p2.IsHit && p2.IsStunned && PlayingOnPartner(p2, "stun") && state.Stunned && !state.Available
            && !tasks.TryCommand(P2TaskKind.MoveTo, Vector2.Zero) && stops == 1,
            "explicit stun replaces hit, reports stun to AI and rejects commands");
        await Frames(14);
        Check(p2.IsStunned && duringStun.IsCollected && player.GetGold() == beforeHold + 2,
            "stun blocks commands but leaves the coin magnet available");
        int gold = player.GetGold();
        await Until(() => player.GetGold() > gold);
        Check(player.GetGold() == gold + coin.CoinAmount && !p2.IsStunned, "idle companion collects a coin for player exactly once");
        await Frames(25);
        Check(starts == 1 && !tasks.Active, "stun does not replay spent authorization");
        Check(tasks.TryCommand(P2TaskKind.HoldInteract, target: target), "second explicit hold");
        await Until(() => target.Holder != null);
        player.GlobalPosition = new Vector2(1600, 0);
        await Frames(3);
        Check(!tasks.Active && stops == 2, "room change releases held mechanism once");
        player.GlobalPosition = Vector2.Zero;
        p2.SnapToPlayer();
        await Frames(4);
        Check(tasks.TryCommand(P2TaskKind.HoldPosition, Vector2.Zero), "hold position accepted");
        await Until(() => tasks.Stage == P2TaskStage.Holding);
        int sharedGold = player.GetGold();
        Check(poses.CurrentState.Name != "Hold", "standby is not a mechanism hold");
        var shared = SpawnCoin(player.GlobalPosition);
        int collections = 0;
        shared.Collected += (_, _) => collections++;
        await Frames(32);
        Check(collections == 1 && player.GetGold() == sharedGold + 1, "overlapping player and companion collect only once");
        var heldId = tasks.TaskId;
        p2.TakeDamage(1);
        await Frames(3);
        Check(p2.IsHit && !p2.IsStunned && tasks.Stage == P2TaskStage.Suspended && PlayingOnPartner(p2, "hit"),
            "hit suspends standby while the reaction plays");
        await Until(() => !p2.IsHit && tasks.Stage == P2TaskStage.Holding);
        p2.TakeDamage(1);
        Check(!p2.IsHit && !p2.IsStunned && !PlayingOnPartner(p2, "hit") && tasks.TaskId == heldId
            && tasks.Stage == P2TaskStage.Holding && tasks.CanCommand && provider.CaptureGameState().Companions.Single().Available,
            "hit recovers directly to the original standby order with post-hit protection");
        Input.ActionPress(commands.ActionName);
        await Frames(30);
        Check(commands.Menu.Visible, "long press opens command menu");
        Check(commands.Menu.GetGlobalRect().GetCenter().IsEqualApprox(cursor), "gesture origin matches the test pointer");
        if (DisplayServer.GetName() != "headless")
        {
            SavePreview("menu");
            await Frames();
        }
        Input.ActionRelease(commands.ActionName);
        await Frames(3);
        Check(!commands.Menu.Visible && tasks.TaskId == heldId && tasks.Active, "neutral release keeps previous task");
        Input.ActionPress(commands.ActionName);
        await Frames(30);
        GetTree().Paused = true;
        await Frames(2);
        Input.ActionRelease(commands.ActionName);
        await Frames(2);
        GetTree().Paused = false;
        await Frames(3);
        Check(!commands.Menu.Visible && tasks.TaskId == heldId, "pause discards pending gesture");
        target.Mode = CompanionInteractable2D.InteractionMode.Once;
        var oldCanvas = GetViewport().CanvasTransform;
        target.GlobalPosition = new Vector2(320, 100);
        GetViewport().CanvasTransform = new Transform2D(0, cursor - target.GlobalPosition);
        Input.ActionPress(commands.ActionName);
        await Frames(3);
        Input.ActionRelease(commands.ActionName);
        await Frames(3);
        await Until(() => !tasks.Active || tasks.TaskId == heldId);
        Check(starts == 3 && !tasks.Active, "short press activates opted-in mechanism once");
        GetViewport().CanvasTransform = oldCanvas;
        target.GlobalPosition = new Vector2(900, 0);
        Check(tasks.TryCommand(P2TaskKind.Interact, target: target), "accept a moving target");
        target.QueueFree();
        await Frames(3);
        Check(!tasks.Active && starts == 3 && !commands.Marker!.Visible, "target deletion clears the command marker");
        var toggle = new CompanionInteractable2D {
            Mode = CompanionInteractable2D.InteractionMode.Hold, ResumeHoldAfterStun = true
        };
        leftRoom.AddChild(toggle);
        toggle.GlobalPosition = new Vector2(250, 250);
        Check(tasks.TryCommand(toggle.Kind, target: toggle), "custom hold accepted");
        await Until(() => toggle.Holder == p2);
        long resumeId = tasks.TaskId;
        p2.TriggerAction();
        Check(poses.CurrentState.Name == "Hold", "active mechanism hold takes precedence over action");
        Check(PlayingOnPartner(p2, "hold"), "hold animation on outlined partner");
        p2.Stun(0.1f);
        Check(tasks.Stage == P2TaskStage.Suspended && toggle.Holder == null, "opt-in hold releases during stun");
        Check(poses.CurrentState.Name == "Stun" && !p2.IsHit && PlayingOnPartner(p2, "stun"), "stun replaces hold directly");
        await Until(() => toggle.Holder == p2);
        Check(tasks.TaskId == resumeId && tasks.Stage == P2TaskStage.Holding, "opt-in hold resumes after revalidation");
        Check(poses.CurrentState.Name == "Hold", "resumed mechanism restores pose");
        toggle.Enabled = false;
        await Frames(3);
        Check(!tasks.Active && toggle.Holder == null && !tasks.TryCommand(toggle.Kind, target: toggle),
            "revoked target permission releases and rejects reissue");
        Check(p2.CurrentTask == "Idle", "snapshot clears completed task");
        async Task Choose(Label option)
        {
            commands.VirtualCursor = cursor;
            await Frames(2);
            Input.ActionPress(commands.ActionName);
            await Frames(30);
            commands.VirtualCursor = option.GetGlobalRect().GetCenter();
            await Frames(2);
            long before = tasks.TaskId;
            Input.ActionRelease(commands.ActionName);
            await Frames(2);
            Check(tasks.TaskId == before + 1, "wheel release issues exactly one order");
            commands.VirtualCursor = cursor;
        }
        await Choose(commands.Move);
        Check(tasks.HasPlayerOrder && tasks.Kind == P2TaskKind.HoldPosition && commands.Marker!.Visible &&
            commands.Marker.GlobalPosition.IsEqualApprox(GetViewport().CanvasTransform.AffineInverse() * cursor),
            "standby marks the ordered world point under a scaled companion");
        await Choose(commands.Recall);
        await Until(() => !tasks.Active);
        Check(tasks.Kind == P2TaskKind.Recall && tasks.Stage == P2TaskStage.Completed, "recall restores autonomy");
        long beforeCancel = tasks.TaskId;
        Input.ActionPress(commands.ActionName);
        await Frames(30);
        Input.ActionRelease(commands.ActionName);
        await Frames(2);
        Check(tasks.TaskId == beforeCancel, "wheel center cancels without executing");
        Input.ActionPress(commands.ActionName);
        await Frames(2);
        Input.ActionRelease(commands.ActionName);
        await Frames(2);
        Check(tasks.TaskId == beforeCancel + 1 && tasks.Kind == P2TaskKind.Recall, "tap repeats last wheel order after cancellation");
        await Until(() => !tasks.Active);
        commands.VirtualCursor = cursor;
        var disco = GD.Load<PackedScene>("res://scenes/weapons/Weapon_Brawl_discoBall.tscn").Instantiate<WorldItemEntity>();
        disco.Name = "RenamedDrop";
        disco.Position = leftRoom.ToLocal(new Vector2(700, 350));
        leftRoom.AddChild(disco);
        GetViewport().CanvasTransform = new Transform2D(0, cursor - disco.GlobalPosition);
        await Frames(8);
        var discoMaterial = (ShaderMaterial)disco.GetNode<Sprite2D>(disco.HighlightSpritePath).Material;
        Check(discoMaterial.GetShaderParameter("outline_color").AsColor().IsEqualApprox(disco.HighlightOutlineColor),
            "transformed disco ball uses the pickup outline on hover");
        if (DisplayServer.GetName() != "headless") SavePreview("hover-disco");
        var lockedPoint = GetViewport().CanvasTransform.AffineInverse() * cursor;
        Input.ActionPress(commands.ActionName);
        await Frames(30);
        Check(discoMaterial.GetShaderParameter("outline_color").AsColor().IsEqualApprox(disco.DefaultOutlineColor),
            "opening wheel releases mouse outline");
        GetViewport().CanvasTransform = new Transform2D(0, cursor - lockedPoint + new Vector2(180, 60));
        commands.VirtualCursor = commands.Move.GetGlobalRect().GetCenter();
        await Frames(2);
        Input.ActionRelease(commands.ActionName);
        await Frames(2);
        Check(tasks.Kind == P2TaskKind.HoldPosition && tasks.OrderPosition.IsEqualApprox(lockedPoint)
            && !commands.Notice.GetGlobalRect().HasPoint(cursor),
            "explicit wheel order overrides hovered weapon and keeps press point across camera movement");
        GetViewport().CanvasTransform = oldCanvas;
        disco.QueueFree();
        await Choose(commands.Recall);
        await Until(() => !tasks.Active);
        // 本测试没有 BattleHUD。补上正常对局的快捷栏后，送到脚下的武器才有可用拾取槽位。
        var inventory = player.InventoryComponent!;
        if (inventory.QuickBar == null)
        {
            var deliveryBar = new Kuros.Systems.Inventory.InventoryContainer
                { Name = "DeliveryBar", SlotCount = inventory.GetUnlockedWeaponSlots() };
            world.AddChild(deliveryBar);
            inventory.SetQuickBar(deliveryBar);
            player.ConnectQuickBarSignals();
        }
        foreach (var scene in new[] { "Weapon_Slash_baguette", "Weapon_Throw_briefcase" })
        {
            var original = new Vector2(850, 250);
            var weapon = GD.Load<PackedScene>($"res://scenes/weapons/{scene}.tscn").Instantiate<Node2D>();
            weapon.Position = original;
            var twin = GD.Load<PackedScene>($"res://scenes/weapons/{scene}.tscn").Instantiate<Node2D>();
            twin.Position = original + new Vector2(150, 0);
            // 隔离投掷销毁特效的预热，避免测试退出时产生与搬运无关的落地效果。
            foreach (var rigid in new[] { weapon, twin }.OfType<RigidBodyWorldItemEntity>())
            {
                rigid.ItemDefinition = (Kuros.Items.ItemDefinition)rigid.ItemDefinition!.Duplicate();
                rigid.ItemDefinition.EffectEntries = new();
            }
            world.AddChild(weapon);
            world.AddChild(twin);
            await Frames(20);
            var cargo = (ICompanionCarryable)weapon;
            bool White(Node2D item)
            {
                var path = item is WorldItemEntity w ? w.HighlightSpritePath : ((RigidBodyWorldItemEntity)item).HighlightSpritePath;
                var material = (ShaderMaterial)item.GetNode<Sprite2D>(path).Material;
                return material.GetShaderParameter("outline_color").AsColor().IsEqualApprox(Colors.White);
            }
            Vector2 AimAt(Node2D item) => ((ICompanionCarryable)item).CommandArea!
                .GetChildren().OfType<CollisionShape2D>().First().GetGlobalTransformWithCanvas().Origin;
            commands.VirtualCursor = AimAt(twin);
            await Frames(3);
            Check(White(twin) && !White(weapon), scene + " mouse outlines only the selected copy");
            commands.VirtualCursor = AimAt(weapon);
            await Frames(3);
            Check(White(weapon) && !White(twin), scene + " hover transfers between instances");
            var id = weapon.GetInstanceId();
            Check(!tasks.Active && cargo.CanCompanionCarry && tasks.TryCommand(P2TaskKind.Carry, target: weapon), scene + " explicit target only");
            await Until(() => cargo.IsBeingCarried);
            Check(!White(weapon), scene + " carry clears outline before processing stops");
            Check(poses.CurrentState.Name == "Carry", "physical pickup starts carry");
            Check(PlayingOnPartner(p2, "carry"), "carry animation on outlined partner");
            var carrier = tasks.Carrier!;
            Check(!weapon.Visible && carrier.HeldVisual is { } held && held.IsVisibleInTree()
                && held.GetParent() == carrier.HeldVisualAnchor && held is Sprite2D,
                scene + " uses the bone-mounted visual without duplicating the pickup");
            commands.VirtualCursor = cursor;
            Check(weapon switch {
                WorldItemEntity w => !w.TryPickupByActor(player),
                RigidBodyWorldItemEntity r => !r.TryPickupByActor(player),
                _ => false
            }, "pickup is locked in transit");
            await Frames(3);
            var recalledAt = weapon.GlobalPosition;
            tasks.TryCommand(P2TaskKind.Recall);
            await Frames(3);
            Check(!cargo.IsBeingCarried && weapon.GlobalPosition.IsEqualApprox(recalledAt) && weapon.CanProcess(), "recall drops the carried item in place");
            Check(poses.CurrentState.Name != "Carry", "recall ends carry pose");
            Check(weapon.Visible && carrier.HeldVisual == null, "recall restores original visual");
            await Until(() => !tasks.Active);
            // 测试实例已有独立的物品资源，临时启用手持场景以覆盖两种挂载路径。
            if (weapon is RigidBodyWorldItemEntity animated) animated.ItemDefinition!.CompanionPreferIcon = false;
            Check(tasks.TryCommand(P2TaskKind.Carry, target: weapon), "retarget after recall");
            await Until(() => cargo.IsBeingCarried);
            if (weapon is RigidBodyWorldItemEntity restored)
            {
                Check(carrier.HeldVisual is AnimatedSprite2D, "animated hold scene attaches when enabled");
                restored.ItemDefinition!.CompanionPreferIcon = true;
            }
            await Frames(2);
            var overriddenAt = weapon.GlobalPosition;
            Check(tasks.TryCommand(P2TaskKind.MoveTo, p2.GlobalPosition + new Vector2(120, 0)), "new order overrides the pickup");
            await Frames(3);
            Check(!cargo.IsBeingCarried && weapon.GlobalPosition.IsEqualApprox(overriddenAt) && weapon.CanProcess(), "override drops the carried item in place");
            await Until(() => !tasks.Active);
            var canResume = tasks.TryCommand(P2TaskKind.Carry, target: weapon);
            if (!canResume) GD.Print($"[P2Probe] {scene} command={tasks.CanCommand} available={cargo.CanCompanionCarry} visible={weapon.IsVisibleInTree()} player={player.GlobalPosition} item={cargo.CarryPoint} yui={p2.GlobalPosition} active={tasks.Active}");
            Check(canResume, "pickup after override");
            await Until(() => cargo.IsBeingCarried);
            await Frames(2);
            var stunnedAt = weapon.GlobalPosition;
            p2.Stun(0.1f);
            await Frames(10);
            Check(!cargo.IsBeingCarried && weapon.GlobalPosition.IsEqualApprox(stunnedAt) && weapon.CanProcess(), "stun drops the carried item in place");
            Check(tasks.TryCommand(P2TaskKind.Carry, target: weapon), "delivery accepted");
            await Until(() => cargo.IsBeingCarried);
            int carryingGold = player.GetGold();
            SpawnCoin(p2.GlobalPosition);
            await Frames(22);
            Check(cargo.IsBeingCarried && player.GetGold() == carryingGold + 1, "passive pickup never interrupts carrying");
            if (DisplayServer.GetName() != "headless")
            {
                var prior = GetViewport().CanvasTransform;
                GetViewport().CanvasTransform = new Transform2D(0, cursor - p2.GlobalPosition);
                SavePreview("carry-" + scene);
                GetViewport().CanvasTransform = prior;
            }
            await Until(() => !tasks.Active);
            await Frames(2);
            Check(tasks.Stage == P2TaskStage.Completed && weapon.GetInstanceId() == id && weapon.CanProcess()
                && weapon.Visible && carrier.HeldVisual == null &&
                cargo.CarryPoint.DistanceTo(player.GlobalPosition) < 5 && twin.GlobalPosition.IsEqualApprox(original + new Vector2(150, 0)),
                "same object delivered and second instance untouched");
            commands.VirtualCursor = AimAt(weapon);
            await Frames(4);
            commands.VirtualCursor = AimAt(twin);
            await Frames(3);
            Check(White(weapon) && White(twin), scene + " player focus survives mouse leaving");
            weapon.QueueFree(); twin.QueueFree();
            await Frames(3);
            commands.VirtualCursor = cursor;
        }
        Check(tasks.TryCommand(P2TaskKind.HoldPosition, new Vector2(930, 0)), "standby accepted");
        await Until(() => tasks.Stage == P2TaskStage.Holding);
        int standbyGold = player.GetGold();
        var wall = new StaticBody2D { Position = p2.GlobalPosition + Vector2.Down * 60 };
        wall.AddChild(new CollisionShape2D { Shape = new RectangleShape2D { Size = new Vector2(100, 10) } });
        world.AddChild(wall);
        var blocked = SpawnCoin(p2.GlobalPosition + Vector2.Down * 120);
        var behindWall = blocked.GlobalPosition;
        await Frames(24);
        Check(blocked.GlobalPosition.IsEqualApprox(behindWall) && !blocked.IsCollected, "obstacles block companion attraction");
        wall.QueueFree();
        await Frames(24);
        Check(tasks.Stage == P2TaskStage.Holding && player.GetGold() == standbyGold + 1,
            "standby still attracts nearby coins");
        gold = player.GetGold();
        var freeCoin = PlaceCoin();
        await Frames(30);
        Check(!tasks.BlocksSupport && player.GetGold() == gold && !freeCoin.IsCollected,
            "standby permits support but does not fetch nearby coins");
        // 自主拾币有可能在归队完成的同一帧开始，直接在任务完成信号中读取状态。
        string? afterRecall = null;
        void RecordRecall(long id, P2TaskKind kind, P2TaskStage stage, string message)
        {
            if (kind == P2TaskKind.Recall && stage == P2TaskStage.Completed)
                afterRecall = provider.CaptureGameState().Companions.Single().Task;
        }
        tasks.TaskChanged += RecordRecall;
        Check(tasks.TryCommand(P2TaskKind.Recall) && p2.CurrentTask == "Recall" && !commands.Marker!.Visible,
            "recall interrupts standby and reports the return trip");
        await Until(() => afterRecall != null);
        tasks.TaskChanged -= RecordRecall;
        Check(p2.GlobalPosition.DistanceTo(player.GlobalPosition) <= p2.FollowRangeMax
            && afterRecall == "Idle",
            "recall ends near the player and clears the active task");
        await Until(() => player.GetGold() > gold);
        Check(player.GetGold() == gold + freeCoin.CoinAmount, "autonomous pickup resumes after recall");
        tasks.TryCommand(P2TaskKind.HoldPosition, new Vector2(930, 0));
        await Until(() => tasks.Stage == P2TaskStage.Holding);
        var interrupted = SpawnCoin(p2.GlobalPosition + Vector2.Down * 240);
        await Frames(13);
        Check(interrupted.GlobalPosition.DistanceTo(p2.GlobalPosition) < 240, "coin starts moving before collector unload");
        p2.GetChildren().OfType<P2CoinCollector>().Single().QueueFree();
        await Frames(3);
        var stopped = interrupted.GlobalPosition;
        await Frames(15);
        Check(interrupted.GlobalPosition.IsEqualApprox(stopped) && !interrupted.IsCollected && tasks.Active,
            "collector unload stops attraction without cancelling the order");
        interrupted.QueueFree();
        tasks.TryCommand(P2TaskKind.HoldPosition, Vector2.Zero);
        p2.SnapToPlayer();
        Check(!tasks.Active, "transfer clears orders");
        tasks.TryCommand(P2TaskKind.HoldPosition, Vector2.Zero);
        player.QueueFree();
        await Frames(3);
        Check(!tasks.Active && !tasks.CanCommand, "missing player clears orders");
        Check(exec.GetActiveShieldPoints() == 0 && exec.GetShieldRemainingSeconds() == 0,
            "companion panel can read shield state after player leaves");
        dialogue.CancelActiveHint();
        world.QueueFree();
        Kuros.Managers.BuildSelectionManager.Instance.ResetForNewRun();
        await Frames(15);
        // 让 Dialogic 的延迟退出和布局清理结束，避免测试进程先于跨场景资源退出。
        Kuros.Utils.DialogicUtils.CleanupPersistentState(this);
        await Frames(25);
        GetNodeOrNull("/root/DialogicBridge")?.Call("clear_dialogic_persistent_info");
    }

    private async Task CheckMarkerScenes()
    {
        var parent = new Node2D { Position = new(90, 110), Scale = new(0.4f, 1.2f), Rotation = 0.3f };
        AddChild(parent);
        var point = new Vector2(240, 320);
        var tint = new Color(0.5f, 1, 0.8f, 0.6f);
        var marker = new P2CommandMarker { Name = "RenamedTarget", Duration = 1, Modulate = tint };
        parent.AddChild(marker);
        marker.Pulse(point);
        Check(marker.Visible && marker.GetChildCount() == 0 && marker.Modulate == tint,
            "unassigned marker uses arrows with immediate appearance");
        marker._Process(0.89);
        Check(Mathf.IsEqualApprox(marker.Modulate.A, tint.A * 0.5f), "default fade covers the last 22 percent");

        using var scene = new PackedScene();
        var art = new Polygon2D { Position = new(100, -80), Color = Colors.Gold,
            Polygon = new Vector2[] { new(-20, -15), new(20, -15), new(0, 15) } };
        Check(scene.Pack(art) == Error.Ok, "custom marker scene packed");
        art.Free();
        marker.IndicatorScene = scene;
        marker.FadeInRatio = marker.FadeOutRatio = 0.25f;
        marker.Pulse(point);
        var first = marker.GetChild<Polygon2D>(0);
        Check(first.GlobalPosition.IsEqualApprox(point) && first.Color == Colors.Gold && marker.Modulate.A == 0,
            "custom scene aligns to world target and starts transparent");
        marker._Process(0.125);
        Check(Mathf.IsEqualApprox(marker.Modulate.A, tint.A / 2), "custom scene inherits fade-in");
        marker._Process(0.375);
        Check(marker.Modulate == tint, "fade preserves original tint");
        marker.Pulse(-point);
        Check(first.IsQueuedForDeletion() && !first.Visible, "replacement hides old instance immediately");
        await Frames(2);
        var second = marker.GetChild<Polygon2D>(0);
        Check(marker.GetChildCount() == 1 && second.GlobalPosition.IsEqualApprox(-point),
            "replacement has a single fresh visual at the new point");
        marker.Clear();
        Check(!marker.Visible && marker.Modulate == tint && second.IsQueuedForDeletion(),
            "interruption clears external scene and restores modulation");
        await Frames(2);
        marker.Pulse(point);
        marker.GetChild(0).QueueFree();
        await Frames(3);
        Check(!marker.Visible, "self-finishing effects do not flash fallback arrows");
        using var invalid = new PackedScene();
        marker.IndicatorScene = invalid;
        marker.Pulse(point);
        Check(marker.Visible && marker.GetChildCount() == 0, "empty scene falls back to arrows");
        marker._Process(1.1);
        Check(!marker.Visible && !marker.IsProcessing(), "marker stops when its lifetime expires");
        marker.IndicatorScene = scene;
        marker.Pulse(point);
        var last = marker.GetChild(0);
        parent.QueueFree();
        await Frames(2);
        Check(!IsInstanceValid(last), "unloading the parent releases the marker scene");
    }
}
