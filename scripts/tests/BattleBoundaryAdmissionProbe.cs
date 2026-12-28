using System.Threading.Tasks;
using System.Linq;
using Godot;
using Kuros.Fx;
using Kuros.Managers;

public partial class ChallengeRoomProbe
{
    private async Task BattleBoundaryAdmissionRules()
    {
        uint originalMask = _player.CollisionMask;
        _player.CollisionMask = 6;
        var host = new Node2D { Name = "BoundaryAdmissionRoom", Position = new Vector2(80000, 60000) };
        _world.AddChild(host);
        var arena = new BattleArena { ArenaSize = new Vector2(600, 500), BoundaryCollisionLayer = 6,
            BoundaryCollisionMask = 6, EnemyDetectionMask = 2, BoundaryThickness = 40, PlayerEntryInset = 12 };
        host.AddChild(arena);
        var enemy = new CharacterBody2D { Name = "BoundaryEnemy", CollisionLayer = 2, CollisionMask = 6 };
        enemy.AddChild(new CollisionShape2D { Shape = new CircleShape2D { Radius = 30 } });
        host.AddChild(enemy); enemy.GlobalPosition = host.GlobalPosition + new Vector2(100, -120);
        _player.GlobalPosition = host.GlobalPosition + new Vector2(700, 0);
        await Frames(5);
        arena.SetForceLock(true); arena.TriggerBattleOnce(0);
        await Frames(5);
        var center = host.GlobalPosition;
        _player.GlobalPosition = center; await Frames(5);
        var remote = new BattleArena { Position = new Vector2(3000, 0), ArenaSize = arena.ArenaSize,
            BoundaryCollisionLayer = 6, BoundaryCollisionMask = 6, BoundaryThickness = 40 };
        host.AddChild(remote); remote.SetForceLock(true); remote.TriggerBattleOnce(0); await Frames(5);
        Check(_player.TestMove(_player.GlobalTransform, new Vector2(700, 0)),
            "a remote arena activating cannot remove confinement from the current arena");
        _player.GlobalPosition = remote.GlobalPosition + new Vector2(700, 0); await Frames(5);
        Check(!_player.TestMove(_player.GlobalTransform, remote.GlobalPosition - _player.GlobalPosition),
            "the preactivated remote room remains accessible independently of the other arena");
        remote.SetForceLock(false); remote.QueueFree(); await Frames(5);
        foreach (var direction in new[] { Vector2.Left, Vector2.Right, Vector2.Up, Vector2.Down })
        {
            Vector2 extent = arena.ArenaSize * .5f;
            Vector2 outside = center + direction * (extent + Vector2.One * 120);
            _player.GlobalPosition = outside; await Frames(5);
            Check(!_player.TestMove(_player.GlobalTransform, center - outside),
                "outside player can enter the preactivated arena from " + direction);
            // 仍跨在门槛上时不封锁，防止将身体夹在墙体里。
            _player.GlobalPosition = center + direction * (extent + Vector2.One * 5); await Frames(5);
            Check(!_player.TestMove(_player.GlobalTransform, center - _player.GlobalPosition),
                "a player straddling the boundary retains entry permission from " + direction);
            _player.MoveAndCollide(center - _player.GlobalPosition); await Frames(5);
            Check(_player.GlobalPosition.DistanceTo(center) < 1 && _player.TestMove(_player.GlobalTransform, outside - center),
                "actual inward movement admits the player then blocks exiting toward " + direction);
            _player.GlobalPosition = center + direction * (extent - Vector2.One * 32); await Frames(5);
            Check(_player.TestMove(_player.GlobalTransform, direction * 200),
                "approaching the inside edge cannot restore entry permission toward " + direction);
            Check(enemy.TestMove(enemy.GlobalTransform, outside - enemy.GlobalPosition),
                "enemy remains confined while the player admission state changes toward " + direction);
        }
        _player.GlobalPosition = center + new Vector2(700, 700); await Frames(5);
        Check(!_player.TestMove(_player.GlobalTransform, center - _player.GlobalPosition),
            "a fully outside teleport restores entry permission at a corner");
        _player.MoveAndCollide(center - _player.GlobalPosition); await Frames(5);
        Check(_player.TestMove(_player.GlobalTransform, new Vector2(700, 700)),
            "reentering after teleport locks the player again, including diagonal exits");
        _player.GlobalPosition = center + new Vector2(700, 0); await Frames(5);
        Check(_player.GetCollisionExceptions().Count == 4, "an outside player ignores exactly this arena's four walls");
        arena.SetForceLock(false); await Frames(5);
        _player.GlobalPosition = center;
        Check(!_player.TestMove(_player.GlobalTransform, new Vector2(700, 0))
            && !enemy.TestMove(enemy.GlobalTransform, new Vector2(700, 0)),
            "normal battle completion removes confinement for both player and enemy");
        Check(_player.GetCollisionExceptions().Count == 0, "clearing walls removes their temporary player exceptions");
        var legacy = new BattleArenaBoundary { ArenaRect = new Rect2(center - arena.ArenaSize * .5f, arena.ArenaSize),
            CollisionLayer = 6, CollisionMask = 6, AllowPlayerEntryFromOutside = false };
        _player.GlobalPosition = center + new Vector2(700, 0); host.AddChild(legacy); await Frames(5);
        Check(_player.TestMove(_player.GlobalTransform, center - _player.GlobalPosition),
            "disabling admission explicitly preserves immediate two-way blocking");
        legacy.QueueFree(); await Frames(4);
        var rotated = new Node2D { Position = new Vector2(800, -1300), Rotation = .42f, Scale = Vector2.One * 1.4f };
        host.AddChild(rotated);
        var shifted = new BattleArena { Name = "OffsetGuard", Position = new Vector2(260, 80), Rotation = .13f,
            ArenaSize = new Vector2(900, 470), BoundaryCollisionLayer = 6, BoundaryCollisionMask = 6,
            BoundaryThickness = 40, EnemyDetectionMask = 0 };
        rotated.AddChild(shifted);
        _player.GlobalPosition = shifted.ToGlobal(Vector2.Right * 610);
        shifted.SetForceLock(true); shifted.TriggerBattleOnce(0);
        await Frames(4);
        _player.MoveAndCollide(shifted.GlobalPosition - _player.GlobalPosition);
        await Frames(4);
        Check(_player.GlobalPosition.DistanceTo(shifted.GlobalPosition) < 1 &&
              !_player.TestMove(_player.GlobalTransform, shifted.ToGlobal(Vector2.Right * 335) - _player.GlobalPosition) &&
              _player.TestMove(_player.GlobalTransform, shifted.ToGlobal(Vector2.Down * 370) - _player.GlobalPosition),
            "admission and walls match offset, rotated and scaled arenas on both axes");
        var escape = shifted.ToGlobal(Vector2.Down * 370) - _player.GlobalPosition;
        rotated.QueueFree(); await Frames(4);
        Check(!_player.TestMove(_player.GlobalTransform, escape) && _player.GetCollisionExceptions().Count == 0,
            "unloading a locked arena removes its transformed walls and exceptions");
        _player.CollisionMask = originalMask;
        _player.GlobalPosition = new Vector2(-30000, -30000);
        host.QueueFree(); await Frames(6);
        await WallContactVisualRules();
    }

