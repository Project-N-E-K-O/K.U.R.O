using System.Linq;
using System.Threading.Tasks;
using Godot;
using Kuros.Actors.Heroes.States;
using Kuros.Builds.BuildCore;
using Kuros.Builds.Throw;
using Kuros.Effects;
using Kuros.Items;
using Kuros.Items.World;
using Kuros.Scenes;
using Kuros.Systems.Inventory;

public partial class HeldFurnitureHitProbe
{
    private async Task CheckCards()
    {
        var core = GD.Load<PackedScene>("res://scenes/builds/ThrowCore.tscn").Instantiate<ThrowCoreEffect>();
        _player.ApplyEffect(core);
        var split = Card<ThrowSplitterEffect>("A_008");
        await CheckCopyAndPrecipitation(core);
        async Task HoldCorePiece()
        {
            var piece = core.SpawnPieceAt(_player.GlobalPosition + Vector2.Right * 200);
            Check(piece?.TryPickupByActor(_player) == true && split.IsSplittableForHeldItem(),
                "picked up a splittable core piece");
            await Frames(4);
            Check(_player.StateMachine.CurrentState is PlayerIdleHoldingState, "holding the original core piece");
        }

        // 先用同一张卡正常出手，排除卡牌未生效导致受击不分裂的假阳性。
        await HoldCorePiece();
        Input.ActionPress("throw");
        await Frames(2);
        Input.ActionRelease("throw");
        await Frames(18);
        var shots = Items();
        Check(shots.Length == 2 && shots.All(s => s.InThrowFlight)
            && shots.Min(s => s.LandingOffsetYDelta) < 0 && shots.Max(s => s.LandingOffsetYDelta) > 0,
            "manual throw still splits the original into two flights");
        Hit();
        await Frames(2);
        Check(Items().SequenceEqual(shots) && shots.All(s => s.InThrowFlight),
            "a hit after release leaves both original flights intact");
        await Frames(65);
        Check(Items().Length == 0, "both manual shots completed");

        var recall = Card<ThrowRecallEffect>("B_006");
        var impact = Card<ThrowImpactDeploymentEffect>("A_004");
        var chain = Card<ThrowChainResponseEffect>("B_010");
        var bar = _inventory.QuickBar!;
        var bomb = new InventoryItemStack(GD.Load<ItemDefinition>("res://resources/items/Weapon_Throw_EmojiBomb.tres"), 1);
        bar.SetStack(1, bomb);
        var world = GetNode<Node2D>("World");
        EmojiBoomEffect[] Bombs() => world.GetChildren().OfType<EmojiBoomEffect>().ToArray();
        _player.RestoreHealth(_player.MaxHealth);
        // 目标在小方块的直接伤害范围外，在冲击投放的爆炸范围内。
        var target = Target(_player.GlobalPosition + Vector2.Right * 300);
        await HoldCorePiece();
        Hit();
        Check(!_inventory.HasFurnitureItem && target.CurrentHealth == 500, "first hit releases only the held piece");
        await Frames(3);
        var drops = Items();
        Check(drops.Length == 1 && drops[0].LandingOffsetYDelta == 0 && !drops[0].IsPickupAvailable,
            "interrupted throw has no split or early pickup");
        var kept = drops.Single();
        await Frames(12);
        Capture("cube-15");
        await Frames(36);
        Check(IsInstanceValid(kept) && kept.IsPickupAvailable && kept.IsInGroup(RigidBodyWorldItemEntity.ThrowCorePieceTag)
            && kept.ThrowCountUsed == 1 && target.CurrentHealth == 500 && Bombs().Length == 0,
            "recall keeps the original after one use without either destruction effect");
        Check(kept.TryPickupByActor(_player) && _inventory.FurnitureSlotStack?.RuntimeThrowCountUsed == 1
            && split.IsSplittableForHeldItem(), "picked up the retained core piece with one use spent");
        await Frames(4);
        Hit();
        int hp = _player.CurrentHealth;
        Check(!_inventory.HasFurnitureItem && target.CurrentHealth == 500 && Bombs().Length == 0,
            "second hit releases the piece without premature explosions");
        await Frames(3);
        drops = Items();
        Check(drops.Length == 1 && drops[0].ThrowCountUsed == 2 && !drops[0].IsPickupAvailable,
            "second drop spends the final use and still does not split");
        await Frames(48);
        Check(Items().Length == 0 && target.CurrentHealth == 470 && _player.CurrentHealth == hp,
            "final break triggers one 30-damage impact without self damage");
        var bombs = Bombs();
        Check(bombs.Length == 1 && bombs[0].Attacker == _player && bar.GetStack(1) == bomb
            && bomb.Quantity == 1 && !bomb.IsThrowOnCooldown, "chain arms one Emoji without consuming the weapon or cooldown");
        // 连锁会随机选表情，三种引信均为 1 秒，保留各自的自伤。
        await Frames(66);
        Check(Bombs().Length == 0 && (hp - _player.CurrentHealth) is 20 or 60 or 100,
            "the chained Emoji can damage its owner after the fuse");
        target.QueueFree();
        bar.SetStack(1, null);
        foreach (var card in new Kuros.Core.Effects.ActorEffect[] { chain, impact, recall, split, core })
            _player.EffectController.RemoveEffect(card);
    }

