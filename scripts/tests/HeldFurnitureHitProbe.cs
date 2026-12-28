using System;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using Kuros.Actors.Enemies.Attacks;
using Kuros.Actors.Heroes;
using Kuros.Actors.Heroes.States;
using Kuros.Builds.Throw;
using Kuros.Controllers;
using Kuros.Core;
using Kuros.Core.Effects;
using Kuros.Environments;
using Kuros.Fx;
using Kuros.Items;
using Kuros.Items.World;
using Kuros.Systems;
using Kuros.Systems.Inventory;

public partial class HeldFurnitureHitProbe : Node2D
{
    private MainCharacter _player = null!;
    private PlayerInventoryComponent _inventory = null!;
    private int _checks;
    private bool _isolated;
    private static ItemDefinition Heavy => GD.Load<ItemDefinition>("res://resources/items/Furniture_B_CounterA.tres");

    public override void _EnterTree()
    {
        _isolated = new[] { "APPDATA", "LOCALAPPDATA" }.All(key => OS.GetEnvironment(key).Replace('\\', '/')
            .Contains("/.godot/held-hit-check/", StringComparison.OrdinalIgnoreCase));
        if (!_isolated) return;
        foreach (var node in GetTree().Root.GetChildren())
        {
            if (node is EnemyStageWarmer enemies) enemies.EnemySceneDirs = new();
            if (node is ParticleEffectWarmer particles) particles.ScenesToWarm = new();
        }
    }

    public override async void _Ready()
    {
        try
        {
            if (!_isolated) throw new InvalidOperationException("Run via RunHeldFurnitureHitChecks.ps1");
            var world = GetNode<Node2D>("World");
            _player = GD.Load<PackedScene>("res://scenes/actors/characters/main_character.tscn").Instantiate<MainCharacter>();
            _player.Position = world.ToLocal(new Vector2(960, 680));
            world.AddChild(_player);
            var bar = new InventoryContainer { Name = "ProbeBar", SlotCount = 3 };
            world.AddChild(bar);
            _inventory = _player.InventoryComponent!;
            _inventory.SetQuickBar(bar);
            _player.ConnectQuickBarSignals();
            _player.TrySwitchQuickBarSlot(0);
            await Frames(6);
            await CheckPrinterRoll();
            await CheckProtection();
            await CheckPickupAndHit();
            await CheckInterruptions();
            await CheckRecovery();
            await CheckCards();
            await CheckLandingEdges();
            await CheckLethalHit();
            GD.Print($"[HeldHit] COMPLETE {_checks} checks");
            GetTree().Quit();
        }
        catch (Exception error) { GD.PushError("[HeldHit] FAIL " + error); GetTree().Quit(1); }
    }

    private void Check(bool ok, string message)
    {
        if (!ok) throw new InvalidOperationException(message);
        _checks++;
        GD.Print("[HeldHit] PASS " + message);
    }

