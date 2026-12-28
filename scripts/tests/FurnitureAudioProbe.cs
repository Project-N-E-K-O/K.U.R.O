using System.Linq;
using System.Threading.Tasks;
using Godot;
using Kuros.Actors.Heroes;
using Kuros.Core;
using Kuros.Items;
using Kuros.Items.World;
using Kuros.Scenes;

namespace Kuros.Tests;

public partial class AudioProbe
{
    private async Task CheckFurnitureSounds()
    {
        await WaitForAudio(() => _audio.ActiveCount == 0, 3000);
        var world = new Node2D { Name = "World", YSortEnabled = true, Position = new(72, 95) };
        AddChild(world);
        world.AddChild(new RoomScope2D { Bounds = new(-1900, -750, 3800, 1500) });
        var player = GD.Load<PackedScene>("res://scenes/actors/characters/main_character.tscn").Instantiate<SamplePlayer>();
        world.AddChild(player);
        await Frames(6);

        RigidBodyWorldItemEntity Spawn(string scene, Vector2 point)
        {
            var item = GD.Load<PackedScene>($"res://scenes/items/{scene}.tscn").Instantiate<RigidBodyWorldItemEntity>();
            item.ItemDefinition = (ItemDefinition)item.ItemDefinition!.Duplicate();
            item.ItemDefinition.EffectEntries = new(); // 去掉物品掉落和相机震动，保留正式材质。
            item.ThrowFeedbackEnabled = false;
            item.Position = point;
            world.AddChild(item);
            return item;
        }

        AudioStreamPlayer2D[] Voices(string id)
        {
            var cue = _audio.CueLibrary!.GetCue(id)!;
            return _audio.GetChildren().OfType<AudioStreamPlayer2D>()
                .Where(p => p.Stream != null && (p.Stream == cue.Stream || cue.Variants.Contains(p.Stream))).ToArray();
        }

        // 放置、受击和落地共享接触音组，播放结束与该组限流到期是两个独立条件。
        Task WaitForContact(string id)
        {
            var cue = _audio.CueLibrary!.GetCue(id)!;
            ulong until = Time.GetTicksMsec() + (ulong)Mathf.CeilToInt(cue.MinIntervalSeconds * 1000);
            return WaitForAudio(() => _audio.ActiveCount == 0 && Time.GetTicksMsec() >= until, 3000);
        }

        var chair = Spawn("Furniture_B_chairA", new(-200, 0));
        var wood = chair.ItemDefinition!.FurnitureAudio!;
        // 独立副本避免影响场内其他同材质家具。循环会由 AudioManager 复制 WAV。
        var flight = (FurnitureAudioProfile)wood.Duplicate();
        flight.Throw = Sample("probe.furniture.throw");
        flight.Travel = Sample("probe.furniture.travel");
        flight.Travel.Loop = flight.Travel.FollowSource = true;
        chair.ItemDefinition.FurnitureAudio = flight;
        AudioStreamPlayer2D[] Loops() => _audio.GetChildren().OfType<AudioStreamPlayer2D>()
            .Where(p => p.Stream is AudioStreamWav { LoopMode: AudioStreamWav.LoopModeEnum.Forward }).ToArray();
        int Releases() => _audio.GetChildren().OfType<AudioStreamPlayer2D>().Count(p => p.Stream == flight.Throw.Stream);
        Check(wood.Pickup == _audio.CueLibrary!.GetCue("furniture.wood.pickup")
            && wood.SmallPitch > wood.MediumPitch && wood.MediumPitch > wood.LargePitch,
            "wooden chair shares the library and weight controls pitch");
        Check(chair.TryPickupByActor(player) && !chair.TryPickupByActor(player)
            && Voices("furniture.wood.pickup").Length == 1, "one pickup sound for a successful furniture transfer");
        var interaction = player.GetChildren().OfType<PlayerItemInteractionComponent>().Single();
        Check(interaction.TryPlaceHeldItem() && Voices("furniture.wood.land").Length == 1,
            "manually placing furniture plays its landing cue");
        Check(Releases() == 0 && Loops().Length == 0, "placing an item never starts its throw or flight sounds");
        await WaitForContact("furniture.wood.land");

        var sofa = Spawn("Furniture_B_sofaA", new(-900, -240));
        sofa.TakeDamage(1);
        sofa.TakeDamage(1);
        Check(Voices("furniture.soft.impact").Length == 1 && Voices("furniture.soft.break").Length == 0,
            "damage cooldown suppresses duplicate cushion impacts");
        await WaitForContact("furniture.soft.impact");

        // 以脚本推进一次真实投掷，关掉自动积分，避免刚体在断言前已反弹或销毁。
        RigidBody2D Launch(RigidBodyWorldItemEntity item)
        {
            item.SetPhysicsProcess(false);
            item.ApplyThrowImpulse(Vector2.Right * 400);
            var body = item.GetNode<RigidBody2D>(item.RigidBodyPath);
            body.Freeze = true;
            return body;
        }
        var cart = Spawn("Furniture_B_luggageCartA", new(500, 360));
        var cartBody = Launch(cart);
        Check(Voices("furniture.toss.throw").Length == 1 && Loops().Length == 0,
            "cart release plays one toss before the first ground projection");
        // 水平按速度乘 delta 积分，推进精确的档位时长，防止超出房间边界。
        var halfFlight = cart.ItemDefinition!.GetEffectiveThrowDuration(cart.Modifiers) * .5;
        cart._PhysicsProcess(halfFlight);
        Check(cart.ItemDefinition.FurnitureAudio!.Travel == _audio.CueLibrary!.GetCue("furniture.wheel.travel")
            && Voices("furniture.toss.throw").Length == 1 && Loops().Length == 1,
            "the moving cart starts the wheel loop without replaying its toss");
        cart._PhysicsProcess(halfFlight);
        var landing = Voices("furniture.metal.land");
        Check(landing.Length == 1 && landing[0].GlobalPosition.IsEqualApprox(cartBody.GlobalPosition)
            && !landing[0].GlobalPosition.IsEqualApprox(cart.GlobalPosition), "metal cart lands at the moved body, not the throw origin");
        await WaitForContact("furniture.metal.land");
        Check(Loops().Length == 0, "the cart stops rolling on landing");

        var pot = Spawn("Furniture_B_plantA", new(710, -270));
        pot.RequestDestroy();
        pot.RequestDestroy();
        Check(Voices("furniture.ceramic.break").Length == 1 && Voices("furniture.metal.break").Length == 0,
            "breaking a plant pot once overrides its shared material without a duplicate break");
        await WaitForContact("furniture.ceramic.break");

        var flying = Spawn("Furniture_B_chairA", new(-1250, 260));
        flying.Name = "AlternateFlightSource";
        flying.OverrideThrowDistance = 460;
        flying.ItemDefinition!.FurnitureAudio = flight;
        flying.LandingOffsetYDelta = 80;
        var body = Launch(flying);
        var duration = flying.ItemDefinition.GetEffectiveThrowDuration(flying.Modifiers);
        Check(Releases() == 1, "armed furniture throw plays exactly one release");
        flying._PhysicsProcess(duration * .25);
        var loop = Loops().Single();
        var firstPoint = new Vector2(body.GlobalPosition.X, flying.GlobalPosition.Y + 20);
        Check(loop.GlobalPosition.IsEqualApprox(firstPoint), "flight voice starts at the moving projection");
        flying._PhysicsProcess(duration * .25);
        _audio._Process(0);
        Check(Loops().Single() == loop && loop.GlobalPosition.IsEqualApprox(new(body.GlobalPosition.X, flying.GlobalPosition.Y + 40))
            && !firstPoint.IsEqualApprox(loop.GlobalPosition), "the same loop follows horizontal and depth motion");
        flying._PhysicsProcess(duration * .5);
        Check(Loops().Length == 0 && Voices("furniture.wood.land").Length == 1,
            "first ground contact releases the loop before the landing sound");
        await WaitForContact("furniture.wood.land");

        var thrown = Spawn("Furniture_B_chairA", new(500, -400));
        thrown.ItemDefinition!.FurnitureAudio = flight;
        thrown.Modifiers = ThrowableModifiers.None with { TierShift = 2 };
        var thrownBody = Launch(thrown);
        thrown._PhysicsProcess(1.0 / 120);
        Check(Loops().Length == 1, "a second launch owns its own flight loop");
        var start = thrownBody.GlobalPosition;
        thrown.Modifiers = ThrowableModifiers.None;
        var wall = new StaticBody2D { Name = "CustomBoundary", CollisionLayer = 1, CollisionMask = 0 };
        wall.AddChild(new CollisionShape2D { Shape = new RectangleShape2D { Size = new(10, 500) } });
        world.AddChild(wall);
        wall.GlobalPosition = start + Vector2.Right * 25;
        wall.AddToGroup(ThrowWallCollision.GroupName);
        await ToSignal(GetTree(), SceneTree.SignalName.PhysicsFrame);
        await Frames(2);
        thrown._PhysicsProcess(1.0 / 60);
        Check(Loops().Length == 0 && !thrown.InThrowFlight, "wall contact stops the loop before bounce");
        var contact = Voices("furniture.wood.impact");
        Check(contact.Length == 1 && Mathf.IsEqualApprox(contact[0].GlobalPosition.Y, thrown.GlobalPosition.Y)
            && contact[0].PitchScale <= (wood.Impact!.PitchScale + wood.Impact.PitchJitter) * wood.LargePitch,
            "wall impact uses the ground row and the effective launch tier");

        var arcade = Spawn("Furniture_C_arcadeMachineA", new(-600, 410));
        arcade.RequestDestroy();
        arcade.RequestDestroy();
        Check(Voices("furniture.device.break").Length == 1 && Voices("furniture.arcade").Length == 1,
            "one device break and one arcade accent despite repeated destruction");
        RigidBodyWorldItemEntity BeginFlight(Vector2 position)
        {
            var source = Spawn("Furniture_B_chairA", position);
            source.ItemDefinition!.FurnitureAudio = flight;
            Launch(source);
            source._PhysicsProcess(1.0 / 120);
            return source;
        }
        var interrupted = BeginFlight(new(-1150, -510));
        var other = BeginFlight(new(-610, -510));
        Check(Loops().Length == 2, "two identical items have independent flight sounds");
        interrupted.TriggerDestruction();
        var otherBody = other.GetNode<RigidBody2D>(other.RigidBodyPath);
        Check(Mathf.IsEqualApprox(Loops().Single().GlobalPosition.X, otherBody.GlobalPosition.X),
            "destruction stops only the interrupted flight");
        world.QueueFree();
        await Frames(4);
        Check(_audio.ActiveCount == 0, "unloading the furniture room releases its voices");
    }
}
