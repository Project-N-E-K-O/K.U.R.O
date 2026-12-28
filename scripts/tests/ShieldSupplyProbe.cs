using Godot;
using Kuros.Actors.Enemies;
using Kuros.Actors.Enemies.Attacks;
using Kuros.Actors.Heroes;
using Kuros.Builds.BuildCore;
using Kuros.Core;
using Kuros.Core.Interactions;
using Kuros.Environments;
using Kuros.Fx;
using Kuros.Items.World;
using Kuros.Managers;
using Kuros.Scenes;
using Kuros.Systems;
using Kuros.Systems.Inventory;
using System;
using System.Linq;
using System.Threading.Tasks;

/// <summary>用 RunShieldSupplyChecks.ps1 运行，在隔离的存档目录中测试 F_c1 出货和回收。</summary>
public partial class ShieldSupplyProbe : Node2D
{
    private async Task Frames(int count)
    {
        for (int i = 0; i < count; ++i) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
    }

    private static void Check(bool ok, string message)
    {
        if (!ok) throw new InvalidOperationException(message);
        GD.Print("[ShieldSupply] PASS " + message);
    }

    private async Task WaitFor(Func<bool> condition, int frames, string message)
    {
        while (!condition() && frames-- > 0) await Frames(1);
        Check(condition(), message);
    }

    private async Task Capture(string name)
    {
        if (DisplayServer.GetName() == "headless") return;
        await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        using var image = GetViewport().GetTexture().GetImage();
        Check(image.SavePng("user://" + name + ".png") == Error.Ok, "capture " + name);
    }

    public override async void _Ready()
    {
        try
        {
            if (new[] { "APPDATA", "LOCALAPPDATA" }.Any(key => !OS.GetEnvironment(key).Replace('\\', '/')
                .Contains("/KuroShieldSupplyChecks/", StringComparison.OrdinalIgnoreCase)))
                throw new InvalidOperationException("Run via RunShieldSupplyChecks.ps1");
            await Run();
            GD.Print("[ShieldSupply] COMPLETE");
            GetTree().Quit();
        }
        catch (Exception error) { GD.PushError("[ShieldSupply] FAIL " + error); GetTree().Quit(1); }
    }

