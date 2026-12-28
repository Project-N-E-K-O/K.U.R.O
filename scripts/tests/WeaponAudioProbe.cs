using System.Linq;
using System.Threading.Tasks;
using Godot;
using Kuros.Actors.Heroes;
using Kuros.Actors.Heroes.States;
using Kuros.Audio;
using Kuros.Fx;
using Kuros.Items;
using Kuros.Systems.Inventory;

namespace Kuros.Tests;

public partial class AudioProbe
{
    private async Task CheckWeaponSounds()
    {
        static ItemDefinition Load(string file) =>
            GD.Load<ItemDefinition>($"res://resources/items/Weapon_{file}.tres");
        static ItemDefinition WithSounds(ItemDefinition item, WeaponSoundProfile? sounds = null)
        {
            var copy = (ItemDefinition)item.Duplicate();
            copy.WeaponAudio = sounds;
            return copy;
        }
        AudioCue Cue(string name) => _audio.CueLibrary!.GetCue($"weapon.{name}")!;
        AudioStreamPlayer2D[] Voices(AudioCue cue) => _audio.GetChildren().OfType<AudioStreamPlayer2D>()
            .Where(p => p.Stream != null && (p.Stream == cue.Stream || cue.Variants.Contains(p.Stream))).ToArray();

        var profile = _audio.Weapons!;
        var disco = Load("Brawl_DiscoBall");
        var spike = Load("Throw_MetalSpike");
        var boomerang = Load("Throw_Boomerang");
        var bread = Load("Slash_Baguette");
        var umbrella = Load("Stab_umbrella");
        Check(profile.ResolveSwing(null) == Cue("unarmed") && profile.ResolveSwing(WithSounds(disco)) == Cue("brawl")
            && profile.ResolveSwing(WithSounds(bread)) == Cue("slash")
            && profile.ResolveSwing(WithSounds(umbrella)) == Cue("stab"), "production swing tags and unarmed fallback");
        Check(profile.ResolveSwing(disco) == Cue("discoball") && profile.ResolveSwing(bread) == Cue("baguette")
            && profile.ResolveSwing(umbrella) == Cue("umbrella") && profile.ResolveThrow(spike) == Cue("metalspike"),
            "each production weapon selects its own swing or release");
        var glove = Load("Brawl_MechGlove");
        Check(profile.ResolveSwing(glove) == Cue("mechglove") && profile.ResolveSwing(glove, 2) == Cue("mechglove")
            && profile.ResolveSwing(glove, 3) == Cue("mechglove_finish"),
            "mechanical glove reserves its finisher for the third hit");
        Check(profile.ResolveSwing(Load("Stab_drill")) == Cue("drill")
            && profile.ResolveSwing(Load("Stab_LaserPointer")) == Cue("laser"),
            "drill and laser overrides take precedence over the stab tag");
        Check(profile.ResolveThrow(WithSounds(spike)) == Cue("throw") && profile.ResolveThrow(boomerang) == Cue("boomerang")
            && profile.ResolveSwing(boomerang) == Cue("unarmed") && profile.Return == Cue("return")
            && profile.ResolveThrow(new ItemDefinition { IsThrowable = true }) == null,
            "throw overrides apply only on release and exclude furniture");
        var partialSounds = new WeaponSoundProfile { Attack = Cue("slash"), AttackSteps = new() { new AudioCue(), Cue("stab") } };
        var customDrill = WithSounds(Load("Stab_drill"), partialSounds);
        Check(profile.ResolveSwing(customDrill, 1) == Cue("slash") && profile.ResolveSwing(customDrill, 2) == Cue("stab")
            && profile.ResolveSwing(customDrill, 3) == Cue("slash"), "sparse steps use the weapon default before the ID override");
        partialSounds.Attack = null;
        Check(profile.ResolveSwing(customDrill) == Cue("drill") && profile.ResolveSwing(customDrill, 2) == Cue("stab"),
            "missing attacks retain the ID override without losing authored combo steps");
        partialSounds.Throw = Cue("throw");
        Check(profile.ResolveThrow(WithSounds(boomerang, partialSounds)) == Cue("throw")
            && profile.ResolveReturn(partialSounds) == Cue("return"), "release and catch fall back independently");
        partialSounds.Throw = new AudioCue { Loop = true, Stream = Cue("throw").Stream };
        Check(profile.ResolveThrow(WithSounds(boomerang, partialSounds)) == Cue("boomerang"),
            "a loop cannot replace a one-shot release");

        await WaitForAudio(() => _audio.ActiveCount == 0, 3000);
        // 与 WorldItemSpawner 共用本次测试的动态物品容器，卸载时一并清理飞行副本。
        var world = new Node2D { Name = "World", YSortEnabled = true, Position = new(130, 65) };
        AddChild(world);
        var player = GD.Load<PackedScene>("res://scenes/actors/characters/main_character.tscn").Instantiate<MainCharacter>();
        world.AddChild(player);
        var inventory = player.InventoryComponent!;
        var bar = new InventoryContainer { SlotCount = inventory.GetUnlockedWeaponSlots() };
        world.AddChild(bar);
        inventory.SetQuickBar(bar);
        player.ConnectQuickBarSignals();
        var combo = WithSounds(disco, new WeaponSoundProfile
        {
            Attack = Cue("discoball"),
            AttackSteps = new() { new AudioCue(), Cue("brawl"), Cue("stab") }
        });
        bar.SetStack(0, new InventoryItemStack(combo, 1));
        bar.SetStack(1, new InventoryItemStack(spike, 1));
        bar.SetStack(2, new InventoryItemStack(boomerang, 1));
        player.TrySwitchQuickBarSlot(0);
        await Frames(4);

        var template = player.StateMachine.GetChildren().OfType<PlayerAttackState>().Single()
            .AttackTemplates.Single(t => t.HasWeaponRequirement && t.IsWeaponRequirementSatisfied());
        template.SetTriggerSourceState("Idle");
        Check(template.TryStart(false) && Voices(Cue("discoball")).Length == 0 && Voices(Cue("brawl")).Length == 0,
            "attack warmup is silent");
        var animation = player.WeaponSkillController!.GetPrimarySkillAnimation()!;
        var spine = player.GetSpineControllerNode()!;
        spine.EmitSignal("hit_received", 1, animation);
        spine.EmitSignal("hit_received", 1, animation);
        Check(Voices(Cue("discoball")).Length == 1 && Voices(Cue("brawl")).Length == 0,
            "one empty swing per distinct Spine hit step");
        spine.EmitSignal("hit_received", 2, animation);
        spine.EmitSignal("hit_received", 2, animation);
        Check(Voices(Cue("discoball")).Length == 1 && Voices(Cue("brawl")).Length == 1,
            "the second hit step plays its separate cue once");
        template.Cancel(true);
        spine.EmitSignal("hit_received", 3, animation);
        Check(Voices(Cue("stab")).Length == 0, "cancelled attacks ignore late combo sounds");
        await WaitForAudio(() => _audio.ActiveCount == 0, 3000);

        var interaction = player.GetChildren().OfType<PlayerItemInteractionComponent>().Single();
        Check(player.TrySwitchQuickBarSlot(1) && interaction.TryPlaceHeldItem()
            && Voices(Cue("throw")).Length == 0 && Voices(Cue("metalspike")).Length == 0,
            "placing the throw weapon does not play its release");
        bar.SetStack(1, new InventoryItemStack(spike, 1));
        player.TrySwitchQuickBarSlot(1);
        Check(interaction.TryTriggerThrowAfterAnimation() && Voices(Cue("metalspike")).Length == 1
            && Voices(Cue("throw")).Length == 0,
            "successful player throw plays once at release");
        Check(!interaction.TryTriggerThrowAfterAnimation() && Voices(Cue("metalspike")).Length == 1
            && Voices(Cue("throw")).Length == 0,
            "cooldown rejection does not replay the throw");

        var origin = player.GlobalPosition + new Vector2(320, 30);
        var stack = bar.GetStack(2)!;
        Check(!ThrowWeaponLauncher.LaunchForSupport(player, 2, stack, origin, origin)
            && Voices(Cue("boomerang")).Length == 0, "invalid companion trajectory stays silent");
        Check(ThrowWeaponLauncher.LaunchForSupport(player, 2, stack, origin, origin + Vector2.Right * 200)
            && Voices(Cue("boomerang")).Single().GlobalPosition.IsEqualApprox(origin),
            "companion release uses the boomerang override at the real launch origin");
        var projectile = world.GetChildren().OfType<BoomerangAttackEffect>().Single();
        var area = projectile.GetNode<Area2D>("AttackArea");
        area.EmitSignal(Area2D.SignalName.BodyEntered, player);
        Check(stack.IsThrowOnCooldown && Voices(Cue("return")).Length == 0, "early contact is not a catch");
        projectile._Process(projectile.HitPlayerDelay + 0.01);
        projectile.GlobalPosition = player.GlobalPosition;
        area.EmitSignal(Area2D.SignalName.BodyEntered, player);
        Check(!stack.IsThrowOnCooldown && Voices(Cue("return")).Length == 1, "actual boomerang catch plays once");
        await WaitForAudio(() => _audio.ActiveCount == 0, 3000);

        var customBoomerang = WithSounds(boomerang, new WeaponSoundProfile { Return = Cue("laser") });
        bar.SetStack(2, new InventoryItemStack(customBoomerang, 1));
        Check(player.TrySwitchQuickBarSlot(2) && interaction.TryTriggerThrowAfterAnimation()
            && Voices(Cue("boomerang")).Length == 1 && Voices(Cue("laser")).Length == 0,
            "a custom catch keeps the normal player release");
        var returning = world.GetChildren().OfType<BoomerangAttackEffect>().Single(n => !n.IsQueuedForDeletion());
        Check(player.TrySwitchQuickBarSlot(0) && inventory.GetCurrentWeaponDefinition() == combo,
            "a different weapon is equipped during return");
        returning._Process(returning.HitPlayerDelay + 0.01);
        returning.GlobalPosition = player.GlobalPosition;
        var contact = returning.GetNode<Area2D>("AttackArea");
        contact.EmitSignal(Area2D.SignalName.BodyEntered, player);
        contact.EmitSignal(Area2D.SignalName.BodyEntered, player);
        Check(Voices(Cue("laser")).Length == 1 && Voices(Cue("return")).Length == 0,
            "catch uses its original item even after switching weapons and duplicate contacts");
        world.QueueFree();
        await Frames(3);
        await WaitForAudio(() => _audio.ActiveCount == 0, 3000);
        Check(_audio.ActiveCount == 0, "weapon scene unload leaves no voices");
    }
}
