using Godot;
using System;
using System.Linq;
using System.Threading.Tasks;
using Kuros.Builds.BuildCore;
using Kuros.Managers;
using Kuros.Systems.Loot;
using Kuros.UI;

public partial class CoreParcelProbe : Node2D
{
    private int _checks;
    private void Check(bool ok,string label)
    {
        if (!ok) throw new InvalidOperationException(label);
        GD.Print($"[Parcel] PASS {label}");
        _checks++;
    }
    private async Task Wait(int count)
    {
        while(count-->0) await ToSignal(GetTree(), SceneTree.SignalName.PhysicsFrame);
    }
    private static int EffectiveZ(CanvasItem item) =>
        item.ZIndex + (item.ZAsRelative && !item.TopLevel && item.GetParent() is CanvasItem parent ? EffectiveZ(parent) : 0);
    private static bool Outlined(CorePickupZone pickup) =>
        pickup.FocusOutline != null && pickup.Visual.Material == pickup.FocusOutline;
    private static Color ParcelOutlineColor(CoreParcel parcel) =>
        ((ShaderMaterial)parcel.Outline!.Material).GetShaderParameter("outline_color").AsColor();
    private static bool InsideRegion(CoreParcel box, CorePickupZone pickup)
    {
        var half = ((RectangleShape2D)box.LandingRegion.Shape).Size * .5f;
        var p = box.LandingRegion.ToLocal(pickup.GlobalPosition).Abs();
        return p.X <= half.X + .01f && p.Y <= half.Y + .01f;
    }
    private async Task CheckLanding(CorePickupZone[] pickups, Vector2 origin, Vector2 visualOrigin, string label)
    {
        var motions = pickups.Select(p => p.GetChildren().OfType<LootDropMotion>().Single()).ToArray();
        var targets = motions.Select(m => m.Plan.Target).ToArray();
        Check(motions.All(m => m.Plan.Origin.IsEqualApprox(origin) &&
            (m.Plan.Origin + m.Plan.InitialVisualOffset).IsEqualApprox(visualOrigin)), label + " - separate origins");
        var rest = new Vector2?[pickups.Length];
        var visualBases = new Vector2?[pickups.Length];
        var bounced = new bool[pickups.Length];
        for (int i = 0; i < pickups.Length; i++)
        {
            int index = i;
            var pickup = pickups[i];
            var motion = motions[i];
            motion.Landed += () => rest[index] = pickup.Visual.GlobalPosition;
        }
        for (int frame = 0; frame < 120; frame++)
        {
            await Wait(1);
            for (int i = 0; i < pickups.Length; i++)
            {
                if (rest[i] is not Vector2 ground)
                {
                    var motion = motions[i];
                    float t = motion.Progress;
                    var expected = origin.Lerp(targets[i], t);
                    if (pickups[i].GlobalPosition.DistanceTo(expected) > .01f)
                        throw new InvalidOperationException(label + " - height changed sort position");
                    var offset = pickups[i].Visual.GlobalPosition - expected
                        - (visualOrigin - origin) * (1 - t) - Vector2.Up * motion.Plan.HeightAt(t);
                    visualBases[i] ??= offset;
                    if (visualBases[i]!.Value.DistanceTo(offset) > .01f)
                        throw new InvalidOperationException(label + " - incorrect visual flight");
                    continue;
                }
                if (pickups[i].GlobalPosition.DistanceTo(targets[i]) > .01f ||
                    visualBases[i] is not Vector2 visualBase || (ground - targets[i]).DistanceTo(visualBase) > .01f)
                    throw new InvalidOperationException(label + " - bounce moved root or landing snapped");
                var position = pickups[i].Visual.GlobalPosition;
                if (position.Y > ground.Y + 0.01f || !Mathf.IsEqualApprox(position.X, ground.X))
                    throw new InvalidOperationException($"{label}: {pickups[i].Definition.CoreId} left its landing point");
                if (ground.Y - position.Y > 1) bounced[i] = true;
                if (frame >= 95 && !ground.IsEqualApprox(position))
                    throw new InvalidOperationException($"{label}: {pickups[i].Definition.CoreId} still moving after settling");
            }
        }
        Check(pickups.Length > 0 && bounced.All(b => b), label);
    }
    private void Capture(string name)
    {
        if (DisplayServer.GetName()=="headless") return;
        RenderingServer.ForceDraw(false);
        using var image = GetViewport().GetTexture().GetImage();
        image.SavePng($"res://.godot/p2-check/parcel-{name}.png");
    }
    public override async void _Ready()
    {
        try
        {
            await Test();
            GD.Print($"[Parcel] COMPLETE {_checks}");
            GetTree().Quit();
        }
        catch(Exception e) { GD.PushError(e.ToString()); GetTree().Quit(1); }
    }

