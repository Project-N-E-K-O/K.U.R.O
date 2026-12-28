using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using Kuros.Controllers;
using Kuros.Core;
using Kuros.Effects;
using Kuros.Environments;
using Kuros.Fx;
using Kuros.Items.Pickups;
using Kuros.Managers;
using Kuros.Systems.Loot;

public partial class ChallengeRoomProbe
{
    private int _completionFixtureIndex;
    private sealed record CompletionFixture(Node2D Room, WaveSpawnManager Waves, EnemySpawnManager First,
        EnemySpawnManager Second, RoomCompletionController Completion, Area2D Goal, List<GameActor> Enemies);

    private static PackedScene CompletionBlank(string name)
    {
        var scene = new PackedScene(); var node = new Node2D { Name = name };
        if (name == "CompletionLoot") node.AddToGroup("completion_probe_loot", true);
        scene.Pack(node); node.Free(); return scene;
    }

    private static LootDropTable CompletionLoot() => new() { Pools = new[] { new LootDropPool {
        Presentation = new LootDropPresentation { Animate = false, LandingCollisionMask = 0 },
        Entries = new[] { new LootDropEntry { Content = new SceneLootContent { Scene = CompletionBlank("CompletionLoot") } } }
    } } };

    private int CompletionLootCount => GetTree().GetNodesInGroup("completion_probe_loot").Count;
    private void ClearCompletionLoot()
    {
        foreach (var node in GetTree().GetNodesInGroup("completion_probe_loot")) node.QueueFree();
    }

    private async Task CompletionWait(Func<bool> condition, string label)
    {
        for (int i = 0; i < 250 && !condition(); i++) await Delay(.02);
        Check(condition(), label);
    }

    private async Task<CompletionFixture> CompletionRoom(float appearDelay = .01f, bool simultaneous = true,
        RoomCompletionTrigger trigger = RoomCompletionTrigger.EnterGoalArea)
    {
        _player.GlobalPosition = new Vector2(-30000, -30000);
        var room = new Node2D { Name = "CompletionRoom", Position = new Vector2(50000 + _completionFixtureIndex++ * 12000, 15000) };
        var enemyScene = GD.Load<PackedScene>("res://scenes/tests/RoomCompletionEnemy.tscn");
        var effect = CompletionBlank("CompletionSpawnFx");
        EnemySpawnManager Spawner(string name) => new() { Name = name, EnemyScene = enemyScene, EnableTrigger = false,
            SpawnParentPath = new(".."), SpawnCount = 3, EnemyAppearDelay = appearDelay, SpawnInterval = .4f,
            SimultaneousSpawn = simultaneous, SpawnBackEffectScene = effect, SpawnFrontEffectScene = effect,
            EnableSmartSpawnPlacement = false, LogSpawnEffectPositions = false };
        var first = Spawner("First"); var second = Spawner("Second");
        room.AddChild(first); room.AddChild(second);
        var waves = new WaveSpawnManager { Name = "WaveSpawnManager", PollInterval = .01f, WaveClearDelay = .02f,
            WavePaths = new() { new WaveSpawnEntry { SpawnerPaths = new() { new("../First") } },
                new WaveSpawnEntry { SpawnerPaths = new() { new("../Second") } } }, LogWaveEvents = false };
        room.AddChild(waves);
        var goal = new Area2D { Name = "Goal", Position = new Vector2(1000, 500), CollisionLayer = 0, CollisionMask = 4 };
        goal.AddChild(new CollisionShape2D { Shape = new CircleShape2D { Radius = 70 } }); room.AddChild(goal);
        var completion = new RoomCompletionController { Name = "RoomCompletion", GoalAreaPath = new("../Goal"), CompletionTrigger = trigger };
        if (trigger == RoomCompletionTrigger.ChestOpeningStarted)
        {
            var chest = GD.Load<PackedScene>("res://scenes/environments/reward_chest.tscn").Instantiate<RewardChest>();
            chest.Name = "RewardChest"; chest.StartsLocked = false; chest.Position = new Vector2(0, 500);
            room.AddChild(chest);
        }
        room.AddChild(completion);
        var enemies = new List<GameActor>(); var loot = CompletionLoot();
        first.EnemySpawned += (node, _) => { var enemy = (GameActor)node; enemy.LootTable = loot; enemies.Add(enemy); };
        second.EnemySpawned += (node, _) => { var enemy = (GameActor)node; enemy.LootTable = loot; enemies.Add(enemy); };
        _world.AddChild(room); await Frames(3);
        return new(room, waves, first, second, completion, goal, enemies);
    }

