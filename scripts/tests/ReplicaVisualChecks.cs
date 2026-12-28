using System.Linq;
using System.Threading.Tasks;
using Godot;
using Kuros.Builds.BuildCore;
using Kuros.Builds.Replica;
using Kuros.Fx;
using Kuros.Items;
using Kuros.Systems.Inventory;

public partial class ReplicaCoreProbe
{
    private async Task VisualChecks(Node2D room, Node2D other, SamplePlayer player, ReplicaCoreEffect core)
    {
        var yui = GD.Load<PackedScene>("res://resources/effects/YuiHologram.tscn").Instantiate<YuiHologram>();
        yui.Position = other.ToLocal(new Vector2(-680, 0));
        yui.Scale = new Vector2(-.33f, .33f);
        yui.HitInterval = .55f;
        other.AddChild(yui);
        Check(yui.Profile == core.Hologram && Mathf.IsEqualApprox(yui.HitInterval, .55f)
              && Mathf.IsEqualApprox(core.Hologram!.HitInterval, .35f), "decoy overrides leave the shared profile untouched");
        var surface = yui.Projection!.Get("normal_material").As<ShaderMaterial>();
        var reference = (ShaderMaterial)yui.Material;
        var native = player.VisualGroup!.Material;
        var bar = new InventoryContainer { SlotCount = player.InventoryComponent!.GetUnlockedWeaponSlots() };
        room.AddChild(bar);
        player.InventoryComponent.SetQuickBar(bar);
        player.ConnectQuickBarSignals();
        bar.SetStack(0, new InventoryItemStack(GD.Load<ItemDefinition>("res://resources/items/Weapon_Stab_LaserPointer.tres"), 1));
        player.TrySwitchQuickBarSlot(0);
        await Frames(8);
        await Key();
        var twin = (PlayerReplica)core.Projection!;
        // 鼠标落点由基础用例验证。横向排开以便逐帧比较 Yui、玩家原件和两个投影。
        twin.GlobalPosition = player.GlobalPosition + Vector2.Right * 630;
        var group = twin.VisualGroup!;
        var mat = (ShaderMaterial)group.Material;
        float Value(string parameter) => mat.GetShaderParameter(parameter).AsSingle();
        Check(mat.Shader == reference.Shader && mat != reference && Value("reveal") is > 0 and < 1,
            "player hologram forms with independent composite");
        Check(twin.ResolveSpineSprite()!.Get("normal_material").As<ShaderMaterial>() == surface &&
            twin.Weapon is { Visible: true } weapon && weapon.Material == surface && player.VisualGroup.Material == native,
            "player pose and weapon share the hologram surface only on the replica");
        await Frames(6);
        Capture("holo-form");
        await Frames(16);
        Check(Mathf.IsEqualApprox(Value("reveal"), 1) && Mathf.IsEqualApprox(group.SelfModulate.A, .65f),
            "player hologram completes at configured alpha");
        Capture("holo-player");
        HologramVisualEffect.PlayHit(twin);
        await Frames(4);
        Check(Value("disruption") is > 0 and < 1 && reference.GetShaderParameter("disruption").AsSingle() == 1,
            "only struck replica splits");
        Capture("holo-hit");
        HologramVisualEffect.PlayHit(twin);
        await Frames(12);
        Check(Value("disruption") == 1, "repeat does not extend disruption");
        core.State.Battery = .29f;
        await Frames(4);
        float pulse = Value("warning_pulse");
        await Frames(8);
        Check(!Mathf.IsEqualApprox(pulse, Value("warning_pulse")), "low battery pulses");
        core.State.Battery = .095f;
        await Frames(5);
        Check(group.Hologram is { IsUrgent: true }, "critical battery accelerates pulse");
        Capture("holo-low");
        await Key();
        HologramAfterimage? Remnant() => room.GetChildren().OfType<HologramAfterimage>().SingleOrDefault();
        Check(!IsInstanceValid(twin) && Remnant() is { } ghost &&
            !ghost.FindChildren("*", "", true, false).OfType<CollisionObject2D>().Any(), "recall leaves only a collision-free pose");
        Capture("holo-recall");
        await Frames(20);
        Check(Remnant() == null, "recall afterimage released");
        foreach (var model in core.Catalog!.Models)
        {
            core.State.Battery = 1;
            core.State.Sample = model;
            await Key(32);
            var enemy = (SampleEnemy)core.Projection!;
            enemy.GlobalPosition = player.GlobalPosition + Vector2.Right * 630;
            var fx = (ShaderMaterial)enemy.VisualGroup!.Material;
            Check(fx.Shader == reference.Shader && fx != reference &&
                enemy.ResolveSpineSprite()!.Get("normal_material").As<ShaderMaterial>() == surface,
                model.Label + " receives common hologram");
            await Frames(12);
            if (model == core.Catalog.Models[0])
            {
                Capture("holo-enemy");
                HologramVisualEffect.PlayHit(enemy);
                await Frames(4);
                Check(fx.GetShaderParameter("disruption").AsSingle() is > 0 and < 1 &&
                    reference.GetShaderParameter("disruption").AsSingle() == 1, "enemy disruption local to replica");
                Capture("holo-enemy-hit");
            }
            core.State.Battery = .0001f;
            await Frames(3);
            Check(!IsInstanceValid(enemy) && core.Exhausted && Remnant() != null, model.Label + " exhausts with visual only");
            if (model == core.Catalog.Models[0]) Capture("holo-exhausted");
            await Frames(17);
            Check(Remnant() == null, model.Label + " released");
        }
        yui.QueueFree();
    }
}
