using System.Linq;
using System.Threading.Tasks;
using Godot;
using Kuros.Actors.Enemies.Attacks;
using Kuros.Actors.Heroes;
using Kuros.Audio;
using Kuros.Controllers;
using Kuros.Core;
using Kuros.Core.Effects;
using Kuros.Core.Events;
using Kuros.Managers;
using Kuros.Scenes;

namespace Kuros.Tests;

public partial class AudioProbe
{
    // 只排除由物理帧、朝向与 AI 感知决定的选招条件。起手、预热、反制及清理仍走正式模板。
    private partial class CombatProbeAttack : EnemyAttackTemplate
    {
        protected override bool CanStartCore() => true;
    }

    private async Task CheckBattleSounds()
    {
        await WaitForAudio(() => _audio.ActiveCount == 0, 3000);
        var room = new Node2D { Name = "ArenaParent", Position = new(300, -400) };
        AddChild(room);
        var bounds = new Rect2(-800, -500, 1600, 1000);
        room.AddChild(new RoomScope2D { Bounds = bounds });
        room.AddChild(new RoomScope2D { Bounds = bounds, Position = new(bounds.Size.X, 0) });
        var listener = new Node2D();
        room.AddChild(listener);
        listener.AddToGroup(_audio.ListenerGroup);
        bool Playing(string id) => _audio.GetChildren().OfType<AudioStreamPlayer>()
            .Any(p => p.Stream == _audio.CueLibrary!.GetCue("combat." + id)!.Stream);
        BattleArena Arena(Vector2 position)
        {
            var arena = new BattleArena { ManualTriggerMode = true, Position = position };
            room.AddChild(arena);
            arena.SetForceLock(true);
            arena.TriggerBattleOnce(0);
            return arena;
        }
        var other = Arena(new(1600, 0));
        other.SetForceLock(false);
        Check(_audio.ActiveCount == 0, "centered combat cues ignore adjacent arenas");
        var cancelled = Arena(Vector2.Zero);
        cancelled.TriggerBattleOnce(0);
        Check(Playing("start") && _audio.ActiveCount == 1, "one battle start when the arena locks");
        room.RemoveChild(cancelled);
        cancelled.Free();
        Check(!Playing("end"), "arena unload cannot claim a victory");
        var interrupted = Arena(Vector2.Zero);
        var waves = new WaveSpawnManager { BattleArenaPath = new NodePath("../" + interrupted.Name) };
        room.AddChild(waves);
        int released = 0;
        interrupted.BattleEnded += () => ++released;
        room.RemoveChild(waves);
        waves.Free();
        Check(released == 1 && !Playing("end"), "wave teardown releases the arena without clear audio");
        var live = Arena(Vector2.Zero);
        live.SetForceLock(false);
        Check(Playing("end"), "arena unlock after combat plays the clear cue");
        var spawner = new EnemySpawnManager { EnableTrigger = false, Position = new(1600, 0) };
        room.AddChild(spawner);
        var guard = GD.Load<PackedScene>("res://scenes/actors/characters/Enemy_Normal_guard1.tscn");
        AudioStreamPlayer2D[] Spawns() => _audio.GetChildren().OfType<AudioStreamPlayer2D>()
            .Where(p => p.Stream == _audio.CueLibrary!.GetCue("combat.spawn")!.Stream).ToArray();
        spawner.SpawnEnemy(guard, spawner.GlobalPosition, 0);
        Check(Spawns().Length == 0, "an enemy appearing next door is silent");
        var arrival = room.ToGlobal(new(469, 75));
        spawner.SpawnEnemy(guard, arrival, 1);
        spawner.SpawnEnemy(guard, arrival + Vector2.Left * 360, 2);
        var sounds = Spawns();
        Check(sounds.Length == 1 && sounds[0].GlobalPosition.IsEqualApprox(arrival),
            "a spawn burst uses the first real arrival point, not the spawner");
        room.QueueFree();
        await Frames(4);
        Check(_audio.ActiveCount == 0, "both spatial and centered combat sounds retire with room");
    }

