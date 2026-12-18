using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using Kuros.Controllers;
using Kuros.Managers;
using Kuros.Scenes;

public partial class ChallengeRoomProbe
{
    private async Task CombatTriggerIsolationRules()
    {
        _player.GlobalPosition = new Vector2(-30000, -30000);
        await Frames(4);
        var template = GD.Load<PackedScene>("res://scenes/levels/roomA_sample.tscn").Instantiate<Node2D>();
        Vector2 cellSize = ((RectangleShape2D)template.GetNode<CollisionShape2D>("AreaSize/CollisionShape2D").Shape).Size;
        template.Free();
        var enemyScene = GD.Load<PackedScene>("res://scenes/tests/ChallengeProbeEnemy.tscn");
        var effectScene = new PackedScene();
        var effect = new Node2D(); effectScene.Pack(effect); effect.Free();
        var rooms = new List<GridRoomContent>();
        var waves = new List<WaveSpawnManager>();
        int[] starts = new int[3], spawned = new int[3];
        for (int i = 0; i < 3; i++)
        {
            int index = i;
            string path = $"res://scenes/newlevels/C_combat_{(i < 2 ? 6 : 1):00}.tscn";
            var room = GD.Load<PackedScene>(path).Instantiate<GridRoomContent>();
            room.Name = "CombatIsolation" + i;
            room.Position = new Vector2(i * cellSize.X, i * cellSize.Y * 3);
            // 保留正式触发、波次与生成器。美术、家具及导航不参与这项物理触发检查。
            foreach (var child in room.GetChildren())
                if (child is not (BattleArena or WaveSpawnManager or EnemySpawnManager)) child.Free();
            var wave = room.GetNode<WaveSpawnManager>("WaveSpawnManager");
            wave.TriggerArea!.BodyEntered += body => GD.Print($"[CombatTrigger] body_entered room={index}, body={body.GetPath()}, type={body.GetType().Name}, position={body.GlobalPosition}, player={body.IsInGroup("player")}");
            wave.WaveStarted += _ => { starts[index]++; GD.Print($"[CombatTrigger] wave_started room={index}, player={_player.GlobalPosition}"); };
            foreach (var spawner in room.GetChildren().OfType<EnemySpawnManager>())
            {
                spawner.EnemyScene = enemyScene; spawner.EnemyScenes = new(); spawner.EnemyVariants = new();
                spawner.SpawnBackEffectScene = spawner.SpawnFrontEffectScene = effectScene;
                spawner.EnemyAppearDelay = 0; spawner.EnableSmartSpawnPlacement = false;
                spawner.EnemySpawned += (_, _) => spawned[index]++;
            }
            rooms.Add(room); waves.Add(wave); _world.AddChild(room);
            var shape = wave.TriggerArea!.GetNode<CollisionShape2D>("CollisionShape2D");
            GD.Print($"[CombatTrigger] {room.Name}: area={wave.TriggerArea.GetInstanceId()}, path={wave.TriggerArea.GetPath()}, position={shape.GlobalPosition}, size={shape.Shape.GetRect().Size}");
            Check(wave.TriggerArea == room.GetNode<Area2D>("WaveSpawnManager/TriggerArea")
                && room.GetNode<BattleArena>("BattleArena").TriggerArea == wave.TriggerArea,
                "room " + i + " wave and arena reference their own trigger instance");
        }
        Check(waves.Select(w => w.TriggerArea!.GetInstanceId()).Distinct().Count() == 3,
            "repeated combat scene instances have distinct trigger IDs");
        foreach (var room in rooms.Take(2))
            RoomScope2D.Attach(room, new Rect2(room.Position - cellSize / 2, cellSize));
        int locks = 0;
        rooms[0].GetNode<BattleArena>("BattleArena").BattleStarted += () => locks++;
        await Frames(6);
        var outside = _player.GlobalPosition;
        var area = waves[0].TriggerArea!;
        // 真实入区信号之后、延迟启动之前，模拟换层落点提交。
        void Relocate(Node2D body) { if (body == _player) body.GlobalPosition = outside; }
        area.BodyEntered += Relocate;
        _player.GlobalPosition = area.GetNode<CollisionShape2D>("CollisionShape2D").GlobalPosition;
        await Frames(6);
        area.BodyEntered -= Relocate;
        Check(_player.GlobalPosition == outside && starts[0] == 0 && locks == 0 && spawned[0] == 0,
            "relocation before deferred activation consumes neither waves nor arena");
        GD.Print($"[CombatTrigger] outside waves={string.Join(',', starts)}, player={_player.GlobalPosition}");
        Check(starts.All(n => n == 0), "all rooms remain idle while the player is outside");
        for (int i = 0; i < 3; i++)
        {
            _player.GlobalPosition = waves[i].TriggerArea!.GetNode<CollisionShape2D>("CollisionShape2D").GlobalPosition;
            await Delay(.3); await Frames(4);
            GD.Print($"[CombatTrigger] entered={i}, waves={string.Join(',', starts)}, enemies={string.Join(',', spawned)}");
            Check(starts[i] == 1 && spawned[i] > 0, "entering room " + i + " starts its own wave and enemies");
            Check(Enumerable.Range(i + 1, 2 - i).All(j => starts[j] == 0 && spawned[j] == 0),
                "entering room " + i + " cannot start untouched remote rooms");
        }
        _player.GlobalPosition = new Vector2(-30000, -30000);
        foreach (var room in rooms) room.QueueFree();
        await Frames(6);
    }
}