    private async Task RoomCompletionRules()
    {
        var f = await CompletionRoom(); f.Waves.StartWaves();
        await CompletionWait(() => f.Enemies.Count == 3 && !f.First.IsSpawning, "the first wave registers all generated enemies");
        int score = _player.Score;
        var first = (SampleEnemy)f.Enemies[0];
        first.TakeDamage(9999, first.GlobalPosition, _player, bypassMergeWindow: true); await Frames(3);
        Check(_player.Score == score + 3 && CompletionLootCount == 1,
            "a player kill before the goal retains its configured experience and loot");
        int completed = 0, cleared = 0; f.Completion.Completed += () => completed++; f.Waves.AllWavesCleared += () => cleared++;
        var sharedTable = f.Enemies[1].LootTable;
        _player.GlobalPosition = f.Goal.GlobalPosition; await Frames(8);
        Check(f.Completion.IsCompleted && f.Waves.IsEncounterCompleted && completed == 1,
            "real player-body overlap completes the goal exactly once");
        Check(f.Enemies.All(e => !IsInstanceValid(e) || e.IsDeadOrDying) && !f.Waves.IsRunning,
            "goal completion immediately ends enemy attacks and the wave run");
        Check(_player.Score == score + 3 && CompletionLootCount == 1,
            "automatic completion enemies grant neither experience nor extra loot by default");
        Check(sharedTable!.Pools[0].Entries.Length == 1 && sharedTable.Pools[0].Entries[0].Content != null,
            "suppressing automatic rewards does not mutate the shared loot resource");
        await Delay(.6);
        Check(f.Enemies.Count == 3 && cleared == 0 && !f.Completion.TryComplete(_player),
            "completion cannot spawn another wave, forge AllWavesCleared, or settle twice");
        f.Waves.ResetTrigger(); f.Waves.StartWaves(); await Frames(3);
        Check(f.Enemies.Count == 3, "resetting the ordinary wave trigger cannot reopen a completed encounter");
        f.Room.QueueFree(); ClearCompletionLoot(); await Frames(4);

        foreach (var flags in new[] { (false, false), (true, false), (false, true), (true, true) })
        {
            f = await CompletionRoom(); f.First.SpawnCount = 1;
            f.Completion.DropLootOnCompletion = flags.Item1; f.Completion.GrantExperienceOnCompletion = flags.Item2;
            f.Waves.StartWaves(); await CompletionWait(() => f.Enemies.Count == 1, "reward-switch fixture spawns its enemy");
            score = _player.Score;
            f.Enemies[0].DamageIntercepted += args => { args.IsBlocked = true; return true; };
            _player.GlobalPosition = f.Goal.GlobalPosition; await Frames(8);
            Check(f.Completion.IsCompleted && (!IsInstanceValid(f.Enemies[0]) || f.Enemies[0].IsDeadOrDying),
                "scripted completion bypasses damage immunity without relying on a large damage value");
            Check(_player.Score == score + (flags.Item2 ? 3 : 0)
                && CompletionLootCount == (flags.Item1 ? 1 : 0),
                $"loot={flags.Item1} and experience={flags.Item2} remain independent completion switches");
            f.Room.QueueFree(); ClearCompletionLoot(); await Frames(4);
        }

        foreach (bool simultaneous in new[] { true, false })
        {
            f = await CompletionRoom(simultaneous ? .7f : .01f, simultaneous);
            f.Waves.StartWaves();
            if (simultaneous) await Frames(3);
            else await CompletionWait(() => f.Enemies.Count == 1, "sequential wave starts its first enemy before interruption");
            int spawned = f.Enemies.Count;
            _player.GlobalPosition = f.Goal.GlobalPosition; await Frames(8); await Delay(1.1);
            Check(f.Completion.IsCompleted && f.Enemies.Count == spawned && !f.First.IsSpawning && !f.Waves.IsRunning,
                $"completion cancels {(simultaneous ? "simultaneous appearance gates" : "sequential spawn intervals")} without late enemies");
            f.Room.QueueFree(); await Frames(4);
        }

        f = await CompletionRoom(trigger: RoomCompletionTrigger.ChestOpeningStarted); f.First.SpawnCount = 1;
        f.Waves.StartWaves(); await CompletionWait(() => f.Enemies.Count == 1, "chest-trigger encounter spawns its enemy");
        var openingChest = f.Room.GetNode<RewardChest>("RewardChest");
        Check(openingChest.TryUnlockAndOpen(_player) && f.Completion.IsCompleted && !openingChest.IsOpened,
            "optional chest mode finishes on an accepted opening request before the animation pays its reward");
        await CompletionWait(() => openingChest.IsOpened, "the chest still finishes its animation and drops independently");
        f.Room.QueueFree(); await Frames(4);

        await CompletionAttackArtifactsRules();
        await CorridorGateRules();
        await AuthoredTraversalRoomRules();
    }