    private async Task Test()
    {
        var builds = BuildSelectionManager.Instance;
        var room = GD.Load<PackedScene>("res://scenes/levels/A_begin.tscn").Instantiate<Node2D>();
        room.Position = new(390,260);
        AddChild(room);
        var box = room.GetNode<CoreParcel>("CoreParcel");
        var player = GD.Load<PackedScene>("res://scenes/actors/characters/main_character.tscn").Instantiate<SamplePlayer>();
        AddChild(player);
        var camera = new Camera2D { Position = room.ToGlobal(new(380,-365)), Zoom = new(.65f,.65f) };
        AddChild(camera);
        var canvas = new CanvasLayer();
        AddChild(canvas);
        var hud = GD.Load<PackedScene>("res://scenes/ui/hud/BattleHUD.tscn").Instantiate<BattleHUD>();
        canvas.AddChild(hud);
        hud.AttachActor(player);
        hud.SetCoreGate(true);
        player.GlobalPosition = box.GlobalPosition + new Vector2(-238,18);
        await Wait(28);
        Capture("closed");
        Check(!hud.ExperienceStrip!.Visible && builds.SelectedCore == null,"new arrival");
        Check(box.CanInteract(player) && box.Box.SpriteFrames.GetFrameCount(box.OpenAnimation)==5,"five frames and interaction");
        Check(!box.AutoOpenBubble && !box.HasInteractionBubble(player),"unopened parcel uses key hint only");
        Check(box.Outline!.IsVisibleInTree() && ParcelOutlineColor(box) == Colors.White, "closed parcel highlights on approach");
        CorePickupZone[] Items(CoreParcel source) => source.GetChildren().OfType<CorePickupZone>().Where(x=>!x.IsQueuedForDeletion()).ToArray();
        Input.ActionPress(box.ActionName);
        await Wait(3);
        Input.ActionRelease(box.ActionName);
        Check(box.Box.IsPlaying() && !box.Outline.Visible && ParcelOutlineColor(box).A == 0,
            "opening immediately disables parcel outline");
        player.GlobalPosition = box.GlobalPosition + new Vector2(-885,490);
        await Wait(27);
        Capture("burst");
        Check(Items(box).Select(i=>i.Definition).ToHashSet().SetEquals(builds.CorePool),
            "one interaction releases the entire bedroom pool");
        Check(Items(box).Any(LootDropMotion.IsInFlight) && Items(box).All(x=>!x.CanInteract(player)),"cannot take in flight");
        Check(!Items(box).Any(Outlined), "no outline in flight");
        Check(box.Flight.PlanTo(box.GlobalPosition, box.Origin.GlobalPosition, new RandomNumberGenerator())
            .InitialVisualOffset == Vector2.Zero, "ordinary drop plans have no visual offset");
        await CheckLanding(Items(box), box.GlobalPosition, box.Origin.GlobalPosition,
            "all cores rebound and settle without hovering");
        Capture("spread");
        Check(Items(box).All(i => InsideRegion(box, i) && Items(box).All(j => i == j ||
            i.GlobalPosition.DistanceTo(j.GlobalPosition) >= box.MinimumSeparation - .01f)),
            "scattered cores stay inside the landing region and separated");
        Check(Items(box).Length==builds.CorePool.Count &&
            Items(box).Select(i=>i.GlobalPosition).Distinct().Count()==builds.CorePool.Count,"bedroom landing");
        var chair = room.GetNode<Node2D>("FurnitureChairOfficeB");
        Check(YSortEnabled && room.YSortEnabled && box.YSortEnabled && EffectiveZ(player) == EffectiveZ(chair)
            && Items(box).All(i => !i.YSortEnabled && EffectiveZ(i.Visual) == EffectiveZ(player)),
            "sort each core at its ground point with player and furniture");
        Check(!Items(box).Any(Outlined), "no outline out of range");
        Check(Items(box).All(i => i.Definition.OrbScene != null &&
            i.Visual.GetChildren().Any(c => c.SceneFilePath == i.Definition.OrbScene.ResourcePath &&
                c.GetNodeOrNull<ColorRect>("Energy")?.Material is ShaderMaterial { Shader: { } shader } &&
                shader.ResourcePath.StartsWith("res://shaders/materials/") &&
                c.GetNodeOrNull<Sprite2D>("Shell")?.Texture is { } shell &&
                shell.ResourcePath.EndsWith(".png") && shell == i.Definition.Icon)),
            "PNG shells and material shader centers");
        Check(box.Box.Frame==4 && !box.CanInteract(player),"open once");
        player.GlobalPosition = box.GlobalPosition + new Vector2(-238,18);
        await Wait(15);
        Check(!box.Outline.Visible && ParcelOutlineColor(box).A == 0, "re-entering cannot highlight opened parcel");
        Capture("revisit");
        CorePickupZone Find(string id) => Items(box).Single(i=>i.Definition.BuildClass==id);
        async Task<InteractionBubblePresenter> Approach(CorePickupZone pickup)
        {
            player.GlobalPosition = pickup.GlobalPosition + new Vector2(0,80);
            await Wait(36);
            var ui = InteractionBubblePresenter.For(player)!;
            Check(ui.Source==pickup && ui.View.IsOpen,"focus "+pickup.Definition.CoreId);
            Check(Items(box).Where(Outlined).SequenceEqual(new[] { pickup }), "outline follows " + pickup.Definition.CoreId);
            return ui;
        }
        var waiter = Find("Waiter");
        player.GlobalPosition = waiter.GlobalPosition.Lerp(Find("Throw").GlobalPosition, .44f);
        await Wait(15);
        Check(Find("Throw").IsInteractionAvailable(player) && Items(box).Where(Outlined).SequenceEqual(new[] { waiter }),
            "only focused core outlined in overlapping ranges");
        player.GlobalPosition = waiter.GlobalPosition + new Vector2(68, -35);
        await Wait(30);
        Capture("behind");
        player.GlobalPosition = waiter.GlobalPosition + new Vector2(68, 80);
        await Wait(12);
        Capture("front");
        var bubble = await Approach(waiter);
        Capture("locked");
        Check(!bubble.TryConfirm(bubble.SessionVersion) && builds.SelectedCore==null,"preview locked");
        var machine = Find("Machine");
        player.GlobalPosition = machine.GlobalPosition + new Vector2(-155, 0);
        await Wait(32);
        Check(Outlined(machine) && !Outlined(waiter), "focus moves between cores");
        Capture("outline");
        player.GlobalPosition = box.GlobalPosition + new Vector2(-885,490);
        await Wait(12);
        Check(!Items(box).Any(Outlined), "leaving clears outline");
        bubble = await Approach(machine);
        Capture("bubble");
        Input.ActionPress(machine.ActionName);
        await Wait(3);
        Input.ActionRelease(machine.ActionName);
        Check(builds.SelectedCore==machine.Definition,"equip via input");
        await Wait(39);
        Check(hud.ExperienceStrip.Visible && hud.ExperienceStrip.Position.X > -10,"experience intro");
        var throwing = Find("Throw");
        var vacant = throwing.GlobalPosition;
        var occupied = new StaticBody2D { Position = vacant, CollisionLayer = 1 };
        occupied.AddChild(new CollisionShape2D { Shape = new CircleShape2D { Radius = 12 } });
        AddChild(occupied);
        bubble = await Approach(throwing);
        var heat = player.EffectController!.GetEffect<MachineCoreEffect>()!;
        var damage = player.AttackDamage;
        heat.AddHeat(80);
        heat.TryReleaseCoreSkill();
        Check(heat.IsBuffActive && player.AttackDamage > damage,"active machine bonus");
        Check(bubble.TryConfirm(bubble.SessionVersion),"swap");
        Check(Mathf.IsEqualApprox(player.AttackDamage, damage),"machine bonus removed");
        await CheckLanding(new[] { Find("Machine") }, player.GlobalPosition, player.ToGlobal(box.SwapOriginOffset),
            "returned core rebounds and settles without hovering");
        Check(player.EffectController!.GetEffect<MachineCoreEffect>()==null &&
            InsideRegion(box, Find("Machine")) && Find("Machine").GlobalPosition.DistanceTo(waiter.GlobalPosition)
            >= box.MinimumSeparation - .01f,"swap stays bounded and separated even with an obstacle");
        occupied.QueueFree();
        Capture("swap");
        var piece = player.EffectController.GetEffect<ThrowCoreEffect>()!.SpawnPieceAt(player.GlobalPosition+new Vector2(-340,200));
        bubble = await Approach(Find("Machine"));
        Check(piece!=null && bubble.TryConfirm(bubble.SessionVersion),"swap back");
        await Wait(65);
        Check(!IsInstanceValid(piece) && player.EffectController.GetEffect<ThrowCoreEffect>()==null,"clean temporary piece");
        hud.DetachActor(player);
        canvas.QueueFree();
        room.QueueFree();
        player.QueueFree();
        await Wait(8);
        player = GD.Load<PackedScene>("res://scenes/actors/characters/main_character.tscn").Instantiate<SamplePlayer>();
        AddChild(player);
        await Wait(4);
        builds.RestoreBuildState(player);
        var restored = player.EffectController!.GetEffect<MachineCoreEffect>();
        builds.RestoreBuildState(player);
        Check(restored != null && player.EffectController.GetEffect<MachineCoreEffect>() == restored,"restore once on new player");
        builds.ClearBuildState();
        Check(player.EffectController.GetEffect<MachineCoreEffect>() == null,"new run cleanup");
        var parent = new Node2D { Position = new(-500,900), Scale = new(1.2f,1.2f) };
        AddChild(parent);
        var second = GD.Load<PackedScene>("res://scenes/builds/CoreParcel.tscn").Instantiate<CoreParcel>();
        second.Name="Alternate";
        parent.AddChild(second);
        var another = GD.Load<PackedScene>("res://scenes/builds/CoreParcel.tscn").Instantiate<CoreParcel>();
        another.Name="Separate";
        another.Position = new(1200,0);
        var extra = new Kuros.Systems.BuildCoreDefinition { CoreId="probe", DisplayName="Extra", Equippable=false };
        builds.CorePool.Add(extra);
        another.Choices.Add(extra);
        parent.AddChild(another);
        ((RectangleShape2D)second.LandingRegion.Shape).Size = new(200,140);
        second.LandingRegion.Rotation = .37f;
        second.Flight = (LootDropPresentation)second.Flight.Duplicate();
        second.Flight.LandingXRange = new(-400, -800);
        second.Flight.LandingYRange = new(-500, -800);
        var obstacle = new StaticBody2D { Position = second.LandingRegion.GlobalPosition, CollisionLayer = 1 };
        obstacle.AddChild(new CollisionShape2D { Shape = new CircleShape2D { Radius = 35 } });
        AddChild(obstacle);
        player.GlobalPosition = second.ToGlobal(new Vector2(-238,18));
        await Wait(12);
        Check(!second.Flight.IsClear(second,second.LandingRegion.GlobalPosition,second.LandingRegion.GlobalPosition),
            "ordinary loot still sees the obstacle");
        second.Interact(player);
        await Wait(78);
        Check(Items(second).Length == 1 && InsideRegion(second, Items(second).Single()) &&
            second.LandingRegion.ToLocal(Items(second).Single().GlobalPosition).IsEqualApprox(new Vector2(-100,-70)),
            "oversize offsets clamped inside rotated region under scaled parent");
        Check(Items(another).Length == 0 && !another.CanInteract(player),"other parcel remains closed");
        Check(second.CanInteract(player) && !second.HasInteractionBubble(player) && !second.AutoOpenBubble &&
            InteractionBubblePresenter.For(player)?.Source != second,"pagination has no parcel bubble");
        var before = Items(second)[0].Definition;
        Input.ActionPress(second.ActionName);
        await Wait(3);
        Input.ActionRelease(second.ActionName);
        Check(Items(second).Single().Definition != before,"next page via interaction key");
        Check(!second.Outline!.Visible && ParcelOutlineColor(second).A == 0, "paging keeps parcel outline disabled");
        obstacle.QueueFree();
        player.GlobalPosition = another.GlobalPosition;
        await Wait(5);
        Check(another.Outline!.IsVisibleInTree() && ParcelOutlineColor(another) == Colors.White,
            "other closed parcel still highlights independently");
        another.Interact(player);
        await Wait(24);
        Check(Items(another).Single().Definition==extra && LootDropMotion.IsInFlight(Items(another).Single()),"custom fourth core and separate pool");
        var fallback = Items(another).Single();
        player.GlobalPosition = another.LandingRegion.GlobalPosition;
        await Wait(55);
        Check(Outlined(fallback) && fallback.Visual.GetChildren().OfType<Sprite2D>().Single().Texture == another.FallbackIcon
            && !Items(second).Any(Outlined), "fallback icon under scaled parent highlights independently");
        player.GlobalPosition = second.ToGlobal(new Vector2(-238,18));
        await Wait(8);
        second.Interact(player);
        Check(Items(second).Any(LootDropMotion.IsInFlight), "page in flight before unload");
        parent.QueueFree();
        await Wait(6);
        builds.CorePool.Remove(extra);
        Check(!IsInstanceValid(second) && builds.SelectedCore==null,"unload in flight");
    }
}
