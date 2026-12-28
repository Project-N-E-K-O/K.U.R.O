using System;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using Godot;
using Kuros.Builds.Throw;
using Kuros.Core;
using Kuros.Fx;
using Kuros.Items;
using Kuros.Items.World;
using Kuros.Systems;

/// <summary>使用真实家具/武器场景，回归近距离直击、贯穿扫描和实际落点的击退请求。</summary>
public partial class ThrowKnockbackProbe : Node2D
{
    private int _checks;
    private bool _isolated;
    private const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;

    public override void _EnterTree()
    {
        _isolated=OS.GetEnvironment("APPDATA").Replace('\\','/').Contains("/.godot/throw-knockback-check/",StringComparison.OrdinalIgnoreCase);
        if (!_isolated) return;
        if (GetNodeOrNull<EnemyStageWarmer>("/root/EnemyStageWarmer") is {} enemies) enemies.EnemySceneDirs=new();
        if (GetNodeOrNull<ParticleEffectWarmer>("/root/ParticleEffectWarmer") is {} particles) particles.ScenesToWarm=new();
    }

    public override async void _Ready()
    {
        if (!_isolated) { GD.PushError("Use RunThrowKnockbackChecks.ps1 to isolate normal save data.");GetTree().Quit(1);return; }
        try
        {
            await Frame(); // 等主场景入树完成后再触发真实伤害事件和飘字。
            var weapon=GD.Load<ItemDefinition>("res://resources/items/Weapon_Throw_Briefcase.tres");
            var paths=new[]{"res://scenes/items/Furniture_B_counterA.tscn","res://scenes/items/Furniture_B_CounterB.tscn",weapon.WorldScenePath};
            foreach (var path in paths)
            {
                foreach (float direction in new[]{1f,-1f})
                {
                    await Direct(path,direction,50,direction*400);
                    await Direct(path,direction,900,direction*400);
                    await Direct(path,direction,50,0); // 停止/速度清零后仍保留本次投掷方向。
                    await Direct(path,direction,50,-direction*400); // 碰撞时速度优先于旧的出手速度。
                    await Scan(path,direction,landing:false);
                    if (path!=weapon.WorldScenePath) await Scan(path,direction,landing:true);
                }
            }
            await ForcedMovementGate(paths[0]);
            await FlightFeedback(paths[0], 1, stop: true);
            await FlightFeedback(paths[1], -1, stop: false);
            await FlightFeedback(paths[0], 1, stop: true, enabled: false);
            await BarrierFeedback(paths[0]);
            await ContactTierSnapshot();
            await AfterimageFeedback("res://scenes/items/Furniture_B_garbageCanA.tscn", 1);
            await AfterimageFeedback("res://scenes/items/Furniture_A_chairOfficeA.tscn", 2);
            await AfterimageFeedback("res://scenes/items/Furniture_B_garbageCanA.tscn", 3);
            await TrailSources();
            await ToSignal(GetTree().CreateTimer(1.5),SceneTreeTimer.SignalName.Timeout);
            GD.Print($"[ThrowKnockbackProbe] COMPLETE {_checks} checks");GetTree().Quit();
        }
        catch (Exception error) { GD.PushError("[ThrowKnockbackProbe] FAIL "+error);GetTree().Quit(1); }
    }

    private void Check(bool condition,string message)
    { if (!condition) throw new InvalidOperationException(message);_checks++;GD.Print("[ThrowKnockbackProbe] PASS "+message); }
    private static void SetVelocity(RigidBodyWorldItemEntity item,float velocity)
        => typeof(RigidBodyWorldItemEntity).GetField("_throwHorizontalVelocity",Private)!.SetValue(item,velocity);
    private static void Invoke(RigidBodyWorldItemEntity item,string method,params object?[] args)
        => typeof(RigidBodyWorldItemEntity).GetMethod(method,Private)!.Invoke(item,args);

