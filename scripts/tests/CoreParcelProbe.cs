using Godot;
using System;
using System.Linq;
using System.Threading.Tasks;
using Kuros.Builds.BuildCore;
using Kuros.Builds.Replica;
using Kuros.Core;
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
    private static void SaveCapture(Image image, string file)
    {
        var folder = OS.GetEnvironment("KURO_PARCEL_CAPTURE_DIR");
        if (string.IsNullOrWhiteSpace(folder))
            folder = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "Kuros", "parcel-captures");
        else if (!System.IO.Path.IsPathFullyQualified(folder))
            throw new ArgumentException("KURO_PARCEL_CAPTURE_DIR must be an absolute directory");
        var path = System.IO.Path.Combine(System.IO.Directory.CreateDirectory(folder).FullName, file);
        var error = image.SavePng(path);
        if (error != Error.Ok) throw new System.IO.IOException($"Cannot save {path} ({error})");
    }
    private void Capture(string name)
    {
        if (DisplayServer.GetName()=="headless") return;
        RenderingServer.ForceDraw(false);
        using var image = GetViewport().GetTexture().GetImage();
        SaveCapture(image, $"parcel-{name}.png");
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

    private async Task CheckMachineGauge(SamplePlayer player, BattleHUD hud, MachineCoreEffect heat)
    {
        var gauge = hud.CoreDisplay!.MachinePanel!;
        var material = (ShaderMaterial)gauge.Surface.Material;
        float Parameter(string name) => material.GetShaderParameter(name).AsSingle();
        var other = GD.Load<PackedScene>(gauge.SceneFilePath).Instantiate<MachineHeatGauge>();
        Check(other.Surface.Material != material, "different gauges do not share heat animation parameters");
        other.Free();
        float decay = heat.DecayRate;
        heat.DecayRate = 0;
        heat.ConsumeHeat(heat.Heat);
        heat.AddHeat(11);
        await Wait(4);
        Check(gauge.ValueLabel.Text == "11%" && Mathf.IsEqualApprox(Parameter("heat"), .11f)
            && Parameter("ignition") == 0, "low heat shows the real charge");
        float lowAlpha = gauge.Art.Modulate.A;
        Check(lowAlpha is > 0 and < 1 && gauge.ValueLabel.SelfModulate.A == 1
            && !gauge.Art.GetChildren().OfType<ColorRect>().Any(c => c != gauge.Surface),
            "low heat dims only the artwork and has no extra shadow layer");
        Capture("machine-low");
        float wave = Parameter("wave_phase");
        await Wait(6);
        float slow = Mathf.PosMod(Parameter("wave_phase") - wave, Mathf.Tau);
        heat.AddHeat(85);
        await Wait(3);
        wave = Parameter("wave_phase");
        await Wait(6);
        Check(gauge.ValueLabel.Text == "96%" && gauge.Art.Modulate.A > lowAlpha && Parameter("ignition") == 0 && slow > 0
            && Mathf.PosMod(Parameter("wave_phase") - wave, Mathf.Tau) > slow, "hotter waves speed up before ignition");
        Capture("machine-critical");

        heat.AddHeat(4);
        await Wait(11);
        Check(Parameter("ignition") is > 0 and < 1 && Parameter("overclock") == 0, "full heat ignites gradually");
        Capture("machine-igniting");
        await Wait(23);
        Check(Parameter("ignition") == 1 && gauge.ValueLabel.SelfModulate.A == 0 && gauge.Art.Modulate.A == 1,
            "full flame replaces the reading at full opacity");
        Capture("machine-full");

        var camera = GetViewport().GetCamera2D();
        var cameraStart = camera.GlobalPosition;
        var center = GetViewportRect().Size * 0.5f;
        // 瞬移镜头后等待跟随插值完成，避免用途中尚未靠边的画面判定裁剪。
        camera.GlobalPosition = player.GlobalPosition + new Vector2(center.X - 60, 0) / camera.Zoom;
        await Wait(45);
        Check(gauge.Position.X > player.GetGlobalTransformWithCanvas().Origin.X
            && GetViewportRect().Encloses(gauge.GetGlobalRect()), "full gauge flips sides near the left edge");
        camera.GlobalPosition = player.GlobalPosition + new Vector2(0, center.Y - 100) / camera.Zoom;
        await Wait(45);
        Check(gauge.GlobalPosition.Y < 1 && GetViewportRect().Encloses(gauge.Surface.GetGlobalRect()),
            "space for the plume at the top edge");
        Capture("machine-edge");
        camera.GlobalPosition = cameraStart;
        await Wait(48);

        var card = GD.Load<Kuros.Systems.BuildEffectDefinition>("res://resources/builds/BuildMachine_A_010.tres");
        var overclock = card.EffectEntries.Single().InstantiateEffect()!;
        player.ApplyEffect(overclock);
        await Wait(9);
        Check(Parameter("overclock") == 0, "overclock card alone does not recolor full heat");
        var shell = gauge.Art.GetChildren().OfType<Sprite2D>().Single();
        var origin = shell.GlobalPosition;
        var surface = gauge.Surface.GlobalPosition;
        var digits = gauge.ValueLabel.GlobalPosition;
        var panel = gauge.GlobalPosition;
        float phase = Parameter("flame_phase");
        await Wait(18);
        float normalMotion = Mathf.PosMod(Parameter("flame_phase") - phase, Mathf.Tau);
        Check(shell.GlobalPosition.IsEqualApprox(origin), "full heat alone leaves the gauge still");
        phase = Parameter("flame_phase");
        heat.AddHeat(33);
        var offsets = new System.Collections.Generic.HashSet<Vector2I>();
        for (int frame = 0; frame < 18; frame++)
        {
            await Wait(1);
            var shift = shell.GlobalPosition - origin;
            offsets.Add((Vector2I)shift.Round());
            if (!gauge.GlobalPosition.IsEqualApprox(panel) || shift.Length() > 3f ||
                (gauge.Surface.GlobalPosition - surface).DistanceTo(shift) > .01f ||
                (gauge.ValueLabel.GlobalPosition - digits).DistanceTo(shift) > .01f)
                throw new InvalidOperationException("overflow separates the shell, flame and digits or moves the follow anchor");
        }
        Check(offsets.Count >= 3, "overclock shakes the complete gauge in multiple directions");
        Check(Parameter("overclock") == 1 && Parameter("ignition") == 1 && Parameter("flame_phase") != phase
            && gauge.ValueLabel.Text == "133%" && gauge.ValueLabel.SelfModulate.A == 1,
            "overflow changes palette and keeps animated fire, shell and reading aligned");
        Check(Mathf.Abs(Mathf.PosMod(Parameter("flame_phase") - phase, Mathf.Tau) - normalMotion) < .001f,
            "overclock preserves flame speed");
        Capture("machine-overclock");
        var previousZoom = camera.Zoom;
        camera.Zoom = new Vector2(.45f, .45f);
        hud.DetachActor(player);
        Check(!gauge.Visible, "detaching hides the machine HUD");
        hud.AttachActor(player);
        Check(gauge.IsVisibleInTree() && Parameter("overclock") == 1 && Parameter("ignition") == 1,
            "rebinding recovers overflow without replaying ignition");
        heat.ConsumeHeat(32.75f);
        await Wait(2);
        Check(gauge.ValueLabel.Text == "101%" && Parameter("overclock") == 1,
            "fractional overflow remains distinct from full heat");
        heat.ConsumeHeat(.25f);
        await Wait(2);
        // 重绑或移动后，外壳、火焰和读数应回到各自相对于跟随锚点的静止位置。
        Check(gauge.ShakeRoot.Position == Vector2.Zero
            && (shell.GlobalPosition - gauge.GlobalPosition).IsEqualApprox(origin - panel)
            && (gauge.Surface.GlobalPosition - gauge.GlobalPosition).IsEqualApprox(surface - panel)
            && (gauge.ValueLabel.GlobalPosition - gauge.GlobalPosition).IsEqualApprox(digits - panel),
            "leaving overclock immediately recenters the whole gauge");
        camera.Zoom = previousZoom;
        await Wait(8);
        Check(Parameter("overclock") == 0 && Parameter("ignition") == 1, "back at capacity keeps the normal flame");
        heat.SetStatModifier(MachineCoreEffect.HeatStat.MaxHeat, "probe", -20);
        await Wait(10);
        Check(gauge.ValueLabel.Text == "125%" && Parameter("overclock") == 1,
            "100 heat over a modified cap of 80 shows 125 percent");
        heat.RemoveStatModifier(MachineCoreEffect.HeatStat.MaxHeat, "probe");
        player.EffectController!.RemoveEffect(overclock);
        heat.ConsumeHeat(4);
        await Wait(12);
        float cooling = Parameter("ignition");
        heat.AddHeat(4);
        await Wait(5);
        Check(cooling is > 0 and < 1 && Parameter("ignition") > cooling && Parameter("ignition") < 1,
            "reheating reverses a partially retracted flame without restarting it");
        heat.ConsumeHeat(4);
        await Wait(35);
        Check(Parameter("ignition") == 0 && gauge.ValueLabel.SelfModulate.A == 1 && gauge.ValueLabel.Text == "96%",
            "cooling restores the liquid and reading");
        heat.SetStatModifier(MachineCoreEffect.HeatStat.MaxHeat, "probe", -20);
        await Wait(35);
        Check(Parameter("ignition") == 1 && Parameter("overclock") == 0 && gauge.ValueLabel.Text == "100%",
            "ignition follows modified capacity");
        heat.ConsumeHeat(20);
        await Wait(32);
        Check(gauge.ValueLabel.Text == "75%" && Parameter("ignition") == 0, "60 of 80 heat shows 75 percent");
        heat.SetStatModifier(MachineCoreEffect.HeatStat.MaxHeat, "probe", -100);
        await Wait(2);
        Check(gauge.ValueLabel.Text == "0%" && Parameter("ignition") == 0, "zero capacity does not ignite");
        heat.RemoveStatModifier(MachineCoreEffect.HeatStat.MaxHeat, "probe");
        heat.ConsumeHeat(heat.Heat);
        heat.DecayRate = decay;
    }

    // 在已充亮的左侧弧段取样，验证着色器没有覆盖父节点的透明度。
    private void CheckThrowSectorOpacity(ThrowChargeGauge gauge)
    {
        if (DisplayServer.GetName() == "headless") return;
        const float radius = .86f; // 靠近外沿，不受中心方块遮挡。
        var point = gauge.Sector.GetGlobalTransformWithCanvas() * (gauge.Sector.Size * new Vector2(1 - radius, 1) * .5f);
        var tint = gauge.Art.Modulate;
        Color Sample(float opacity)
        {
            gauge.Art.Modulate = new Color(1, 1, 1, opacity);
            RenderingServer.ForceDraw(false);
            using var image = GetViewport().GetTexture().GetImage();
            return image.GetPixelv((Vector2I)(point * (Vector2)image.GetSize() / GetViewportRect().Size));
        }
        var behind = Sample(0);
        var solid = Sample(1);
        var actual = Sample(tint.A);
        var expected = behind.Lerp(solid, tint.A);
        Check(solid.G > solid.R && Mathf.Abs(behind.R - solid.R) > .1f && Mathf.Abs(actual.R - expected.R) < .02f,
            "rendered charge sector follows shell opacity");
    }

    private void CheckThrowGlint(ThrowChargeGauge gauge, string state)
    {
        Check(gauge.Glint.IsVisibleInTree() && gauge.Glint.SelfModulate.A == gauge.Art.Modulate.A,
            $"{state} reflection follows the shell's opacity");
        if (DisplayServer.GetName() == "headless") return;
        RenderingServer.ForceDraw(false);
        using var lit = GetViewport().GetTexture().GetImage();
        gauge.Glint.Hide();
        RenderingServer.ForceDraw(false);
        using var plain = GetViewport().GetTexture().GetImage();
        gauge.Glint.Show();
        var center = gauge.Art.GetGlobalTransformWithCanvas().Origin * (Vector2)lit.GetSize() / GetViewportRect().Size;
        float added = 0;
        for (int y = -11; y <= -7; y++)
        for (int x = -10; x <= -4; x++)
        {
            var pixel = (Vector2I)center + new Vector2I(x, y);
            added += lit.GetPixelv(pixel).R - plain.GetPixelv(pixel).R;
        }
        var lower = (Vector2I)center + new Vector2I(0, 9);
        Check(added > 2 && lit.GetPixelv(lower) == plain.GetPixelv(lower),
            $"{state} glass glint is visible over the upper left and clear of LV");
    }

    // 充到一半时，左右两侧从靠近圆心到外沿都要有充能色差。仅比较外沿无法发现退回细环的情况。
    private void CheckHalfSector(ThrowChargeGauge gauge, string state)
    {
        if (DisplayServer.GetName() == "headless") return;
        var icon = gauge.BlockIcon.Visible ? (CanvasItem)gauge.BlockIcon : gauge.FurnitureIcon;
        icon.Hide();
        RenderingServer.ForceDraw(false);
        using var image = GetViewport().GetTexture().GetImage();
        icon.Show();
        var transform = gauge.Art.GetGlobalTransformWithCanvas();
        float GreenAt(float x)
        {
            var p = transform * new Vector2(x, 0);
            var c = image.GetPixelv((Vector2I)(p * (Vector2)image.GetSize() / GetViewportRect().Size));
            return c.G - c.R;
        }
        Check(GreenAt(-24) > GreenAt(24) + .08f && GreenAt(-60) > GreenAt(60) + .25f,
            $"{state} charge paints a sector from the center to the outer edge");
    }

    // 通过实机画面隔离家具本身，避免把原图的透明边或 LV 文字计入尺寸。
    private async Task CheckHeldPixels(ThrowChargeGauge gauge, string name)
    {
        if (DisplayServer.GetName() == "headless") return;
        var backing = new ColorRect { Size = Vector2.One * 92, Position = gauge.Art.Position - Vector2.One * 46 };
        gauge.AddChild(backing);
        gauge.MoveChild(backing, 0);
        await Wait(2);
        Image Draw()
        {
            RenderingServer.ForceDraw(false);
            using var view = GetViewport().GetTexture().GetImage();
            var center = gauge.Art.GetGlobalTransformWithCanvas().Origin * (Vector2)view.GetSize() / GetViewportRect().Size;
            return view.GetRegion(new Rect2I((Vector2I)center - Vector2I.One * 44, Vector2I.One * 88));
        }
        var pale = new Color("ebe8f7");
        backing.Modulate = pale;
        using var light = Draw();
        SaveCapture(light, $"{name}-light.png");
        backing.Modulate = new Color("282631");
        using var dark = Draw();
        SaveCapture(dark, $"{name}-dark.png");
        gauge.FurnitureIcon.Hide();
        using var empty = Draw();
        // 去掉前景后比较同一块底盘，防止把家具或等级字的遮挡误判成底盘不透景。
        gauge.TierLabel.Hide();
        using var darkPlate = Draw();
        backing.Modulate = pale;
        using var lightPlate = Draw();
        gauge.TierLabel.Show();
        gauge.FurnitureIcon.Show();
        backing.Free();
        var top = darkPlate.GetPixel(44, 38);
        var bottom = darkPlate.GetPixel(44, 51);
        Check(top == lightPlate.GetPixel(44, 38) && bottom == lightPlate.GetPixel(44, 51)
            && top.G > top.R && top.G - bottom.G > .35f && bottom.G < .35f,
            $"{name} has an opaque plate with a light teal face and a dark tier area");
        int bright = 0, ink = 0;
        var bounds = new Rect2I();
        for (int y = 26; y < 52; ++y)
        for (int x = 26; x < 62; ++x)
        {
            float green = dark.GetPixel(x, y).G;
            if (Mathf.Abs(green - empty.GetPixel(x, y).G) < .08f) continue;
            if (green > .65f) bright++;
            if (light.GetPixel(x, y).G < .35f) ink++;
            var pixel = new Rect2I(x, y, 1, 1);
            bounds = bounds.HasArea() ? bounds.Merge(pixel) : pixel;
        }
        Check(bright >= 12 && ink >= 12, $"{name} keeps contrasting edges on both backdrops");
        Check(bounds.Size.X >= 22 && bounds.Size.Y >= 5 && bounds.End.Y <= 50,
            $"{name} fills the slot above LV ({bounds.Size})");
    }

    private async Task CheckThrowGauge(SamplePlayer player, BattleHUD hud)
    {
        var core = player.EffectController!.GetEffect<ThrowCoreEffect>()!;
        var gauge = hud.CoreDisplay!.ThrowPanel!;
        var material = (ShaderMaterial)gauge.Sector.Material;
        float Fill() => material.GetShaderParameter("charge").AsSingle();
        int Segments() => material.GetShaderParameter("segment_count").AsInt32();
        bool OriginalBlock(string name) => !gauge.FurniturePlate.Visible && gauge.BlockIcon.IsVisibleInTree()
            && gauge.BlockIcon.Material == null
            && gauge.BlockIcon.StretchMode == TextureRect.StretchModeEnum.KeepAspectCentered
            && gauge.BlockIcon.Texture == GD.Load<Texture2D>($"res://assets/ui/throw_bar/{name}.png");
        var other = GD.Load<PackedScene>(gauge.SceneFilePath).Instantiate<ThrowChargeGauge>();
        Check(other.Sector.Material != material && other.FurnitureIcon.Material != gauge.FurnitureIcon.Material,
            "throw charge and furniture outline materials belong to their own gauge");
        other.Free();
        Check(OriginalBlock("方块") && !gauge.TierLabel.Visible && !gauge.Art.IsAncestorOf(gauge.BlockIcon)
            && gauge.Art.IsAncestorOf(gauge.Sector) && gauge.Art.Modulate.A == 1 && Fill() == 1 && Segments() == 1,
            "throw starts full with the original unmasked block independent from the sector");
        Capture("throw-full");
        CheckThrowGlint(gauge, "full block");
        var inventory = player.InventoryComponent!;
        foreach (string id in new[] { "D_Drone", "B_CautionTape_side" })
        {
            var item = GD.Load<Kuros.Items.ItemDefinition>($"res://resources/items/Furniture_{id}.tres");
            Check(gauge.FurnitureBounds.Regions.ContainsKey(item.Icon!.ResourcePath), $"{id} has precomputed visible bounds");
            Check(inventory.AddItemSmart(item, 1, player, recordAcquisition: false) == 1, $"pick up {id}");
            await Wait(4);
            Check(player.LeftHandItem == item && gauge.FurnitureIcon.Texture == item.Icon && gauge.TierLabel.Text == "LV1"
                && gauge.FurniturePlate.IsVisibleInTree() && gauge.FurnitureIcon.IsVisibleInTree()
                && gauge.TierLabel.IsVisibleInTree() && !gauge.BlockIcon.Visible
                && material.GetShaderParameter("holding_furniture").AsBool(),
                $"held {id} uses its original icon above the tier inside the charge sector");
            Capture($"throw-{id}");
            CheckThrowGlint(gauge, id);
            await CheckHeldPixels(gauge, id);
            inventory.ClearFurnitureSlot(player);
            await Wait(4);
            Check(OriginalBlock("方块") && !gauge.TierLabel.Visible && Fill() == 1
                && !material.GetShaderParameter("holding_furniture").AsBool(), $"putting down {id} restores the block");
        }
        Input.ActionPress(InputActions.CoreSkill);
        await Wait(3);
        Input.ActionRelease(InputActions.CoreSkill);
        await Wait(5);
        Check(core.ReadyCharges == 0 && Fill() is > 0 and < .05f && gauge.BlockIcon.SelfModulate.A == .5f
            && Mathf.IsEqualApprox(gauge.Art.Modulate.A, .72f), "throw input spends a charge and dims block and shell separately");
        Capture("throw-spent");
        CheckThrowGlint(gauge, "spent block");

        var sofa = GD.Load<Kuros.Items.ItemDefinition>("res://resources/items/Furniture_A_SofaB.tres");
        Check(inventory.AddItemSmart(sofa, 1, player, recordAcquisition: false) == 1, "pick up sofa while recharging");
        await Wait(4);
        Check(player.LeftHandItem == sofa && !gauge.BlockIcon.Visible && gauge.FurnitureIcon.IsVisibleInTree()
            && gauge.FurnitureIcon.Texture == sofa.Icon && gauge.FurnitureIcon.SelfModulate.A == 1
            && gauge.FurniturePlate.IsVisibleInTree() && !gauge.Art.IsAncestorOf(gauge.FurniturePlate)
            && !gauge.Art.IsAncestorOf(gauge.FurnitureIcon) && gauge.TierLabel.IsVisibleInTree()
            && gauge.TierLabel.Text == "LV3" && gauge.Art.Modulate.A < 1, "held furniture and level stay bright in a dim shell");
        Capture("throw-sofa");
        await CheckHeldPixels(gauge, "A_SofaB");
        core.ReduceRecharge((.5f - core.ChargingProgress) * core.EffectiveChargeCooldown);
        await Wait(2);
        Capture("throw-held-half");
        CheckHalfSector(gauge, "furniture");
        inventory.ClearFurnitureSlot(player);
        await Wait(4);
        Check(OriginalBlock("方块") && gauge.BlockIcon.SelfModulate.A == .5f && !gauge.FurnitureIcon.Visible
            && !gauge.TierLabel.Visible, "releasing furniture restores the depleted block");
        core.ReduceRecharge((.80f - core.ChargingProgress) * core.EffectiveChargeCooldown);
        await Wait(3);
        Check(Fill() is > .79f and < .82f && gauge.Art.Modulate.A is > .85f and < .89f
            && gauge.BlockIcon.SelfModulate.A == .5f, "near-ready shell brightens before the block is usable");
        CheckThrowSectorOpacity(gauge);
        Capture("throw-charging");
        core.ReduceRecharge(core.EffectiveChargeCooldown);
        await Wait(2);
        Check(core.ReadyCharges == 1 && Fill() == 1 && gauge.Art.Modulate.A == 1
            && gauge.BlockIcon.SelfModulate.A == 1, "full recharge restores both layers");

        var expand = GD.Load<Kuros.Systems.BuildEffectDefinition>("res://resources/builds/BuildThrow_A_001.tres")
            .EffectEntries.Single().InstantiateEffect()!;
        player.ApplyEffect(expand);
        await Wait(2);
        Check(Segments() == 2 && Fill() is >= .5f and < .52f, "first expansion splits one ready charge into two sectors");
        CheckHalfSector(gauge, "two-slot");
        Capture("throw-two");
        expand.Refresh();
        core.ReduceRecharge(.5f * core.EffectiveChargeCooldown);
        await Wait(3);
        Check(Segments() == 3 && Fill() is > .49f and < .52f && Mathf.IsEqualApprox(gauge.Art.Modulate.A, .72f)
            && gauge.BlockIcon.SelfModulate.A == 1, "one usable charge lights the block while the three-slot sector stays dim");
        Capture("throw-three");
        CheckHalfSector(gauge, "three-slot");
        var upgrade = GD.Load<Kuros.Systems.BuildEffectDefinition>("res://resources/builds/BuildThrow_A_006.tres")
            .EffectEntries.Single().InstantiateEffect()!;
        player.ApplyEffect(upgrade);
        await Wait(3);
        Check(OriginalBlock("方块+") && !gauge.TierLabel.Visible, "first data upgrade uses original plus block");
        upgrade.Refresh();
        expand.Refresh();
        await Wait(3);
        Check(OriginalBlock("方块++") && Segments() == 4 && !gauge.TierLabel.Visible,
            "second data upgrade uses original double-plus block with four slots");
        Capture("throw-four");
        hud.DetachActor(player);
        Check(!gauge.Visible, "detaching hides throw gauge");
        hud.AttachActor(player);
        Check(OriginalBlock("方块++") && Segments() == 4 && Fill() < .5f, "late binding recovers throw charge and upgrade");
        player.EffectController.RemoveEffect(upgrade);
        player.EffectController.RemoveEffect(expand);
        await Wait(3);
        Check(OriginalBlock("方块") && Segments() == 1 && Fill() == 1, "removing throw cards restores the base gauge");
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
        var replica = Find("Replica");
        Check(replica.Definition.Equippable && replica.Definition.CoreId == "ReplicaCore"
            && replica.Definition.OrbScene?.ResourcePath == "res://scenes/builds/orbs/ReplicaOrb.tscn"
            && !builds.CorePool.Any(c => c.CoreId == "WaiterCore"), "replica replaces the locked core in the parcel");
        player.GlobalPosition = replica.GlobalPosition.Lerp(Find("Throw").GlobalPosition, .44f);
        await Wait(15);
        Check(Find("Throw").IsInteractionAvailable(player) && Items(box).Where(Outlined).SequenceEqual(new[] { replica }),
            "only focused core outlined in overlapping ranges");
        player.GlobalPosition = replica.GlobalPosition + new Vector2(68, -35);
        await Wait(30);
        Capture("behind");
        player.GlobalPosition = replica.GlobalPosition + new Vector2(68, 80);
        await Wait(12);
        Capture("front");
        var bubble = await Approach(replica);
        Capture("replica-preview");
        var machine = Find("Machine");
        player.GlobalPosition = machine.GlobalPosition + new Vector2(-155, 0);
        await Wait(32);
        Check(Outlined(machine) && !Outlined(replica), "focus moves between cores");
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
        var gauge = hud.CoreDisplay!.MachinePanel!;
        Check(gauge.FindChildren("*", "Sprite2D", true, false).OfType<Sprite2D>()
            .Any(s => s.IsVisibleInTree() && s.Texture == builds.SelectedCore!.Icon), "machine HUD shows equipped shell");
        player.GlobalPosition = room.ToGlobal(new(-280, -140));
        await Wait(50);
        var heat = player.EffectController!.GetEffect<MachineCoreEffect>()!;
        await CheckMachineGauge(player, hud, heat);
        var throwing = Find("Throw");
        var vacant = throwing.GlobalPosition;
        var occupied = new StaticBody2D { Position = vacant, CollisionLayer = 1 };
        occupied.AddChild(new CollisionShape2D { Shape = new CircleShape2D { Radius = 12 } });
        AddChild(occupied);
        bubble = await Approach(throwing);
        var damage = player.AttackDamage;
        heat.AddHeat(80);
        heat.TryReleaseCoreSkill();
        Check(heat.IsBuffActive && player.AttackDamage > damage,"active machine bonus");
        Check(bubble.TryConfirm(bubble.SessionVersion),"swap");
        Check(!gauge.Visible && hud.CoreDisplay.ThrowPanel!.Visible, "throw HUD replaces the machine gauge");
        Check(Mathf.IsEqualApprox(player.AttackDamage, damage),"machine bonus removed");
        await CheckLanding(new[] { Find("Machine") }, player.GlobalPosition, player.ToGlobal(box.SwapOriginOffset),
            "returned core rebounds and settles without hovering");
        Check(player.EffectController!.GetEffect<MachineCoreEffect>()==null &&
            InsideRegion(box, Find("Machine")) && Find("Machine").GlobalPosition.DistanceTo(replica.GlobalPosition)
            >= box.MinimumSeparation - .01f,"swap stays bounded and separated even with an obstacle");
        occupied.QueueFree();
        Capture("swap");
        Check(hud.CoreDisplay.ThrowPanel!.FindChildren("*", "Sprite2D", true, false).OfType<Sprite2D>()
            .Any(s => s.IsVisibleInTree() && s.Texture == builds.SelectedCore!.Icon), "throw HUD uses equipped shell");
        player.GlobalPosition = room.ToGlobal(new(-280, -140));
        await Wait(50);
        await CheckThrowGauge(player, hud);
        var piece = player.EffectController.GetEffect<ThrowCoreEffect>()!.SpawnPieceAt(player.GlobalPosition+new Vector2(-340,200));
        bubble = await Approach(Find("Machine"));
        Check(piece!=null && bubble.TryConfirm(bubble.SessionVersion),"swap back");
        await Wait(65);
        Check(!IsInstanceValid(piece) && player.EffectController.GetEffect<ThrowCoreEffect>()==null,"clean temporary piece");
        await Approach(replica);
        var selected = replica.Definition;
        Input.ActionPress(replica.ActionName);
        await Wait(3);
        Input.ActionRelease(replica.ActionName);
        var display = hud.CoreDisplay!;
        var core = player.EffectController.GetEffect<ReplicaCoreEffect>()!;
        var panel = display.ReplicaPanel!;
        var disk = (ShaderMaterial)panel.Disk.Material;
        int Portrait() => disk.GetShaderParameter("portrait_index").AsInt32();
        float Scan() => disk.GetShaderParameter("scan_progress").AsSingle();
        bool BatteryOnly() => panel.Percent.IsVisibleInTree()
            && panel.Percent.Text == $"{Mathf.CeilToInt(core.Battery * 100f)}%"
            && panel.FindChildren("*", "Label", true, false).Count == 1;
        bool Deployed() => disk.GetShaderParameter("deployed").AsBool();
        Check(builds.SelectedCore == selected && IsInstanceValid(core) && panel.IsVisibleInTree()
            && !display.MachinePanel!.Visible && !display.ThrowPanel!.Visible, "equip replica via interaction input");

        // 远离散落的核心，避免交互气泡挡住仪表。选取卧室中央的地面。
        player.GlobalPosition = room.ToGlobal(new(-280, -140));
        await Wait(65);
        Check(panel.Disk.IsVisibleInTree() && Portrait() == 0 && Scan() == -1 && BatteryOnly() && !Deployed()
            && !panel.FindChildren("*", "ProgressBar", true, false).Any(), "idle replica uses a portrait and battery only");
        Capture("replica-idle");
        core.VirtualCursor = player.GetCanvasTransform() * (player.GlobalPosition + Vector2.Up * 240);
        async Task CorePress(int frames)
        {
            Input.ActionPress(InputActions.CoreSkill);
            await Wait(frames);
            Input.ActionRelease(InputActions.CoreSkill);
            await Wait(5);
        }
        await CorePress(3);
        await Wait(32);
        var twin = core.Projection;
        Check(core.Deployed && twin != null && twin != player && twin is not SampleEnemy
            && core.Battery is > 0 and < 1 && BatteryOnly() && Portrait() == 0 && Scan() == -1
            && Deployed() && disk.GetShaderParameter("deployed_opacity").AsSingle() is > 0 and < 1,
            "short press deploys self with a translucent icon and a live battery display");
        Capture("replica-self");
        float residual = core.Battery;
        await CorePress(3);
        Check(!core.Deployed && !Deployed() && !IsInstanceValid(twin) && core.Battery > residual && core.Battery < 1,
            "recall removes the projection and starts recharging from residual power");

        var guard = GD.Load<PackedScene>("res://scenes/actors/characters/Enemy_Normal_guard3.tscn").Instantiate<SampleEnemy>();
        guard.GrantsScore = false;
        guard.LootTable = null;
        guard.Position = ToLocal(player.GlobalPosition + Vector2.Right * (core.ScanRange * .8f));
        AddChild(guard);
        var guardModel = core.Catalog!.Find(guard)!;
        guard.TakeDamage(guard.MaxHealth, player.GlobalPosition, player);
        for (int i = 0; i < 180 && !core.CanScan; i++) await Wait(1);
        await Wait(12);
        var marker = GetChildren().OfType<ReplicaScanMarker>().Single();
        var projection = (ShaderMaterial)marker.Material;
        Vector4 ScanState() => projection.GetShaderParameter("scan_state").AsVector4();
        Check(core.CanScan && marker.IsVisibleInTree() && marker.Model == guardModel && ScanState().W > .9f
            && ScanState().Z == -1 && Portrait() == 0 && Scan() == -1 && BatteryOnly(),
            "only the nearby marker highlights its sample before scanning");
        Capture("replica-focused");
        Input.ActionPress(InputActions.CoreSkill);
        await Wait(25);
        Check(core.ScanProgress is > 0 and < 1 && Mathf.Abs(ScanState().Z - core.ScanProgress) < .05f
            && Mathf.Abs(Scan() - core.ScanProgress) < .05f && Portrait() == guardModel.PortraitIndex
            && guardModel.PortraitIndex > 0 && BatteryOnly(), "held input advances ground scan and portrait reveal");
        Capture("replica-scan");
        await Wait(35);
        Input.ActionRelease(InputActions.CoreSkill);
        await Wait(5);
        Check(core.SampleLabel == guardModel.Label && Portrait() == guardModel.PortraitIndex
            && Scan() == -1 && !IsInstanceValid(marker) && BatteryOnly(), "completed scan stores portrait and removes marker");
        Capture("replica-saved");
        hud.DetachActor(player);
        Check(!panel.Visible, "detaching hides the replica HUD");
        hud.AttachActor(player);
        await Wait(2);
        Check(panel.IsVisibleInTree() && Portrait() == guardModel.PortraitIndex && BatteryOnly(),
            "late HUD binding recovers the equipped core and sample");
        await CorePress(45);
        var ally = core.Projection;
        Check(core.Deployed && ally is SampleEnemy { CombatProfile: not null }
            && core.ActiveLabel == core.SampleLabel && Portrait() == guardModel.PortraitIndex && BatteryOnly()
            && Deployed(), "long press calls the recorded guard and dims its portrait");
        Capture("replica-guard");
        bubble = await Approach(Find("Machine"));
        Check(bubble.TryConfirm(bubble.SessionVersion), "swap away from replica while deployed");
        await Wait(65);
        Check(!IsInstanceValid(ally) && !panel.Visible && display.MachinePanel!.Visible
            && player.EffectController.GetEffect<ReplicaCoreEffect>() == null && Find("Replica").Definition == selected,
            "swap recalls the guard, switches the HUD and returns the same replica core");
        Capture("replica-swapped");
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
        // 单件也会飞到最远格，区域中心可能在交互圈外。按本次飞行的真实目标接近。
        var landing = fallback.GetChildren().OfType<LootDropMotion>().Single().Plan.Target;
        player.GlobalPosition = landing + new Vector2(0, 80);
        camera.GlobalPosition = landing;
        await Wait(55);
        Check(fallback.GlobalPosition.IsEqualApprox(landing) && fallback.IsInteractionAvailable(player),
            "custom core landed and player reached its actual interaction range");
        Check(Outlined(fallback) && fallback.Visual.GetChildren().OfType<Sprite2D>().Single().Texture == another.FallbackIcon
            && !Items(second).Any(Outlined), "fallback icon under scaled parent highlights independently");
        await Wait(36);
        var preview = InteractionBubblePresenter.For(player)!;
        Check(preview.Source == fallback && preview.View.IsOpen && !preview.TryConfirm(preview.SessionVersion)
            && builds.SelectedCore == null, "independent locked preview cannot equip");
        Capture("locked");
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