    private async Task CompletionAttackArtifactsRules()
    {
        var owner = new SampleEnemy(); var other = new SampleEnemy();
        ulong id = owner.GetInstanceId();
        var source = new Node2D(); EnemyAttackLifetime.Track(source, owner); _world.AddChild(source);
        var child = new Node2D(); EnemyAttackLifetime.Inherit(child, source); _world.AddChild(child);
        var unrelated = new Node2D(); EnemyAttackLifetime.Track(unrelated, other); _world.AddChild(unrelated);
        var bomb = new EmojiBoomEffect { Duration = 100, BoomDmgScene = CompletionBlank("ForbiddenCompletionExplosion") };
        EnemyAttackLifetime.Track(bomb, owner); _world.AddChild(bomb);
        source.QueueFree(); owner.Free(); other.Free(); await Frames(3);
        EnemyAttackLifetime.Clear(GetTree(), new[] { id }); await Frames(4);
        Check(!IsInstanceValid(child) && !IsInstanceValid(bomb) && IsInstanceValid(unrelated),
            "owner IDs clear inherited attacks even after the enemy dies while sparing other rooms");
        Check(!_world.GetChildren().Any(n => n.Name.ToString().StartsWith("ForbiddenCompletionExplosion")),
            "removing a completion bomb suppresses its normal exit-time explosion");
        unrelated.QueueFree(); await Frames(3);
    }