    private (Node2D Fixture,RigidBodyWorldItemEntity Item,GameActor Owner) Fixture(string path,float direction)
    {
        var fixture=new Node2D();AddChild(fixture);
        var owner=Actor(fixture,Vector2.Zero,false);owner.RemoveFromGroup("enemies");
        typeof(GameActor).GetProperty(nameof(GameActor.FacingRight))!.SetValue(owner,direction<0);
        var item=GD.Load<PackedScene>(path).Instantiate<RigidBodyWorldItemEntity>();
        // 本专项验证物体命中，不运行销毁美术预热（公文包开箱的ExitTree会额外生成展示特效）。
        item.ItemDefinition=(ItemDefinition)item.ItemDefinition!.Duplicate();item.ItemDefinition.EffectEntries=new();
        item.Position=new Vector2(direction*800,0); // 根节点在近距离敌人的另一侧，与实际飞行体脱离。
        item.KnockbackDistance=120;item.KnockbackDuration=.24f;item.StopOnHit=false;item.ShowThrowPenetrationDebug=false;
        item.LastDroppedBy=owner;fixture.AddChild(item);item.SetPhysicsProcess(false);item.SetProcess(false);
        item.GetNode<RigidBody2D>(item.RigidBodyPath).GlobalPosition=Vector2.Zero;
        item.GetNode<Area2D>(item.HitboxAreaPath).GlobalPosition=Vector2.Zero;
        SetVelocity(item,direction*400);
        return (fixture,item,owner);
    }

    private static GameActor Actor(Node parent,Vector2 position,bool withHitArea)
    {
        var actor=new GameActor{Position=position,MaxHealth=10000,CollisionLayer=0,CollisionMask=0,DamageMergeWindow=0};
        actor.AddToGroup("enemies");
        if (withHitArea)
        {
            var area=new Area2D{Name="HitArea",CollisionLayer=1,CollisionMask=0,Monitoring=false};
            area.AddChild(new CollisionShape2D{Shape=new CircleShape2D{Radius=8}});actor.AddChild(area);
        }
        parent.AddChild(actor);return actor;
    }

    private void CheckRequest(GameActor actor,float expected,string context)
    {
        Check(actor.CurrentHealth<actor.MaxHealth,context+": damage still settles");
        bool exists=actor.TryConsumeKnockbackRequest(out var direction,out float distance,out float duration,.2f);
        Check(exists && direction.IsEqualApprox(new Vector2(expected,0)),context+": correct horizontal knockback");
        Check(Mathf.IsEqualApprox(distance,120) && Mathf.IsEqualApprox(duration,.24f),context+": distance and duration preserved");
    }

    private async Task Direct(string path,float direction,float targetX,float impactX)
    {
        var (fixture,item,owner)=Fixture(path,direction);
        var actor=Actor(fixture,new Vector2(direction*targetX,0),false);
        Invoke(item,"TryDealImpactDamage",actor,new Vector2(impactX,500));
        CheckRequest(actor,impactX==0?direction:Mathf.Sign(impactX),$"{item.Name} direct target={direction*targetX} speed={impactX} ownerFacesRight={owner.FacingRight}");
        fixture.QueueFree();await Frame();
    }