    private async Task WallContactVisualRules()
    {
        var host = new Node2D { Position = new Vector2(74000, 66000) };
        _world.AddChild(host);
        var actors = new[] { new CharacterBody2D(), new CharacterBody2D() };
        for (int i = 0; i < actors.Length; ++i)
        {
            var actor = actors[i];
            actor.CollisionLayer = i == 0 ? 4u : 2u;
            actor.CollisionMask = 6;
            actor.MotionMode = CharacterBody2D.MotionModeEnum.Floating;
            actor.AddChild(new CollisionShape2D { Shape = new CircleShape2D { Radius = 12 } });
            host.AddChild(actor);
            actor.GlobalPosition = host.GlobalPosition;
            actor.AddToGroup(i == 0 ? "player" : "enemies");
        }
        var arena = new BattleArena {
            Name = "OffsetTest", ArenaSize = new Vector2(800, 650), BoundaryThickness = 40,
            BoundaryCollisionLayer = 6, BoundaryCollisionMask = 6, BlockedWarningFadeSeconds = .05f,
            BlockedWarningScene = GD.Load<PackedScene>("res://scenes/actors/etc/WarmingC.tscn")
        };
        host.AddChild(arena);
        arena.SetForceLock(true);
        arena.TriggerBattleOnce(0);
        var boundary = host.GetChildren().OfType<BattleArenaBoundary>().Single();
        async Task Contact(Vector2 axis)
        {
            for (int i = 0; i < actors.Length; ++i)
                actors[i].GlobalPosition = arena.GlobalPosition + axis * (arena.ArenaSize * .5f - Vector2.One * 16) * (i == 0 ? 1 : -1);
            for (int n = 0; n < 5; ++n)
            {
                await ToSignal(GetTree(), SceneTree.SignalName.PhysicsFrame);
                actors[0].Velocity = axis * 600;
                actors[1].Velocity = -axis * 600;
                foreach (var actor in actors) actor.MoveAndSlide();
            }
        }

        await Contact(Vector2.Left);
        var views = boundary.GetChildren().SelectMany(n => n.GetChildren()).OfType<WallContactVisual>()
            .OrderBy(v => v.Target!.GetGlobalTransform().Origin.X).ToArray();
        Check(views.Length == 2 && views.All(v => v.Target is AnimatedSprite2D s && s.IsPlaying())
            && views[0].Target!.Material == views[0].LeftMaterial && views[1].Target!.Material == views[1].RightMaterial
            && views[0].LeftMaterial != views[1].LeftMaterial, "player and enemy have independent directional effects");
        var left = views[0];
        var art = (AnimatedSprite2D)left.Target!;
        var otherArt = (AnimatedSprite2D)views[1].Target!;
        var origin = art.Position - left.LeftOffset;
        var otherOrigin = otherArt.Position - views[1].RightOffset;
        var contactPoint = art.GetParent<Node2D>().GlobalPosition;
        left.LeftOffset = new Vector2(45, -8);
        left.LeftOffset = new Vector2(31, -6);
        left.RightOffset = new Vector2(-19, 5);
        left.TopOffset = new Vector2(7, 24);
        views[1].BottomOffset = new Vector2(-4, -12);
        Check(art.Position.IsEqualApprox(origin + left.LeftOffset)
            && otherArt.Position.IsEqualApprox(otherOrigin + views[1].RightOffset)
            && art.GetParent<Node2D>().GlobalPosition.IsEqualApprox(contactPoint),
            "live offsets move only the active artwork without accumulating or shifting its contact root");
        var alternate = new ShaderMaterial { Shader = GD.Load<Shader>("res://shaders/materials/pseudo_3d_rotate.gdshader") };
        alternate.SetShaderParameter("yDegrees", 32f);
        left.Name = "DifferentPresenter";
        left.Target!.Name = "DifferentArtwork";
        left.LeftMaterial = alternate;
        await Contact(Vector2.Left);
        Check(left.Target.Material == alternate && alternate.GetShaderParameter("yDegrees").AsSingle() == 32f,
            "live material replacement survives repeated contact with different shader parameters");
        await Contact(Vector2.Up);
        Check(art.Position.IsEqualApprox(origin + left.TopOffset)
            && otherArt.Position.IsEqualApprox(otherOrigin + views[1].BottomOffset),
            "opposite walls apply separate vertical offsets to the authored positions");
        Check(left.Target.Material == left.TopMaterial && views[1].Target!.Material == views[1].BottomMaterial,
            "the same effects switch to the correct top and bottom materials");
        left.TopMaterial = null;
        var original = left.Target.Material;
        await Contact(Vector2.Right);
        Check(art.Position.IsEqualApprox(origin + left.RightOffset), "switching to the right replaces the previous offset");
        Check(left.Target.Material == left.RightMaterial && views[1].Target!.Material == views[1].LeftMaterial,
            "a wall change updates each instance without a node path");
        await Contact(Vector2.Up);
        Check(art.Position.IsEqualApprox(origin + left.TopOffset), "returning to a wall restores its offset even without a material");
        left.TopOffset = Vector2.Zero;
        Check(art.Position.IsEqualApprox(origin), "clearing a live offset restores the original artwork position");
        Check(original != null && original != left.RightMaterial && left.Target.Material == original,
            "empty directional slot restores the initial material");
        foreach (var actor in actors) actor.QueueFree();
        for (int i = 0; i < 8; ++i) await ToSignal(GetTree(), SceneTree.SignalName.PhysicsFrame);
        Check(views.All(v => !IsInstanceValid(v)), "actor removal fades and frees its wall effect");
        host.QueueFree();
        await Frames(3);

        var transformed = new Node2D { Position = new Vector2(42, 11), Rotation = .35f, Scale = new Vector2(-2, 3) };
        var nested = new Sprite2D { Name = "OtherGraphic", Position = new Vector2(-15, 28) };
        var presenter = new WallContactVisual { Target = nested, LeftOffset = new Vector2(8, 4) };
        transformed.AddChild(nested);
        transformed.AddChild(presenter);
        var authored = nested.Position;
        _world.AddChild(transformed);
        Check(nested.Position.IsEqualApprox(authored), "no wall notification leaves non-arena instances untouched");
        presenter.SetWallSide(Side.Left);
        Check(nested.GlobalPosition.IsEqualApprox(transformed.ToGlobal(authored + presenter.LeftOffset)),
            "local offsets respect mirrored, rotated and scaled parents");
        transformed.QueueFree();
        await Frames(2);
    }
}
