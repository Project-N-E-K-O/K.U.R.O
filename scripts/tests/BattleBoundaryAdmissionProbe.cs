using System.Threading.Tasks;
using Godot;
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
        _player.CollisionMask = originalMask;
        _player.GlobalPosition = new Vector2(-30000, -30000);
        host.QueueFree(); await Frames(6);
    }
}