    private async Task FlightFeedback(string path, float direction, bool stop, bool enabled = true)
    {
        var (fixture, item, _) = Fixture(path, direction);
        fixture.Transform = new Transform2D(.23f, new Vector2(320, 180));
        item.Name = "RenamedProjectile";
        item.ThrowFeedbackEnabled = enabled;
        item.StopOnHit = stop;
        item.BounceAfterStop = true;
        item.ApplyThrowImpulse(Vector2.Right * (direction * 400));
        var trail = item.GetChildren().OfType<FurnitureThrowFx>().SingleOrDefault();
        Check(enabled ? trail is { Emitting: true, SampleCount: 1 } : trail == null, "throw starts only the configured trail");
        // 残影按位移采样，第一帧可能还没有越过间距。
        for (int step = 0; step < 6 && (step == 0 || trail?.SampleCount < 2); step++)
            item._PhysicsProcess(1.0 / 60);
        var body = item.GetNode<RigidBody2D>(item.RigidBodyPath);
        var area = item.GetNode<Area2D>(item.HitboxAreaPath);
        var target = Actor(fixture, fixture.ToLocal(area.GlobalPosition), true);
        var hit = target.GetNode<Area2D>("HitArea");
        // 实际投出后，在同一物理步内模拟重复区域通知。
        area.EmitSignal(Area2D.SignalName.AreaEntered, hit);
        area.EmitSignal(Area2D.SignalName.AreaEntered, hit);
        CheckRequest(target, direction, $"flight stop={stop} feedback={enabled}");
        var burst = fixture.GetChildren().OfType<ThrowContactFx>().SingleOrDefault();
        if (enabled)
        {
            Check(trail!.SampleCount > 1 && trail.Emitting == !stop, "only piercing keeps sampling after contact");
            Check(burst != null && (burst.GlobalPosition.X - body.GlobalPosition.X) * direction > 0
                && Mathf.Abs(burst.GlobalPosition.Y - body.GlobalPosition.Y) < Mathf.Abs(burst.GlobalPosition.Y - area.GlobalPosition.Y)
                && burst.GlobalTransform.X.Normalized().Dot(Vector2.Left * direction) > .9f,
                "one contact burst at the leading visual edge, not the projected hitbox");
            if (!stop)
            {
                var second = GD.Load<PackedScene>(path).Instantiate<RigidBodyWorldItemEntity>();
                second.ItemDefinition = item.ItemDefinition;
                second.LastDroppedBy = item.LastDroppedBy;
                fixture.AddChild(second);
                second.ApplyThrowImpulse(Vector2.Left * (direction * 400));
                var other = second.GetChildren().OfType<FurnitureThrowFx>().Single();
                item._PhysicsProcess(item.ItemDefinition!.GetEffectiveThrowDuration(item.Modifiers));
                Check(!trail.Emitting && fixture.GetChildren().OfType<ThrowContactFx>().Single() == burst,
                    "natural landing ends trail without an extra contact");
                Check(other.Emitting && other.SampleCount == 1, "landing leaves a sibling throw independent");
            }
        }
        else Check(burst == null, "disabled feedback still deals damage without a burst");
        fixture.QueueFree(); await Frame();
    }