    private async Task AuthoredTraversalRoomRules()
    {
        _player.GlobalPosition = new Vector2(-30000, -30000);
        var room = GD.Load<PackedScene>("res://scenes/tests/BarrageCorridorFixture.tscn").Instantiate<Node2D>();
        room.Position = new Vector2(250000, 10000);
        var chest = room.GetNode<RewardChest>("RewardChest"); var authoredChestTransform = chest.Transform;
        var completion = room.GetNode<RoomCompletionController>("RoomCompletion");
        var waves = room.GetNode<WaveSpawnManager>("WaveSpawnManager");
        var gates = room.GetNode<CorridorGateController>("CorridorGates");
        var doors = gates.GetChildren().OfType<BattleExitGate>().ToArray();
        _world.AddChild(room); await Frames(3);
        Check(doors.Length == 2 && !gates.IsLocked && doors.All(g => g.CollisionLayer == 0 && !g.GetNode<Node2D>("GateSprite").Visible),
            "authored corridor starts with both local entrances open and holograms hidden");
        Check(waves.BattleArenaPath.IsEmpty, "corridor waves do not request BattleArena air walls");
        Rect2 Bounds(CollisionShape2D shape)
        {
            var local = shape.Shape.GetRect(); var result = new Rect2(shape.ToGlobal(local.Position), Vector2.Zero);
            foreach (var corner in new[] { local.End, local.Position + new Vector2(local.Size.X, 0), local.Position + new Vector2(0, local.Size.Y) })
                result = result.Expand(shape.ToGlobal(corner));
            return result;
        }
        for (int i = 0; i < doors.Length; i++)
        {
            var blocker = Bounds(doors[i].GetNode<CollisionShape2D>("CollisionShape2D"));
            var north = room.GetNode<CollisionShape2D>((i == 0 ? "partitionA" : "partitionA6") + "/StaticBody2D/CollisionShape2D");
            var south = room.GetNode<CollisionShape2D>((i == 0 ? "partitionA7" : "partitionA12") + "/StaticBody2D/CollisionShape2D");
            Check(blocker.Intersects(Bounds(north)) && blocker.Intersects(Bounds(south)),
                doors[i].Name + " spans the authored passage and overlaps both hedge colliders without a bypass gap");
        }
        Check(doors[0].GetNode<CollisionShape2D>("CollisionShape2D").Shape.GetInstanceId()
            != doors[1].GetNode<CollisionShape2D>("CollisionShape2D").Shape.GetInstanceId(),
            "each doorway has an independent editable collision shape");
        Check(room.GetNodeOrNull("Challenge") == null && chest.GetNodeOrNull("AccessPolicy") == null && chest.IsUnlocked,
            "the actual traversal room has an ordinary chest and no leftover challenge entry");
        var trigger = waves.TriggerArea!.GetNode<CollisionShape2D>("CollisionShape2D");
        _player.GlobalPosition = trigger.GlobalPosition + new Vector2(-3000, 0);
        await CompletionWait(() => waves.SpawnedEnemies.Count == 24, "entering the authored trigger spawns its 24 configured ranged enemies");
        Check(gates.IsLocked && doors.All(g => g.CollisionLayer == BattleExitGate.PlayerBarrierLayer)
            && !room.GetNode("BattleArena").GetChildren().OfType<BattleArenaBoundary>().Any(),
            "the actual trigger locks only its two corridor gates without creating rectangular arena boundaries");
        if (DisplayServer.GetName() != "headless")
        {
            var camera = new Camera2D { Position = doors[0].GlobalPosition, Zoom = Vector2.One * .45f }; _world.AddChild(camera);
            await Frames(4); await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
            GetViewport().GetTexture().GetImage().SavePng("res://.godot/challenge-check/corridor-gate-entrance.png");
            camera.Position = room.GlobalPosition + new Vector2(0, 300); camera.Zoom = Vector2.One * .08f;
            await Frames(3); await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
            GetViewport().GetTexture().GetImage().SavePng("res://.godot/challenge-check/corridor-gates-room.png");
            camera.QueueFree(); await Frames(2);
        }
        Check(!completion.IsCompleted && waves.IsRunning, "the entry trigger cannot prematurely complete the destination goal");
        Check(!chest.AllowCompanionOpen && chest.IsUnlocked, "entering combat ends delegation while keeping player access");
        var enemies = waves.SpawnedEnemies.ToArray();
        var outsider = GD.Load<PackedScene>("res://scenes/tests/RoomCompletionEnemy.tscn").Instantiate<SampleEnemy>();
        outsider.Position = chest.GlobalPosition + new Vector2(1000, 0); _world.AddChild(outsider);
        foreach (var enemy in enemies) enemy.LootTable = CompletionLoot();
        int score = _player.Score;
        _player.GlobalPosition = chest.GetNode<Area2D>("GoalArea").GlobalPosition; await Frames(8);
        Check(chest.Transform == authoredChestTransform && !chest.IsOpened && chest.CanInteract(_player),
            "authored chest placement and normal interaction remain intact");
        if (completion.CompletionTrigger == RoomCompletionTrigger.ChestOpeningStarted)
            Check(!completion.IsCompleted && gates.IsLocked, "authored chest-opening completion does not unlock gates on approach");
        chest.Interact(_player);
        Check(completion.IsCompleted && enemies.All(e => !IsInstanceValid(e) || e.IsDeadOrDying),
            "the authored completion condition kills all owned ranged enemies without player attacks");
        Check(!gates.IsLocked && doors.All(g => g.CollisionLayer == 0 && !g.GetNode<Node2D>("GateSprite").Visible),
            "actual room completion removes both holograms and their local blockers");
        Check(!outsider.IsDeadOrDying && _player.Score == score
            && CompletionLootCount == 0,
            "the actual room grants no automatic enemy rewards and leaves unrelated enemies alive");
        await CompletionWait(() => chest.IsOpened && room.GetChildren().Any(n => n is RewardPickup or Coin),
            "the actual traversal chest still opens by interaction and produces its configured reward");
        Check(!chest.TryUnlockAndOpen(_player), "the traversal chest remains a one-time reward");
        EnemyAttackLifetime.Clear(GetTree(), waves.SpawnedEnemyIds);
        outsider.QueueFree(); room.QueueFree(); await Frames(5);
    }