    private async Task CheckCombatSounds()
    {
        int Voices(string id)
        {
            var cue = _audio.CueLibrary!.GetCue("combat." + id)!;
            return _audio.GetChildren().OfType<AudioStreamPlayer2D>().Count(p =>
                p.Stream != null && (p.Stream == cue.Stream || cue.Variants.Contains(p.Stream)));
        }

        await WaitForAudio(() => _audio.ActiveCount == 0, 3000);
        var world = new Node2D { Name = "RenamedArena", Position = new(-230, 180) };
        AddChild(world);
        var bounds = new Rect2(-800, -500, 1600, 1000);
        world.AddChild(new RoomScope2D { Bounds = bounds });
        world.AddChild(new RoomScope2D { Bounds = bounds, Position = new(bounds.Size.X, 0) });
        var player = GD.Load<PackedScene>("res://scenes/actors/characters/main_character.tscn").Instantiate<MainCharacter>();
        world.AddChild(player);
        var guard = GD.Load<PackedScene>("res://scenes/actors/characters/Enemy_Normal_guard1.tscn");
        SampleEnemy Spawn(Vector2 offset)
        {
            var enemy = guard.Instantiate<SampleEnemy>();
            enemy.Position = offset;
            world.AddChild(enemy);
            foreach (var motion in enemy.GetChildren().OfType<EnemyChaseMovement>())
                motion.ProcessMode = ProcessModeEnum.Disabled;
            enemy.StateMachine!.ProcessMode = ProcessModeEnum.Disabled;
            return enemy;
        }
        var front = Spawn(new(470, -90));
        var back = Spawn(new(-400, 130));
        var neighbor = Spawn(new(1300, 80));
        // 在同一帧内驱动所有招式，不等待物理重叠回调或自主行动。
        void Verify(bool ok, string label)
        {
            if (!ok)
            {
                var listeners = GetTree().GetNodesInGroup(_audio.ListenerGroup)
                    .Select(n => n.GetPath().ToString());
                var sources = _audio.GetChildren().OfType<AudioStreamPlayer2D>()
                    .Where(p => p.Stream != null).Select(p => $"{p.Stream!.ResourcePath}@{p.GlobalPosition}");
                label += $" (paused={GetTree().Paused}, listeners=[{string.Join(", ", listeners)}], " +
                    $"front={front.GlobalPosition}, player={player.GlobalPosition}, " +
                    $"sameRoom={AudioManager.IsInListenerRoom(front)}, active={_audio.ActiveCount}, " +
                    $"sources=[{string.Join(", ", sources)}])";
            }
            Check(ok, label);
        }
        Verify(GetTree().GetNodesInGroup(_audio.ListenerGroup).Count == 1 &&
            AudioManager.IsInListenerRoom(front) && AudioManager.IsInListenerRoom(back) &&
            !AudioManager.IsInListenerRoom(neighbor), "combat fixture has one listener in the expected room");
        Verify(_audio.ActiveCount == 0 && !GetTree().Paused, "combat fixture starts unpaused and silent");

        bool Hit(SampleEnemy target, DamageSource source = DamageSource.DirectAttack) =>
            target.TakeDamage(1, player.GlobalPosition, player, source, bypassMergeWindow: true);

        Check(Hit(neighbor) && Voices("hit") == 0, "combat impact from adjacent room is silent");
        front.ActiveImmunities |= ImmunityFlags.NonThrowableDamage;
        Check(!Hit(front) && Voices("hit") == 0, "immune enemy has no hit feedback");
        front.ActiveImmunities &= ~ImmunityFlags.NonThrowableDamage;

        var attack = new CombatProbeAttack
        {
            AnimationName = "",
            StunInterruptOnDamage = true, InterruptDamageSources = DamageSourceFilter.Throwable,
            StunDuringWarmup = true
        };
        front.AddChild(attack);
        attack.Initialize(front);
        Verify(attack.TryStart(), "first combat attack enters warmup");
        Verify(Voices("warning") == 1 && Voices("counter") == 0,
            "real attack warmup warns without crediting a counter");
        var other = new CombatProbeAttack { AnimationName = "" };
        back.AddChild(other);
        other.Initialize(back);
        Verify(other.TryStart(), "second combat attack enters warmup");
        Verify(Voices("warning") == 2, "different warning directions remain audible");
        other.Cancel();
        Check(Voices("warning") == 1, "canceling one attack cannot silence the other warning");
        Check(Hit(front, DamageSource.ThrowImpact) && !attack.IsRunning && Voices("warning") == 0 &&
            Voices("counter") == 1 && Voices("hit") == 0, "counter interrupts its own warning and replaces the hit");
        Check(Hit(back) && Voices("hit") == 1, "counter does not merge away a different same-frame impact");

        var shield = ChargeShieldController.GetOrCreate(player);
        shield.Apply(this, 1, null, null, 1, Colors.White, 0, 1);
        int hp = player.CurrentHealth;
        bool Strike() => player.TakeDamage(1, back.GlobalPosition, back, bypassMergeWindow: true);
        int blocks = 0;
        void CountBlock(GameActor actor) { if (actor == player) ++blocks; }
        CombatFeedbackEvents.ShieldBlocked += CountBlock;
        try
        {
            Check(!Strike() && !Strike() && player.CurrentHealth == hp && blocks == 1 &&
                Voices("shield") == 1 && Voices("hurt") == 0, "only the first absorbed hit sounds during a shield window");
        }
        finally { CombatFeedbackEvents.ShieldBlocked -= CountBlock; }
        shield.ClearIfOwned(this);
        Check(Strike() && player.CurrentHealth < hp && Voices("hurt") == 1, "unshielded player takes real damage");
        Check(back.TakeDamage(back.CurrentHealth, player.GlobalPosition, player, bypassMergeWindow: true) &&
            back.CurrentHealth == 0 && Voices("defeat") == 1, "lethal damage plays defeat feedback");
        player.ClearHitInvincibility();
        Check(player.TakeDamage(player.CurrentHealth, front.GlobalPosition, front, bypassMergeWindow: true) &&
            player.CurrentHealth == 0 && Voices("down") == 1, "lethal player damage uses its own cue");

        world.QueueFree();
        await Frames(4);
        Check(_audio.ActiveCount == 0, "unloading combat room stops all of its voices");
    }
}