    private async Task AfterimageFeedback(string path, int tier)
    {
        var (fixture, item, _) = Fixture(path, 1);
        fixture.Transform = new Transform2D(.23f, new Vector2(.8f, 1.2f), 0, new Vector2(320, 180));
        var source = item.GetNode<Sprite2D>(item.HitFlashSpritePath);
        source.FlipH = true;
        item.Modifiers = ThrowableModifiers.None with { TierShift = tier - item.ItemDefinition!.ThrowTier };
        item.StopOnHit = true;
        item.ApplyThrowImpulse(Vector2.Right * 400);
        item.Modifiers = ThrowableModifiers.None with { TierShift = tier == 1 ? 2 : 0 };
        var trail = item.GetChildren().OfType<FurnitureThrowFx>().Single();
        var profile = trail.ActiveProfile ?? throw new InvalidOperationException($"Missing afterimage profile for {item.Name}");
        Check(trail.UsingAfterimages && profile.MaxCount == tier + 1,
            $"tier {tier} selects its own afterimage profile at launch");
        var first = trail.GetChildren().OfType<Sprite2D>().Single(s => s.Visible);
        var pose = source.GlobalTransform;
        Check(first.Texture == source.Texture && first.FlipH && first.Material == null
            && first.GetChildCount() == 0 && first.GlobalTransform.IsEqualApprox(pose),
            $"{item.Name} copies only the transformed visual and shares its texture");

        // 父级移动、主体翻转后，历史残影仍停在原来的世界位置。
        source.FlipH = false;
        fixture.Position += Vector2.Down;
        var body = item.GetNode<RigidBody2D>(item.RigidBodyPath);
        for (int i = 0; i < profile.MaxCount; i++)
        {
            body.GlobalPosition += Vector2.Right * (profile.Spacing + 1);
            trail.Sample(profile.Lifetime / (profile.MaxCount + 2));
            if (i == 0)
                Check(first.FlipH && first.GlobalTransform.IsEqualApprox(pose), "earlier pose stays in world space");
        }
        Check(trail.SampleCount == tier + 1 && trail.GetChildren().OfType<Sprite2D>().Count() == tier + 1,
            $"tier {tier} keeps its launch cap and reuses sprites after a build change");
        var area = item.GetNode<Area2D>(item.HitboxAreaPath);
        var target = Actor(fixture, fixture.ToLocal(area.GlobalPosition), true);
        area.EmitSignal(Area2D.SignalName.AreaEntered, target.GetNode<Area2D>("HitArea"));
        float Brightest() => trail.GetChildren().OfType<Sprite2D>().Where(s => s.Visible)
            .Max(s => s.SelfModulate.A * s.Modulate.A * trail.Modulate.A);
        float before = Brightest();
        trail._PhysicsProcess(profile.Lifetime * .25);
        Check(!trail.Emitting && Brightest() < before, "stopping contact fades existing afterimages");
        trail._PhysicsProcess(profile.Lifetime);
        Check(trail.SampleCount == 0 && !trail.GetChildren().OfType<Sprite2D>().Any(s => s.Visible),
            "expired afterimages no longer render during bounce");
        fixture.QueueFree();
        await Frame();
    }

    private async Task TrailSources()
    {
        var (fixture, item, _) = Fixture("res://scenes/items/Furniture_D_drone.tscn", 1);
        var animated = (AnimatedSprite2D)item.ThrowVisualAnchor!;
        animated.Pause();
        animated.Frame = 0;
        item.ApplyThrowImpulse(Vector2.Right * 400);
        var trail = item.GetChildren().OfType<FurnitureThrowFx>().Single();
        var first = trail.GetChildren().OfType<Sprite2D>().Single();
        animated.Frame = 1;
        var body = item.GetNode<RigidBody2D>(item.RigidBodyPath);
        body.GlobalPosition += Vector2.Right * (trail.ActiveProfile!.Spacing + 1);
        trail.Sample(.01);
        var second = trail.GetChildren().OfType<Sprite2D>().Last();
        Check(first.Texture == animated.SpriteFrames!.GetFrameTexture(animated.Animation, 0)
            && second.Texture == animated.SpriteFrames.GetFrameTexture(animated.Animation, 1)
            && first != second && second.Offset == animated.Offset && second.GetChildCount() == 0,
            "animated furniture freezes each sampled frame without the animated overlay");
        animated.Free();
        body.GlobalPosition += Vector2.Right * (trail.ActiveProfile.Spacing + 1);
        trail.Sample(.01);
        Check(!trail.UsingAfterimages && !first.Visible && !second.Visible
            && trail.Ribbons.All(line => line.GetPointCount() == 1), "a lost visual falls back to ribbons");
        fixture.Free();

        var (other, chair, _) = Fixture("res://scenes/items/Furniture_A_chairOfficeA.tscn", -1);
        var preset = GD.Load<PackedScene>("res://resources/effects/FurnitureThrowFx.tscn").Instantiate<FurnitureThrowFx>();
        preset.TrailMode = FurnitureThrowFx.TrailStyle.Ribbons;
        chair.ThrowFeedbackOverride = new PackedScene();
        Check(chair.ThrowFeedbackOverride.Pack(preset) == Error.Ok, "pack a per-item ribbon preset");
        preset.Free();
        chair.ApplyThrowImpulse(Vector2.Left * 400);
        chair._PhysicsProcess(1.0 / 60);
        var lines = chair.GetChildren().OfType<FurnitureThrowFx>().Single();
        Check(!lines.UsingAfterimages && lines.Emitting && lines.Ribbons.All(line => line.GetPointCount() == 2)
            && !lines.GetChildren().OfType<Sprite2D>().Any(), "a ribbon override retains its authored lines");
        other.Free();
        await Frame();
    }