    private async Task CorridorGateRules()
    {
        async Task<(CompletionFixture Fixture, CorridorGateController Gates)> Fixture()
        {
            var f = await CompletionRoom();
            var gates = new CorridorGateController { Name = "CorridorGates" };
            var scene = GD.Load<PackedScene>("res://scenes/environments/HologramExitGate.tscn");
            foreach (string name in new[] { "EntranceGate", "ExitGate" })
            { var gate = scene.Instantiate<BattleExitGate>(); gate.Name = name; gate.Position = new Vector2(name == "EntranceGate" ? -400 : 400, 0); gates.AddChild(gate); }
            f.Room.AddChild(gates); await Frames(3); return (f, gates);
        }
        bool RayBlocked(BattleExitGate gate) => _world.GetWorld2D().DirectSpaceState.IntersectRay(
            PhysicsRayQueryParameters2D.Create(gate.ToGlobal(new Vector2(-150, 0)), gate.ToGlobal(new Vector2(150, 0)),
                BattleExitGate.PlayerBarrierLayer)).Count > 0;
        var a = await Fixture(); var b = await Fixture();
        var doors = a.Gates.GetChildren().OfType<BattleExitGate>().ToArray();
        Check(!a.Gates.IsLocked && doors.All(d => !RayBlocked(d)), "idle corridor gates have no physical player blocker");
        a.Fixture.Waves.StartWaves(); await Delay(.1);
        Check(a.Gates.IsLocked && doors.All(RayBlocked) && !b.Gates.IsLocked,
            "starting one encounter blocks both local crossings and leaves another room open");
        Check(doors.All(d => d.GetNode<AnimatedSprite2D>("GateSprite/Hologram/ObstructionWarning").IsPlaying()),
            "both WarmingC holograms play their blocked frame sequence");
        await Delay(1.1);
        Check(doors.All(d => IsInstanceValid(d.GetNodeOrNull("GateSprite/Hologram"))),
            "gate warnings persist past the effect scene's ordinary one-second lifetime");
        b.Fixture.Waves.StartWaves(); await Frames(3);
        a.Fixture.Completion.TryComplete(_player); await Delay(.05);
        Check(!a.Gates.IsLocked && doors.All(d => !RayBlocked(d)) && b.Gates.IsLocked,
            "completion releases only its own corridor while another encounter remains blocked");
        b.Fixture.Waves.EmitSignal(WaveSpawnManager.SignalName.WaveFailed, 0, "probe failure"); await Frames(2);
        Check(!b.Gates.IsLocked && b.Gates.GetChildren().OfType<BattleExitGate>().All(g => g.CollisionLayer == 0),
            "wave failure releases local gates instead of trapping the player");
        b.Fixture.Waves.EmitSignal(WaveSpawnManager.SignalName.WaveStarted, 0); await Frames(2);
        Check(!b.Gates.IsLocked, "late wave notifications cannot reclose a resolved gate controller");
        b.Fixture.Completion.TryComplete(_player);
        var original = GD.Load<PackedScene>("res://scenes/environments/BattleExitGate.tscn").Instantiate<BattleExitGate>();
        _world.AddChild(original); original.SetClosed(true);
        Check(original.CollisionLayer == BattleExitGate.PlayerBarrierLayer && original.GetNode<Sprite2D>("GateSprite").Visible,
            "the original F-room Sprite2D gate still closes after supporting a composite hologram visual");
        original.SetClosed(false); Check(original.CollisionLayer == 0 && !original.GetNode<Sprite2D>("GateSprite").Visible,
            "the original F-room gate still releases normally");
        var realPlayer = GD.Load<PackedScene>("res://scenes/actors/characters/main_character.tscn").Instantiate<SamplePlayer>();
        Check((realPlayer.CollisionMask & BattleExitGate.PlayerBarrierLayer) != 0,
            "the authored real player already collides with the same player-only gate layer");
        realPlayer.Free(); original.QueueFree(); a.Fixture.Room.QueueFree(); b.Fixture.Room.QueueFree(); await Frames(5);
    }
}