    private async Task CheckCopyAndPrecipitation(ThrowCoreEffect core)
    {
        var copy = Card<ThrowCopyNearbyEffect>("A_007");
        var precipitation = Card<ThrowGlitchPrecipitationEffect>("B_007");
        precipitation.TierValues = new[] { 100f }; // 只在本次测试中固定概率，比较复制件和天然家具。
        var table = GD.Load<ItemDefinition>("res://resources/items/Furniture_B_TableRoundA.tres");
        var natural = WorldItemSpawner.ResolveScene(table)!.Instantiate<RigidBodyWorldItemEntity>();
        natural.Position = _player.GlobalPosition + Vector2.Right * 250;
        AddChild(natural);
        await Frames(6);
        var clone = core.SpawnPieceAt(_player.GlobalPosition + Vector2.Left * 250);
        Check(clone?.ItemDefinition == table && clone.TryPickupByActor(_player)
            && _inventory.FurnitureSlotStack?.RuntimeIsThrowCoreCopy == true, "picked up an actual tier-2 copy");
        var source = _inventory.FurnitureSlotStack!.CoreSource;
        var origin = _player.GlobalPosition;
        var world = _player.GetParent<Node2D>();
        var otherRoom = new Node2D();
        AddChild(otherRoom);
        var scope = new RoomScope2D { Bounds = new Rect2(world.ToLocal(origin) - Vector2.One * 600, Vector2.One * 1200) };
        world.AddChild(scope);
        otherRoom.AddChild(new RoomScope2D { Bounds = new Rect2(origin - Vector2.One * 600, Vector2.One * 1200) });
        var here = Target(origin);
        var elsewhere = Target(origin);
        here.Reparent(world);
        elsewhere.Reparent(otherRoom);
        await Frames(4);
        var facing = _player.FacingRight;
        Hit();
        var dropped = Items().Single();
        Check(!string.IsNullOrEmpty(source) && dropped.IsInGroup(RigidBodyWorldItemEntity.ThrowCoreCopyTag)
            && dropped.GetMeta(RigidBodyWorldItemEntity.CoreSourceMeta).AsString() == source,
            "one copy keeps its source and does not split");
        Check(here.CurrentHealth == 500 && elsewhere.CurrentHealth == 500, "copy waits for landing");
        _player.FlipFacing(!facing);
        for (int frame = 0; frame < 48 && here.CurrentHealth == 500; frame++) await Frames(1);
        Check(here.CurrentHealth == 440 && elsewhere.CurrentHealth == 500,
            "tier-2 damage hits only the enemy in the same room at the same coordinates");
        Check(here.TryConsumeKnockbackRequest(out var direction, out _, out _, .2f)
            && direction == (facing ? Vector2.Right : Vector2.Left), "centered knockback keeps the release facing");
        _player.FlipFacing(facing);
        await Frames(30);
        Check(Items().Length == 0, "breaking a copy cannot recursively generate pieces");
        here.QueueFree();
        scope.QueueFree();
        otherRoom.QueueFree();
        _player.EffectController.RemoveEffect(copy);
        await Frames(3);
        Check(natural.TryPickupByActor(_player), "picked up the original table");
        await Frames(4);
        Hit();
        await Frames(48);
        var piece = Items().Single();
        Check(piece.IsInGroup(RigidBodyWorldItemEntity.ThrowCorePieceTag) && piece.IsPickupAvailable,
            "breaking natural furniture can precipitate a new piece");
        piece.QueueFree();
        _player.EffectController.RemoveEffect(precipitation);
        await Frames(3);
    }
}