    private async Task ContactTierSnapshot()
    {
        static ThrowableModifiers Build(string id)
        {
            var card = GD.Load<BuildEffectDefinition>($"res://resources/builds/{id}.tres");
            var effect = (ThrowTierShiftEffect)card.EffectEntries.Single().InstantiateEffect()!;
            try { return effect.ModifyThrowableModifiers(ThrowableModifiers.None); }
            finally { effect.Free(); }
        }

        var (fixture, item, _) = Fixture("res://scenes/items/Furniture_A_cubeB.tscn", 1);
        var area = item.GetNode<Area2D>(item.HitboxAreaPath);
        var light = Build("BuildThrow_B_001");
        var heavy = Build("BuildThrow_B_002");
        ThrowContactFx Launch(ThrowableModifiers mods, ThrowableModifiers after, ThrowableTier expected)
        {
            int before = fixture.GetChildren().OfType<ThrowContactFx>().Count();
            item.Modifiers = mods;
            item.ApplyThrowImpulse(Vector2.Right * 400);
            var trail = item.GetChildren().OfType<FurnitureThrowFx>().Last();
            Check(!trail.UsingAfterimages && trail.Emitting && !trail.GetChildren().OfType<Sprite2D>().Any(),
                "shader-based cube uses ribbons without displaying its placeholder texture");
            item.Modifiers = after; // 出手后切换，穿透的每次命中仍应使用同一个快照。
            for (int i = 0; i < 2; i++)
            {
                var target = Actor(fixture, fixture.ToLocal(area.GlobalPosition), true);
                area.EmitSignal(Area2D.SignalName.AreaEntered, target.GetNode<Area2D>("HitArea"));
            }
            var hits = fixture.GetChildren().OfType<ThrowContactFx>().Skip(before).ToArray();
            Check(hits.Length == 2 && hits.All(hit => hit.ResolvedTier == expected),
                $"both piercing contacts retain the launch tier {expected}");
            return hits[0];
        }

        var small = Launch(light, heavy, ThrowableTier.Small);
        var large = Launch(heavy, ThrowableModifiers.None, ThrowableTier.Large);
        var medium = Launch(ThrowableModifiers.None, light, ThrowableTier.Medium);
        static bool Stronger(ThrowContactFx a, ThrowContactFx b) =>
            a.GlobalTransform.X.Length() > b.GlobalTransform.X.Length() && a.RayCount > b.RayCount
            && a.ParticleCount > b.ParticleCount && a.FlashDuration > b.FlashDuration;
        Check(Stronger(large, medium) && Stronger(medium, small),
            "the same furniture scales contact size, rays, splinters and flash time with its effective tier");
        float baseScale = small.GlobalTransform.X.Length();
        Check(Mathf.IsEqualApprox(medium.GlobalTransform.X.Length(), baseScale * 1.2f)
            && Mathf.IsEqualApprox(large.GlobalTransform.X.Length(), baseScale * 1.5f),
            "contact core, strokes and splinters scale by 1 / 1.2 / 1.5");
        Check(small.RimMinorRadius > 0 && small.RimMajorRadius > small.RimMinorRadius
            && Mathf.IsEqualApprox(small.RimMinorRadius, medium.RimMinorRadius)
            && Mathf.IsEqualApprox(small.RimMinorRadius, large.RimMinorRadius)
            && small.RimMajorRadius < medium.RimMajorRadius && medium.RimMajorRadius < large.RimMajorRadius
            && small.RimWidth < medium.RimWidth && medium.RimWidth < large.RimWidth,
            "elliptical rim grows along the contact surface and thickens without deepening");
        fixture.QueueFree();
        await Frame();
    }

