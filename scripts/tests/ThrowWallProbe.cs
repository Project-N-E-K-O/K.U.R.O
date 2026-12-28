using System;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using Godot;
using Kuros.Core;
using Kuros.Fx;
using Kuros.Items;
using Kuros.Items.World;
using Kuros.Scenes;
using Kuros.Systems.Stage;
using Kuros.UI;

/// <summary>真实家具/武器的永久墙识别、回弹、预览，以及正式/测试墙容器绑定回归。</summary>
public partial class ThrowWallProbe : Node2D
{
    private const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
    private int _checks;
    private bool _isolated;

    public override void _EnterTree()
    {
        _isolated = OS.GetEnvironment("APPDATA").Replace('\\', '/')
            .Contains("/.godot/throw-wall-check/", StringComparison.OrdinalIgnoreCase);
        if (!_isolated) return;
        if (GetNodeOrNull<EnemyStageWarmer>("/root/EnemyStageWarmer") is { } enemies) enemies.EnemySceneDirs = new();
        if (GetNodeOrNull<ParticleEffectWarmer>("/root/ParticleEffectWarmer") is { } particles) particles.ScenesToWarm = new();
    }

    public override async void _Ready()
    {
        if (!_isolated) { GD.PushError("Use RunThrowWallChecks.ps1 to isolate save data."); GetTree().Quit(1); return; }
        try
        {
            await Frame();
            BindContainers();
            foreach (string path in new[] { "res://scenes/items/Furniture_B_counterA.tscn",
                "res://scenes/items/Furniture_B_CounterB.tscn", "res://scenes/weapons/Weapon_Throw_briefcase.tscn" })
                foreach (float direction in new[] { 1f, -1f })
                    await Collisions(path, direction);
            await Collisions("res://scenes/items/Furniture_A_cubeA.tscn", 1, contactOnly: true);
            GD.Print($"[ThrowWallProbe] COMPLETE {_checks} checks");
            GetTree().Quit();
        }
        catch (Exception error) { GD.PushError("[ThrowWallProbe] FAIL " + error); GetTree().Quit(1); }
    }

    private void Check(bool condition, string label)
    {
        if (!condition) throw new InvalidOperationException(label);
        _checks++;
        GD.Print("[ThrowWallProbe] PASS " + label);
    }

    private static void Set(object target, string field, object? value)
        => target.GetType().GetField(field, Private)!.SetValue(target, value);
    private static object? Invoke(object target, string method, params object?[] args)
        => target.GetType().GetMethod(method, Private)!.Invoke(target, args);
    private static bool State(RigidBodyWorldItemEntity item, string field)
        => (bool)typeof(RigidBodyWorldItemEntity).GetField(field, Private)!.GetValue(item)!;

    private void BindContainers()
    {
        // 正式入口实际创建容器；测试入口使用 Stage_test 原有容器，均不运行随机选房。
        var fixture = new Node2D(); AddChild(fixture);
        var world = new Node2D(); fixture.AddChild(world);
        var grid = new GridFloorGenerator(new GridFloorConfig(), 1,
            new GridFloorGenerator.RoomSources(Array.Empty<GridFloorGenerator.RoomSource>()));
        Set(grid, "_world", world); Invoke(grid, "BindContainers", new object?[] { null });
        var wall = world.GetNode<StaticBody2D>("Walls");
        Check(wall.IsInGroup(ThrowWallCollision.GroupName) && wall.CollisionLayer == 1 && wall.CollisionMask == 0,
            "hotel binding marks actual Walls without changing layers");
        fixture.Free();

        var stage = GD.Load<PackedScene>("res://scenes/Stage_test.tscn").Instantiate();
        var authored = stage.GetNode<StaticBody2D>("World/Walls");
        uint layer = authored.CollisionLayer, mask = authored.CollisionMask;
        var minimap = stage.GetNode<StageTestMinimap>("HUD/Minimap");
        Set(grid, "_world", stage.GetNode<Node2D>("World")); Invoke(grid, "BindContainers", minimap);
        Check(authored.IsInGroup(ThrowWallCollision.GroupName) && authored.CollisionLayer == layer && authored.CollisionMask == mask,
            "test binding marks authored Walls without changing layers or node identity");
        stage.Free();
    }