    private async Task Frames(int count)
    {
        for (int i = 0; i < count; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
    }

    private void Capture(string name)
    {
        if (DisplayServer.GetName() == "headless") return;
        using var image = GetViewport().GetTexture().GetImage();
        string path = System.IO.Path.Combine(OS.GetEnvironment("APPDATA"), "..", name + ".png");
        Check(image.SavePng(path) == Error.Ok, "captured " + name);
    }

    private RigidBodyWorldItemEntity[] Items() => GetTree().GetNodesInGroup(WorldItemSpawner.StageWorldItemsGroup)
        .OfType<RigidBodyWorldItemEntity>().Where(item => !item.IsQueuedForDeletion()).ToArray();

    private T Card<T>(string id) where T : ActorEffect
    {
        var card = GD.Load<BuildEffectDefinition>($"res://resources/builds/BuildThrow_{id}.tres");
        var effect = (T)card.EffectEntries.Single().InstantiateEffect()!;
        _player.ApplyEffect(effect);
        return effect;
    }

    private void Hit()
    {
        _player.ClearHitInvincibility();
        Check(_player.TakeDamage(5, bypassMergeWindow: true) && _player.StateMachine.CurrentState is PlayerHitState,
            "accepted damage enters Hit");
    }

    private async Task CheckProtection()
    {
        var effect = Card<ThrowProcessLockEffect>("B_005");
        await Frames(2);
        int hp = _player.CurrentHealth;
        _inventory.AddItemSmart(Heavy, 1, _player);
        var held = _inventory.FurnitureSlotStack;
        _player.TakeDamage(20, bypassMergeWindow: true);
        Check(held != null && held == _inventory.FurnitureSlotStack && hp - _player.CurrentHealth == 17
            && _player.StateMachine.CurrentState is not PlayerHitState && !_player.HasPendingHitKnockback,
            "process lock protects the pickup frame and reduces 20 to 17");
        await Frames(3);
        effect.Refresh();
        _player.TakeDamage(20, bypassMergeWindow: true);
        Check(held == _inventory.FurnitureSlotStack && hp - _player.CurrentHealth == 31
            && _player.StateMachine.CurrentState is PlayerIdleHoldingState, "tier two reduces 20 to 14 and keeps holding");
        _inventory.ClearFurnitureSlot(_player);
        Check(!_player.IgnoreHitStateOnDamage && Mathf.IsEqualApprox(_player.IncomingDamageMultiplier, 1f),
            "process lock ends on release");
        _player.EffectController.RemoveEffect(effect);
        await Frames(4);
    }

    private GameActor Target(Vector2 point)
    {
        var target = new GameActor { Position = point, MaxHealth = 500, DamageMergeWindow = 0, CollisionLayer = 0, CollisionMask = 0 };
        target.AddToGroup("enemies");
        var area = new Area2D { Name = "HitArea", CollisionLayer = 1, CollisionMask = 0 };
        area.AddChild(new CollisionShape2D { Shape = new CircleShape2D { Radius = 8 } });
        target.AddChild(area);
        AddChild(target);
        return target;
    }

    private async Task CheckPickupAndHit()
    {
        float speed = _player.Speed;
        var counter = WorldItemSpawner.ResolveScene(Heavy)!.Instantiate<RigidBodyWorldItemEntity>();
        counter.Position = _player.GlobalPosition + Vector2.Right * 650;
        AddChild(counter);
        await Frames(5);
        Input.ActionPress("take_up");
        await Frames(2);
        Input.ActionRelease("take_up");
        await Frames(25);
        Check(_inventory.FurnitureSlotStack?.Item == Heavy && _player.StateMachine.CurrentState is PlayerIdleHoldingState
            && Mathf.IsEqualApprox(_player.Speed, speed * .3f), "picked up tier-3 counter via input with 70% slow");
        var origin = _player.GlobalPosition;
        var left = Target(origin + Vector2.Left * 45);
        var right = Target(origin + Vector2.Right * 45);
        var far = Target(origin + Vector2.Right * 900);
        var leaving = Target(origin + Vector2.Left * 80);
        var entering = Target(origin + Vector2.Left * 900);
        var duringBounce = Target(origin + Vector2.Right * 900);
        await Frames(4);
        int hp = _player.CurrentHealth;
        Capture("00-held");
        Hit();
        Check(!_inventory.HasFurnitureItem && Mathf.IsEqualApprox(_player.Speed, speed),
            "same Hit releases furniture and removes carry slow");
        Check(left.CurrentHealth == 500 && right.CurrentHealth == 500 && leaving.CurrentHealth == 500
            && !left.TryConsumeKnockbackRequest(out _, out _, out _, .2f) && _player.CurrentHealth == hp - 5,
            "release does not damage or push nearby enemies");
        var item = Items().Single();
        var body = item.GetNode<RigidBody2D>(item.RigidBodyPath);
        var hitbox = item.GetNode<Area2D>(item.HitboxAreaPath);
        var shadow = item.GetNode<Node2D>(item.ShadowPath);
        bool AtHitPoint() => hitbox.GlobalPosition.IsEqualApprox(origin) && shadow.GlobalPosition.IsEqualApprox(origin);
        bool projected = AtHitPoint();
        Check(body.GlobalPosition.Y < origin.Y && !item.IsPickupAvailable, "released above the floor");
        _player.ApplyKnockbackDisplacement(Vector2.Left, 120, .2f);
        bool grounded = false, bounced = false, vertical = true;
        for (int frame = 1; frame <= 48; frame++)
        {
            await Frames(1);
            if (frame is 1 or 9 or 15 or 20 or 21 or 22 or 25 or 30 or 36) Capture($"drop-{frame:D2}");
            if (!IsInstanceValid(item)) continue;
            float height = origin.Y - body.GlobalPosition.Y;
            vertical &= Mathf.IsEqualApprox(body.GlobalPosition.X, origin.X);
            projected &= AtHitPoint();
            if (frame == 4)
            {
                leaving.GlobalPosition = origin + Vector2.Left * 900;
                entering.GlobalPosition = origin + Vector2.Left * 80;
            }
            if (!grounded && height > .01f)
            {
                if (left.CurrentHealth != 500 || right.CurrentHealth != 500 || entering.CurrentHealth != 500
                    || left.TryConsumeKnockbackRequest(out _, out _, out _, .2f))
                    throw new InvalidOperationException($"hit above the floor at frame {frame}, height {height}");
            }
            else if (!grounded)
            {
                grounded = true;
                Check(left.CurrentHealth == 400 && right.CurrentHealth == 400 && entering.CurrentHealth == 400
                    && leaving.CurrentHealth == 500 && far.CurrentHealth == 500 && _player.CurrentHealth == hp - 5,
                    $"first ground contact at frame {frame} hits only enemies currently in range");
                foreach (var target in new[] { left, right })
                    Check(target.TryConsumeKnockbackRequest(out var direction, out float distance, out _, .2f)
                        && direction == (target == left ? Vector2.Left : Vector2.Right) && Mathf.IsEqualApprox(distance, 300),
                        "tier-3 outward knockback on landing");
                duringBounce.GlobalPosition = origin + Vector2.Right * 80;
            }
            else if (height > .01f) bounced = true;
            GD.Print($"[DropFrame] {frame} height={height:F1} x={body.GlobalPosition.X:F1} playerX={_player.GlobalPosition.X:F1} " +
                $"ground={origin.Y:F1} hitbox={hitbox.GlobalPosition.Y:F1} shadow={shadow.GlobalPosition.Y:F1} hp={left.CurrentHealth}");
        }
        Check(grounded && bounced && vertical && _player.GlobalPosition.X < origin.X,
            "vertical drop and rebound stay at the hit point during knockback");
        Check(projected, "attack area and shadow stay at the original ground point from release through rebound and break");
        Check(Items().Length == 0 && left.CurrentHealth == 400 && right.CurrentHealth == 400 && far.CurrentHealth == 500
            && entering.CurrentHealth == 400 && leaving.CurrentHealth == 500 && duringBounce.CurrentHealth == 500
            && _player.StateMachine.CurrentState is PlayerIdleState, "no repeated damage or return to holding");
        foreach (var target in new[] { left, right, far, leaving, entering, duringBounce }) target.QueueFree();
        await Frames(3);
    }

    private sealed class BoundItem : IBoundFurniture
    {
        public bool TryPlace(GameActor player, Vector2 point) => throw new InvalidOperationException("placed bound companion");
        public bool TryLaunch(GameActor player, RigidBodyWorldItemEntity entity, Vector2 impulse) =>
            throw new InvalidOperationException("launched bound companion");
        public ThrowableModifiers FilterModifiers(ThrowableModifiers modifiers) => modifiers;
    }

    private async Task CheckInterruptions()
    {
        var state = _player.StateMachine;
        var interaction = _player.GetChildren().OfType<PlayerItemInteractionComponent>().Single();
        var bar = _inventory.QuickBar!;
        var weapon = new InventoryItemStack(GD.Load<ItemDefinition>("res://resources/items/Weapon_Throw_MetalSpike.tres"), 1);
        bar.SetStack(1, weapon);
        _player.TrySwitchQuickBarSlot(1);
        await Frames(3);
        Check(state.CurrentState is PlayerIdleHoldingState, "holding a throw weapon");
        Hit();
        await Frames(26);
        Check(state.CurrentState is PlayerIdleHoldingState && _inventory.GetSelectedQuickBarStack() == weapon
            && !weapon.IsThrowOnCooldown && Items().Length == 0, "throw weapon retained without a launch or cooldown");

        var charge = Card<ThrowChargeEffect>("B_004");
        _inventory.AddItemSmart(Heavy, 1, _player);
        var target = Target(_player.GlobalPosition + Vector2.Right * 60);
        Input.ActionPress("move_right");
        await Frames(4);
        Check(state.CurrentState is PlayerRunHoldingState, "running with furniture over a selected weapon");
        Input.ActionRelease("move_right");
        Input.ActionPress("attack");
        await Frames(32);
        Check(state.CurrentState is PlayerThrowState && charge.Charging && charge.ChargeSeconds > .3f,
            "charge in progress past ordinary warmup");
        Hit();
        Input.ActionRelease("attack");
        Check(!charge.Charging && charge.ChargeSeconds == 0f && target.CurrentHealth == 500
            && interaction.PendingThrowFrame == -1 && interaction.HoldingAttachment?.ThrowInProgress == false,
            "interruption cancels charge without an early hit");
        Hit();
        Check(Items().Length == 1 && target.CurrentHealth == 500, "Hit reentry cannot release the item twice");
        await Frames(45);
        Check(target.CurrentHealth == 400, "interrupted charge deals base damage once on landing");
        Check(_inventory.GetSelectedQuickBarStack() == weapon && !weapon.IsThrowOnCooldown && Items().Length == 0,
            "interrupted throw never launches the underlying weapon");
        target.QueueFree();
        _player.EffectController.RemoveEffect(charge);
        _player.TrySwitchQuickBarSlot(0);
        bar.SetStack(1, null);
        await Frames(3);

        var bound = new InventoryItemStack(GD.Load<ItemDefinition>("res://resources/items/Furniture_Yui.tres"), 1)
            { Binding = new BoundItem() };
        Check(_inventory.TryHoldBoundFurniture(bound, _player), "held a bound companion stack");
        await Frames(3);
        Hit();
        await Frames(26);
        Check(_inventory.FurnitureSlotStack == bound && Items().Length == 0, "bound companion stays in the original slot");
        _inventory.ClearFurnitureSlot(_player);
        await Frames(3);

        var chair = GD.Load<ItemDefinition>("res://resources/items/Furniture_B_ChairA.tres");
        _inventory.AddItemSmart(chair, 1, _player);
        await Frames(3);
        var held = _inventory.FurnitureSlotStack;
        _player.StartHitInvincibility(.2f);
        Check(!_player.TakeDamage(5) && held == _inventory.FurnitureSlotStack, "invincibility keeps the item");
        _player.ClearHitInvincibility();
        var shield = ChargeShieldController.GetOrCreate(_player);
        shield.Apply(this, 1, null, null, .2f, Colors.White, 0, 0);
        Check(!_player.TakeDamage(5) && held == _inventory.FurnitureSlotStack, "full block keeps the item");
        shield.ClearIfOwned(this);
        _player.SuppressSmallDamageHit = true;
        _player.SmallDamageHitThresholdRatio = .1f;
        Check(_player.TakeDamage(1, bypassMergeWindow: true) && held == _inventory.FurnitureSlotStack &&
            state.CurrentState is PlayerIdleHoldingState, "damage without Hit keeps the item");
        _player.SuppressSmallDamageHit = false;

        // 从物理区域信号进入受击，覆盖 Godot 正在分发重叠通知的时刻。
        var attack = new Area2D { Position = _player.GlobalPosition, CollisionLayer = 0, CollisionMask = _player.CollisionLayer };
        attack.AddChild(new CollisionShape2D { Shape = new CircleShape2D { Radius = 180 } });
        var nearby = Target(_player.GlobalPosition + Vector2.Left * 35);
        ulong contactFrame = 0, responseFrame = 0;
        nearby.DamageTaken += _ => responseFrame = Engine.GetProcessFrames();
        bool triggered = false;
        attack.BodyEntered += body =>
        {
            if (body != _player) return;
            contactFrame = Engine.GetProcessFrames();
            _player.TakeDamage(5, bypassMergeWindow: true);
            triggered = !_inventory.HasFurnitureItem;
        };
        AddChild(attack);
        await Frames(4);
        Check(triggered && state.CurrentState is PlayerHitState && !_inventory.HasFurnitureItem && Items().Length == 1,
            "physics callback releases once");
        Check(responseFrame == 0 && nearby.CurrentHealth == 500, "physics contact does not trigger damage mid-air");
        attack.QueueFree();
        Items().Single().BounceAfterStop = false;
        await Frames(40);
        Check(responseFrame > contactFrame && nearby.CurrentHealth == 480 && Items().Length == 0,
            "a chair with bounce disabled still lands one 20-damage hit");
        _inventory.AddItemSmart(chair, 1, _player);
        await Frames(3);
        Hit();
        await Frames(3);
        WorldItemSpawner.ClearStageWorldItems(this);
        await Frames(25);
        Check(Items().Length == 0 && state.CurrentState is PlayerIdleState && nearby.CurrentHealth == 480,
            "unload during fall cancels the pending landing hit");
        nearby.QueueFree();
    }

    private async Task CheckRecovery()
    {
        var state = _player.StateMachine;
        var recall = Card<ThrowRecallEffect>("B_006");
        _inventory.AddItemSmart(Heavy, 1, _player);
        await Frames(3);
        Input.ActionPress("attack");
        await Frames(3);
        Input.ActionRelease("attack");
        Check(state.CurrentState is PlayerThrowState && _inventory.HasFurnitureItem, "ordinary throw before release");
        Hit();
        await Frames(45);
        var kept = Items().Single();
        var reference = WorldItemSpawner.ResolveScene(Heavy)!.Instantiate<RigidBodyWorldItemEntity>();
        var baseArea = reference.GetNode<Area2D>(reference.HitboxAreaPath).Transform;
        var baseShadow = reference.GetNode<Node2D>(reference.ShadowPath).Transform;
        reference.Free();
        Check(kept.GetNode<Area2D>(kept.HitboxAreaPath).Transform.IsEqualApprox(baseArea)
            && kept.GetNode<Node2D>(kept.ShadowPath).Transform.IsEqualApprox(baseShadow),
            "recalled counter restores its configured attack area and shadow at rest");
        var atRest = _player.GlobalPosition;
        Input.ActionPress("move_right");
        await Frames(8);
        Input.ActionRelease("move_right");
        Check(kept.IsPickupAvailable && _player.GlobalPosition.X > atRest.X,
            "recalled counter does not trap its owner");
        kept.QueueFree();
        _player.EffectController.RemoveEffect(recall);
        await Frames(4);

        var guard = GD.Load<PackedScene>("res://scenes/actors/characters/Enemy_Normal_guard3.tscn").Instantiate<SampleEnemy>();
        guard.MaxHealth = 500;
        guard.Position = _player.GlobalPosition + Vector2.Right * 150;
        foreach (var ai in guard.FindChildren("*", "", true, false).OfType<EnemyAttackController>())
            ai.PlayerDetectionAreaPath = new NodePath();
        AddChild(guard);
        _inventory.AddItemSmart(Heavy, 1, _player);
        Input.ActionPress("move_left");
        await Frames(4);
        Input.ActionRelease("move_left");
        Check(state.CurrentState is PlayerRunHoldingState, "contact during moving hold");
        var before = guard.GlobalPosition;
        _player.ClearHitInvincibility();
        _player.TakeDamage(5, guard.GlobalPosition, guard, bypassMergeWindow: true);
        Check(guard.CurrentHealth == 500 && !_inventory.HasFurnitureItem, "release does not hit the real guard early");
        await Frames(10);
        Check(state.CurrentState is PlayerHitState { CurrentPhase: PlayerHitState.HitPhase.Recover }
            && guard.CurrentHealth == 500, "the guard is unharmed while the counter is airborne");
        Input.ActionPress("dash");
        await Frames(3);
        Input.ActionRelease("dash");
        Check(state.CurrentState is PlayerDashState, "can dash in normal recovery window");
        await Frames(24);
        Check(guard.CurrentHealth == 400 && guard.GlobalPosition.X > before.X, "landing hits and pushes the guard after the player dashes");
        guard.QueueFree();
        await Frames(36);
    }

    private async Task CheckLandingEdges()
    {
        _player.RestoreHealth(_player.MaxHealth);
        var printer = GD.Load<ItemDefinition>("res://resources/items/Furniture_D_PrinterMachineA.tres");
        _inventory.AddItemSmart(printer, 1, _player);
        var target = Target(_player.GlobalPosition + Vector2.Right * 35);
        await Frames(4);
        Hit();
        var spawner = Items().Single().GetChildren().OfType<EnemyDelayedSpawner>().Single();
        spawner.SpawnChance = 100f;
        await Frames(45);
        Check(target.CurrentHealth == 440 && Items().Length == 0,
            "a transforming printer completes the landing hit before it breaks");
        target.QueueFree();

        _inventory.AddItemSmart(Heavy, 1, _player);
        await Frames(4);
        var origin = _player.GlobalPosition;
        var overPit = Target(origin);
        Hit();
        var dropped = Items().Single();
        bool fell = false;
        dropped.GetChildren().OfType<GroundObjectController>().Single().FallStarted += () => fell = true;
        _player.GlobalPosition = origin + Vector2.Left * 450;
        var pit = new FallRegion { Position = origin };
        var zone = new FallHazardArea();
        zone.AddChild(new CollisionShape2D { Shape = new RectangleShape2D { Size = Vector2.One * 400 } });
        pit.AddChild(zone);
        AddChild(pit);
        await Frames(45);
        Check(fell && overPit.CurrentHealth == 500, "falling into a pit skips the landing hit");
        pit.QueueFree();
        overPit.QueueFree();
        await Frames(3);
    }

    private async Task CheckLethalHit()
    {
        var card = GD.Load<BuildEffectDefinition>("res://resources/builds/BuildNormal_A_005.tres");
        _player.ApplyEffect(card.EffectEntries.Single().InstantiateEffect()!);
        _player.RestoreHealth(5);
        _inventory.AddItemSmart(Heavy, 1, _player);
        var target = Target(_player.GlobalPosition + Vector2.Right * 40);
        await Frames(4);
        Hit();
        await Frames(3);
        Check(target.CurrentHealth == 500 && _player.IsDeadOrDying, "lethal hit still waits for landing");
        await Frames(33);
        Check(target.CurrentHealth == 400 && _player.IsDeadOrDying && _player.CurrentHealth == 0,
            "lethal hit releases once without recovery canceling death");
    }
}