    private async Task BarrierFeedback(string path)
    {
        var (fixture, item, _) = Fixture(path, 1);
        var barrier = new DestructibleObject { ReceiveFromDirections = 0, ScanlineEnabled = false };
        var hit = new Area2D { Name = "HitArea" };
        barrier.AddChild(hit);
        fixture.AddChild(barrier);
        item.StopOnHit = true;
        item.ApplyThrowImpulse(Vector2.Right * 400);
        var area = item.GetNode<Area2D>(item.HitboxAreaPath);
        barrier.GlobalPosition = area.GlobalPosition;
        area.EmitSignal(Area2D.SignalName.AreaEntered, hit);
        Check(item.InThrowFlight && barrier.CurrentHP == barrier.MaxHP && !fixture.GetChildren().OfType<ThrowContactFx>().Any(),
            "a directional barrier that lets the throw through produces no contact");
        barrier.ReceiveFromDirections = 2; // 接受向右的投掷。
        area.EmitSignal(Area2D.SignalName.AreaEntered, hit);
        Check(!item.InThrowFlight && barrier.CurrentHP < barrier.MaxHP && fixture.GetChildren().OfType<ThrowContactFx>().Count() == 1,
            "a blocking destructible receives damage and one contact");
        fixture.QueueFree();
        await Frame();
    }

    private async Task Scan(string path,float direction,bool landing)
    {
        var (fixture,item,_)=Fixture(path,direction);
        var origin=landing?new Vector2(1000,0):Vector2.Zero;
        item.GetNode<RigidBody2D>(item.RigidBodyPath).GlobalPosition=origin;
        item.GetNode<Area2D>(item.HitboxAreaPath).GlobalPosition=origin;
        float[] offsets=landing?new[]{-50f,0f,50f}:new[]{direction*25,direction*70};
        var targets=Array.ConvertAll(offsets,x=>Actor(fixture,origin+new Vector2(x,0),true));
        await ToSignal(GetTree(),SceneTree.SignalName.PhysicsFrame);await Frame();
        if (landing) Invoke(item,"DealDamageOnLanding");
        else Invoke(item,"DealDamageAlongThrowPath",new Vector2(direction*400,0));
        for (int i=0;i<targets.Length;i++)
            CheckRequest(targets[i],landing && offsets[i]!=0?Mathf.Sign(offsets[i]):direction,
                $"{item.Name} {(landing?"landing":"penetration")} offset={offsets[i]}");
        fixture.QueueFree();await Frame();
    }

    private async Task ForcedMovementGate(string path)
    {
        var (fixture,item,_)=Fixture(path,1);
        var immune=Actor(fixture,new Vector2(50,0),false);immune.ActiveImmunities=ImmunityFlags.ForcedMovement;
        Invoke(item,"TryDealImpactDamage",immune,new Vector2(400,0));
        Check(immune.CurrentHealth<immune.MaxHealth && !immune.TryConsumeKnockbackRequest(out _,out _,out _,.2f),
            "forced-movement immunity remains enforced by GameActor while damage still settles");
        var stationary=Actor(fixture,new Vector2(-50,0),false);SetVelocity(item,0);
        Invoke(item,"ApplyKnockback",stationary,Vector2.Zero,null);
        Check(!stationary.TryConsumeKnockbackRequest(out _,out _,out _,.2f),"missing flight direction does not force arbitrary rightward knockback");
        fixture.QueueFree();await Frame();
    }
    private async Task Frame() => await ToSignal(GetTree(),SceneTree.SignalName.ProcessFrame);
}