    private async Task Collisions(string path, float direction, bool contactOnly = false)
    {
        var fixture = new Node2D(); AddChild(fixture);
        var item = GD.Load<PackedScene>(path).Instantiate<RigidBodyWorldItemEntity>();
        item.ItemDefinition = (ItemDefinition)item.ItemDefinition!.Duplicate();
        item.ItemDefinition.EffectEntries = new(); // 隔离销毁美术预热，不改共享资源。
        item.Position = new Vector2(2000, 1000);
        fixture.AddChild(item); item.SetPhysicsProcess(false); item.SetProcess(false);
        var wall = Body(fixture, "Walls", new Vector2(direction * 35, 0), new Vector2(10, 2000));
        wall.AddToGroup(ThrowWallCollision.GroupName);
        await Settle();
        bool Hit() => (bool)Invoke(item, "CheckWallHit", Vector2.Zero, direction * 400, null, null)!;
        string label = $"{item.Name} direction={direction}";
        Check(Hit(), label + " marked grid wall blocks");
        wall.Name = "RenamedBoundary";
        Check(Hit(), label + " marker survives rename");
        wall.RemoveFromGroup(ThrowWallCollision.GroupName); wall.Name = "AirWall";
        Check(Hit(), label + " old AirWall remains compatible");
        wall.Name = "Walls";
        Check(!Hit(), label + " unrelated unmarked body is not inferred from its name");
        wall.AddToGroup(ThrowWallCollision.GroupName);
        for (int i = 0; i < 12; i++)
            Body(fixture, "OrdinaryFurniture" + i, new Vector2(direction * (2 + i * 2), 0), new Vector2(1, 10));
        await Settle();
        Check(Hit(), label + " twelve non-walls cannot mask the wall");
        Check(item.ThrowCollisionMask == 0, label + " throw collision mask remains unchanged");

        var preview = new ThrowTrajectoryPreview(); fixture.AddChild(preview); preview.SetProcess(false);
        var player = new SamplePlayer();
        Set(preview, "_player", player);
        var profileType = typeof(ThrowTrajectoryPreview).GetNestedType("BlockProfile", BindingFlags.NonPublic)!;
        var profile = Activator.CreateInstance(profileType, nonPublic: true)!;
        profileType.GetField("StopOnHit")!.SetValue(profile, false);
        // 无伤害形状也必须预测墙，StopOnHit=false 不应屏蔽永久墙。
        float Preview() => (float)Invoke(preview, "ScanBlockPhase", profile, item.ItemDefinition,
            0f, 0f, direction * 400, 400f, 0f, 0f, 0f, 1f, 1f)!;
        Check(Preview() < 1, label + " preview blocks same marked wall with StopOnHit=false");
        wall.GetNode<CollisionShape2D>("Shape").Position = new Vector2(0, -1100);
        await Settle();
        Check(!Hit() && Mathf.IsEqualApprox(Preview(), 1), label + " open passage is clear in entity and preview");
        player.Free();

        // 实际飞行入口，包含 StopOnHit=false；分别覆盖原有回弹和直接收尾。
        fixture.Position = new Vector2(-380, 170);
        item.StopOnHit = false;
        item.BounceAfterStop = direction > 0;
        if (contactOnly)
        {
            var preset = new FurnitureThrowFx { WallEffect = GD.Load<PackedScene>("res://resources/effects/ThrowContactFx.tscn") };
            item.ThrowFeedbackOverride = new PackedScene();
            Check(item.ThrowFeedbackOverride.Pack(preset) == Error.Ok && item.ThrowVisualAnchor is Sprite2D { Texture: not null },
                label + " custom visual anchor and wall-only preset");
            preset.Free();
        }
        // 两端越界，验证查墙和命中角色共用出手时已夹取的档位。
        bool furniture = item.ItemDefinition!.IsFurniture;
        var launchTier = direction > 0 ? ThrowableTier.Large : ThrowableTier.Small;
        if (furniture) item.Modifiers = ThrowableModifiers.None with { TierShift = direction > 0 ? 3 : -3 };
        item.ApplyThrowImpulse(new Vector2(direction * 400, 0));
        if (furniture) item.Modifiers = ThrowableModifiers.None;
        var rigid = item.GetNode<RigidBody2D>(item.RigidBodyPath);
        rigid.Freeze = true; // 本测试手动推进一次 _PhysicsProcess，避免引擎另行积分。
        wall.GlobalPosition = rigid.GlobalPosition + new Vector2(direction * 25, 0);
        var shape = wall.GetNode<CollisionShape2D>("Shape");
        shape.Position = Vector2.Zero;
        await Settle();
        Check(State(item, "_inFlight"), label + " throw starts in flight");
        var trail = item.GetChildren().OfType<FurnitureThrowFx>().SingleOrDefault();
        Check(furniture ? trail != null && trail.Emitting == !contactOnly : trail == null, label + " only configured furniture emits a trail");
        var contact = shape.ToGlobal(Vector2.Left * (direction * ((RectangleShape2D)shape.Shape).Size.X / 2));
        item._PhysicsProcess(1.0 / 60);
        Check(!State(item, "_inFlight") && !State(item, "_impactArmed"), label + " wall ends actual flight even with StopOnHit=false");
        Check(State(item, "_bouncing") == item.BounceAfterStop, label + " existing bounce setting is preserved");
        var burst = fixture.GetChildren().OfType<ThrowContactFx>().SingleOrDefault();
        if (furniture)
        {
            Check(burst?.ResolvedTier == launchTier, label + " wall contact retains the clamped launch tier");
            Check(!trail!.Emitting && burst != null && burst.GlobalPosition.DistanceTo(contact) < .5f
                && burst.ZIndex > item.ZIndex
                && burst.GlobalTransform.X.Normalized().Dot(Vector2.Left * direction) > .99f,
                label + " wall stops trail and emits one outward burst at the surface");
            if (item.BounceAfterStop)
            {
                item._PhysicsProcess(1.0 / 60);
                Check(fixture.GetChildren().OfType<ThrowContactFx>().Single() == burst
                    && burst!.GlobalPosition.DistanceTo(contact) < .5f, label + " bounce leaves the burst at the wall");
            }
            if (contactOnly)
            {
                item.Free();
                Check(IsInstanceValid(burst), label + " contact outlives the item");
                await ToSignal(GetTree().CreateTimer(Math.Max(burst!.FlashDuration, burst.ParticleLifetime)), SceneTreeTimer.SignalName.Timeout);
                await Frame();
                Check(!IsInstanceValid(burst), label + " contact expires on its own");
            }
        }
        else Check(burst == null, label + " weapon skips furniture contact burst");
        fixture.Free(); await Frame();
        Check(!IsInstanceValid(burst) && !IsInstanceValid(trail), label + " unloading removes throw visuals");
    }

    private static StaticBody2D Body(Node parent, string name, Vector2 position, Vector2 size)
    {
        var body = new StaticBody2D { Name = name, Position = position, CollisionLayer = 1, CollisionMask = 0 };
        body.AddChild(new CollisionShape2D { Name = "Shape", Shape = new RectangleShape2D { Size = size } });
        parent.AddChild(body); return body;
    }
    private async Task Frame() => await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
    private async Task Settle()
    {
        await ToSignal(GetTree(), SceneTree.SignalName.PhysicsFrame); await Frame();
        await ToSignal(GetTree(), SceneTree.SignalName.PhysicsFrame); await Frame();
    }
}