    private async Task Run()
    {
        var world = GetNode<Node2D>("World");
        var room = GD.Load<PackedScene>("res://scenes/levels/F_c1.tscn").Instantiate<Node2D>();
        room.Name = "DifferentWing";
        room.Position = new(317, -205);
        world.AddChild(room);
        var footprint = room.GetNode<CollisionShape2D>("AreaSize/CollisionShape2D");
        var bounds = footprint.GlobalTransform * footprint.Shape.GetRect();
        RoomScope2D.Attach(room, bounds, horizontalOnly: true);
        var ports = room.FindChildren("*", "", true, false).OfType<TransBeltMachine>().ToArray();
        Check(ports.Length == 1 && ports[0].FurniturePool.Count == 1, "one machine with a single furniture definition");
        var port = ports[0];
        var source = port.SpawnPoint!.GlobalPosition;
        var belt = room.FindChildren("*", "", true, false).OfType<TransBelt>().Single();
        // 机器出货时校验出生位置。下一物理帧开始，货物就由场地上的传送带输送。
        int deliveries = 0;
        RigidBodyWorldItemEntity? issued = null;
        Vector2 issuedAt = default;
        void RecordDelivery(RigidBodyWorldItemEntity item)
        {
            ++deliveries;
            issued = item;
            issuedAt = item.PlatformGroundPosition;
        }
        port.FurnitureDispensed += RecordDelivery;
        var camera = new Camera2D { Position = source + new Vector2(350, -300), Zoom = Vector2.One * .56f };
        world.AddChild(camera);
        camera.MakeCurrent();
        port.IntervalSeconds = .15; // 比一次投掷短，能检出持有或在途时的重复出货。
        var definition = port.FurniturePool[0];
        var player = GD.Load<PackedScene>("res://scenes/actors/characters/main_character.tscn").Instantiate<MainCharacter>();
        player.Position = source + Vector2.Left * 320;
        world.AddChild(player);
        var bar = new InventoryContainer { SlotCount = 3 };
        world.AddChild(bar);
        var inventory = player.InventoryComponent!;
        inventory.SetQuickBar(bar);
        player.ConnectQuickBarSignals();
        player.TrySwitchQuickBarSlot(0);
        RigidBodyWorldItemEntity[] Items() => GetTree().GetNodesInGroup(WorldItemSpawner.StageWorldItemsGroup)
            .OfType<RigidBodyWorldItemEntity>().Where(x => x.ItemDefinition == definition && !x.IsQueuedForDeletion()).ToArray();
        bool Delivered(int count) => deliveries == count && Items() is [var item] && item == issued
            && issuedAt.IsEqualApprox(source);
        await WaitFor(() => Delivered(1), 25, "dispensed exactly one at the actual outlet");
        var shield = Items().Single();
        var area = belt.BeltArea!;
        Check(WorldActionInteractable.ContainsPoint(area, source), "the belt covers the outlet");
        var previous = shield.PlatformGroundPosition;
        int steps = 0;
        while (WorldActionInteractable.ContainsPoint(area, previous) && steps++ < 90)
        {
            await Frames(1);
            var next = shield.PlatformGroundPosition;
            if (belt.Motion.IsZeroApprox() || !next.IsEqualApprox(previous + belt.Motion))
                throw new InvalidOperationException($"conveyor step {steps}: {previous} -> {next}, expected motion {belt.Motion}");
            previous = next;
        }
        var resting = previous;
        player.GlobalPosition = resting + Vector2.Left * 320;
        await Frames(4);
        Check(steps > 0 && !WorldActionInteractable.ContainsPoint(area, resting) && Delivered(1)
            && shield.PlatformGroundPosition.IsEqualApprox(resting), $"single shield transported to belt end in {steps} frames");
        Check(shield.Name == "FurnitureShield" && definition.ThrowTier == 1 && !shield.Destructible
            && shield.BounceAfterStop && shield.CanRidePlatform, "Lv1 FurnitureShield ready at the belt end");
        await Capture("shield-outlet");
        var collision = new KinematicCollision2D();
        Check(player.TestMove(player.GlobalTransform, Vector2.Right * 320, collision)
            && collision.GetCollider() == shield.PlatformCollisionBody, "a grounded shield blocks the player");
        var core = new ThrowCoreEffect { CopyNearbyFurnitureRange = 1 };
        core.ResolveSpawnScene(out bool isCopy);
        core.Free();
        Check(RigidBodyWorldItemEntity.CurrentHighlightedEntity == shield && !isCopy, "A_007 cannot copy the highlighted shield");
        var initialHealth = player.CurrentHealth;
        var gun = GD.Load<PackedScene>("res://scenes/actors/characters/Enemy_F1_rogueAI_MachineGun.tscn")
            .Instantiate<EnemyF1RogueAITurret>();
        gun.ProcessMode = ProcessModeEnum.Disabled;
        gun.Visible = false;
        gun.Position = resting + Vector2.Right * 500;
        world.AddChild(gun);
        EnergyBullet Fire()
        {
            var shot = GD.Load<PackedScene>("res://resources/effects/EnergyBullet.tscn").Instantiate<EnergyBullet>();
            shot.Position = resting + Vector2.Right * 440;
            shot.FacingRight = false;
            shot.DragFactor = shot.AimJitterPixels = 0;
            shot.Attacker = gun;
            shot.AttackContext = AttackContext.Capture(gun) ?? throw new InvalidOperationException("missing MG attack context");
            world.AddChild(shot);
            return shot;
        }
        var face = shield.GetNode<Sprite2D>(shield.HitFlashSpritePath);
        var material = face.Material;
        var hp = shield.CurrentHP;
        bool Flashing() => face.Material is ShaderMaterial flash && flash != material &&
            flash.GetShaderParameter("get_hit").AsBool() && flash.GetShaderParameter("hit_effect").AsSingle() > 0
            && flash.GetShaderParameter("flash_color").AsColor() == Colors.White;
        var bullet = Fire();
        await WaitFor(Flashing, 35, "MG impact flashes white on the shield");
        await Capture("shield-hit");
        await WaitFor(() => face.Material == material, 18, "shield material restored after impact");
        await Frames(35);
        Check(!IsInstanceValid(bullet) && player.CurrentHealth == initialHealth && IsInstanceValid(shield)
            && shield.CurrentHP == hp && shield.CanRidePlatform && Delivered(1),
            "a real energy bullet stops against the intact shield before reaching the player");
        player.FlipFacing(true);
        await Frames(3);
        player.PerformAttackCheck();
        await WaitFor(Flashing, 3, "player attack also flashes white on the shield");
        await WaitFor(() => face.Material == material && shield.CurrentHP == hp, 18,
            "shield recovers from the player attack without losing health");
        Input.ActionPress("take_up");
        await Frames(2);
        Input.ActionRelease("take_up");
        await Frames(38);
        Check(inventory.FurnitureSlotStack?.Item == definition && Items().Length == 0, "pickup input and no refill while held");
        Check(!player.TestMove(player.GlobalTransform, Vector2.Right * 320), "holding the shield removes its obstacle");
        Check(InventoryTransitData.CaptureFrom(inventory).FurnitureSlot == null, "no held shield in scene transit");
        var stale = new InventoryItemStack(inventory.FurnitureSlotStack!);
        Check(WorldItemSpawner.SpawnFromStack(player, stale, source) == null, "cannot clone a held shield");
        await Capture("shield-held");
        var interaction = player.GetNode<PlayerItemInteractionComponent>("ItemInteraction");
        player.FlipFacing(true);
        Check(interaction.TryPlaceHeldItem(), "place the shield");
        await Frames(22);
        shield = Items().Single();
        Check(shield.CanRidePlatform && shield.TryPickupByActor(player), "placed furniture is reusable");
        await Frames(4);
        var platform = room.FindChildren("*", "", true, false).OfType<FallMovingPlatform>().OrderBy(p => p.GlobalPosition.X).First();
        var support = platform.SupportArea!.GetNode<CollisionShape2D>("CollisionShape2D");
        var start = support.GlobalPosition;
        await Frames(1);
        var step = support.GlobalPosition - start;
        var aim = support.GlobalPosition + step * (float)(definition.GetEffectiveThrowDuration() * Engine.PhysicsTicksPerSecond);
        player.GlobalPosition = aim - Vector2.Right * (definition.GetEffectiveThrowDistance() + 300);
        await Frames(2);
        Check(interaction.TryTriggerThrowAfterAnimation(), "release a real throw");
        await Frames(13);
        shield = Items().Single();
        Check(!shield.CanRidePlatform && !inventory.HasFurnitureItem && shield.PlatformCollisionBody == null, "no duplicate or cover during flight");
        Check(WorldItemSpawner.SpawnFromStack(player, stale, source) == null, "cannot clone a flying shield");
        await WaitFor(() => shield.InThrowBounce && WorldActionInteractable.ContainsPoint(platform.SupportArea, shield.PlatformGroundPosition),
            18, "actual bounce after reaching the first platform");
        var ground = shield.PlatformGroundPosition;
        bool lifted = false, solid = false;
        camera.GlobalPosition = platform.GlobalPosition + new Vector2(-350, -180);
        for (int i = 0; i < 60 && shield.InThrowBounce; ++i)
        {
            lifted |= shield.PlatformGroundPosition.Y < ground.Y - 1;
            solid |= shield.CanRidePlatform || shield.PlatformCollisionBody != null;
            if (i == 4) await Capture("shield-bounce");
            await Frames(1);
        }
        Check(lifted && !solid && !shield.InThrowBounce, "bouncing shield lifts without providing cover or riding the platform");
        await WaitFor(() => shield.CanRidePlatform && shield.PlatformCollisionBody != null, 4, "land on the first moving platform");
        Check(Items().Single() == shield && shield.KeepAfterLanding && shield.KeepThrowLimit == 0
            && shield.PlatformGroundPosition.X > ground.X, "the original rolls forward and stays available");
        var displacement = shield.PlatformGroundPosition - platform.GlobalPosition;
        await Frames(12);
        Check(displacement.DistanceTo(shield.PlatformGroundPosition - platform.GlobalPosition) < 2, "ride the platform at a fixed ground offset");
        camera.GlobalPosition = platform.GlobalPosition + new Vector2(-350, -180);
        await Capture("shield-platform");
        var pit = room.GetNode<Node2D>("FallRegion").GlobalPosition;
        player.GlobalPosition = pit;
        await WaitFor(() => player.IsFalling, 30, "fall between platforms");
        await WaitFor(() => !player.IsFalling, 300, "recover on the shore");
        await Frames(20);
        Check(!IsInstanceValid(shield) && Delivered(2), "replace stranded shield after player fall");
        Check(WorldItemSpawner.SpawnFromStack(player, stale, source) == null, "a stale stack cannot respawn an old shield");
        await WaitFor(() => Items().Single().PlatformGroundPosition.IsEqualApprox(resting), 45, "replacement reaches the same belt end");
        player.GlobalPosition = resting + Vector2.Left * 320;
        Check(Items().Single().TryPickupByActor(player), "pick up to throw into the open pit");
        // 从岸上向没有平台承托的一侧投出，保留真实落点、回弹和坠落流程。
        var hazard = room.GetNode<CollisionShape2D>("FallRegion/HazardArea/CollisionShape2D");
        var hazardBounds = hazard.GlobalTransform * hazard.Shape.GetRect();
        player.GlobalPosition = new(hazardBounds.Position.X - definition.GetEffectiveThrowDistance() / 2,
            pit.Y + (platform.GlobalPosition.Y > pit.Y ? -650 : 650));
        player.FlipFacing(true);
        await Frames(4);
        Check(interaction.TryTriggerThrowAfterAnimation(), "throw toward unsupported ground");
        shield = Items().Single();
        var controller = shield.GetNode<GroundObjectController>("GroundObjectController");
        var texture = shield.GetNode<Sprite2D>(shield.HitFlashSpritePath).Texture;
        Check(controller.FallAnimationName == "fall_shield", "shield uses the fall_shield catalog entry");
        ItemFallVisual? visual = null;
        void OnAdded(Node node) { if (node is ItemFallVisual item) visual = item; }
        GetTree().NodeAdded += OnAdded;
        try { await WaitFor(() => IsInstanceValid(visual), 100, "generic fall visual appears"); }
        finally { GetTree().NodeAdded -= OnAdded; }
        var animator = visual!.GetNode<AnimationPlayer>("AnimationPlayer");
        Check(visual.Catalog?.Resolve("fall_shield")?.Texture == texture && texture != null &&
            visual.GetNode<Sprite2D>("ItemPosition/Sprite2D").Texture == texture &&
            animator.IsPlaying() && animator.CurrentAnimation == "fall", "fall animation plays with the actual shield texture");
        camera.GlobalPosition = visual.GlobalPosition;
        var falling = visual.GetNode<Node2D>("ItemPosition");
        var initialPose = falling.Transform;
        await Frames(18);
        Check(falling.Position.Y > initialPose.Origin.Y && falling.Scale.X < initialPose.Scale.X
            && !Mathf.IsEqualApprox(falling.Rotation, initialPose.Rotation), "shield descends, shrinks and rotates over the pit");
        await Capture("shield-fall");
        await Frames(17);
        Check(!IsInstanceValid(shield) && Delivered(3), "replace a lost shield without waiting for a damage event");
        await WaitFor(() => !IsInstanceValid(visual), 150, "fall visual cleans itself up");
        await WaitFor(() => Items().Single().PlatformGroundPosition.IsEqualApprox(resting), 45, "new shield delivered by belt");
        player.GlobalPosition = resting + Vector2.Left * 320;
        Check(Items().Single().TryPickupByActor(player), "pick up for hit drop");
        await Frames(4);
        player.ClearHitInvincibility();
        int beforeHit = player.CurrentHealth;
        Fire();
        await WaitFor(() => player.CurrentHealth < beforeHit, 65, "the same MG shot hits the player while holding the shield");
        await WaitFor(() => !inventory.HasFurnitureItem && Items() is [{ CanRidePlatform: true, PlatformCollisionBody: not null }]
            && deliveries == 3, 100, "hit drop settles on the ground without a replacement");
        Check(Items().Single().TryPickupByActor(player), "pick up after hit");
        player.GlobalPosition = bounds.Position + Vector2.Left * 100;
        await Frames(23);
        Check(!inventory.HasFurnitureItem && Delivered(4), "leaving with it clears the held shield and restocks");
        player.GlobalPosition = source + Vector2.Left * 300;
        await Frames(3);
        foreach (var id in new[] { "B_006", "A_008" })
        {
            var card = GD.Load<BuildEffectDefinition>($"res://resources/builds/BuildThrow_{id}.tres");
            player.ApplyEffect(card.EffectEntries.Single().InstantiateEffect()!);
        }
        var targetPoint = room.GetNode<Node2D>("JarSpawnPoint").GlobalPosition;
        async Task HitWithShield(GameActor target, string label)
        {
            Check(Items().Single().TryPickupByActor(player), "pick up to hit " + label);
            player.GlobalPosition = targetPoint + Vector2.Left * 600;
            player.FlipFacing(true);
            await Frames(4);
            int before = target.CurrentHealth;
            Check(interaction.TryTriggerThrowAfterAnimation(), "throw toward " + label);
            Check(Items().Length == 1, "A_008 cannot split the shield against " + label);
            var landed = Items().Single();
            float? impactX = null;
            for (int i = 0; i < 40; ++i)
            {
                await Frames(1);
                if (!landed.InThrowBounce) continue;
                impactX ??= landed.PlatformGroundPosition.X;
                if (landed.PlatformCollisionBody != null)
                    throw new InvalidOperationException("solid cover while bouncing off " + label);
            }
            Check(Items().Single() == landed && landed.PlatformGroundPosition.X < impactX,
                "same shield rebounds backwards after hitting " + label);
            Check(target.CurrentHealth == before - 20, $"Lv1 damage on {label} ({before} -> {target.CurrentHealth})");
            Check(landed.KeepAfterLanding && landed.KeepThrowLimit == 0 && landed.CanRidePlatform &&
                Mathf.Abs(landed.PlatformGroundPosition.Y - targetPoint.Y) < 2, "land on the ground after hitting " + label);
        }
        var jar = GD.Load<PackedScene>("res://scenes/environments/jar_mozhua.tscn").Instantiate<DestructibleStageController>();
        jar.Position = targetPoint;
        world.AddChild(jar);
        await WaitFor(() => !jar.GetNode<CollisionShape2D>("HitArea/CollisionShape2D").Disabled, 540, "jar is vulnerable");
        await HitWithShield(jar, "jar");
        await HitWithShield(jar, "jar again");
        jar.QueueFree();
        await Frames(3);
        var enemy = new GameActor { Position = targetPoint, MaxHealth = 500, CollisionLayer = 0, CollisionMask = 0 };
        enemy.AddToGroup("enemies");
        var hit = new Area2D { Name = "HitArea", CollisionLayer = 1, CollisionMask = 0 };
        hit.AddChild(new CollisionShape2D { Shape = new CircleShape2D { Radius = 35 } });
        enemy.AddChild(hit);
        world.AddChild(enemy);
        await HitWithShield(enemy, "enemy");
        Check(Items().Single().TryPickupByActor(player), "pick up before unload");
        var last = new InventoryItemStack(inventory.FurnitureSlotStack!);
        var oldPosition = room.Position;
        room.QueueFree();
        await Frames(3);
        Check(!inventory.HasFurnitureItem && Items().Length == 0, "unload releases only this machine's item");
        var reloaded = GD.Load<PackedScene>("res://scenes/levels/F_c1.tscn").Instantiate<Node2D>();
        reloaded.Position = oldPosition;
        world.AddChild(reloaded);
        RoomScope2D.Attach(reloaded, bounds, horizontalOnly: true);
        var newPort = reloaded.FindChildren("*", "", true, false).OfType<TransBeltMachine>().Single();
        newPort.FurnitureDispensed += RecordDelivery;
        await Frames(50);
        Check(Items().Length == 0 && deliveries == 4, "no early restock after reload");
        await Frames(22);
        Check(Delivered(5) && newPort.SpawnPoint!.GlobalPosition.IsEqualApprox(source)
            && WorldItemSpawner.SpawnFromStack(player, last, source) == null,
            "reloading uses the real interval and never accepts the former room's shield");
    }
}
