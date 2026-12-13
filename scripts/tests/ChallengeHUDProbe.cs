using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using Kuros.Controllers;
using Kuros.Core;
using Kuros.Items.World;
using Kuros.Managers;
using Kuros.Systems.Challenges;
using Kuros.UI;

public partial class ChallengeRoomProbe
{
    private int _hudRoomIndex;
    private async Task<(Node2D Room, ChallengeRoomController Challenge, List<Node> Enemies)> HUDRoom(params ChallengeDefinition[] definitions)
    {
        var room = GD.Load<PackedScene>("res://scenes/newlevels/C_challenge_01.tscn").Instantiate<Node2D>();
        room.Position = new Vector2(15000 + _hudRoomIndex++ * 15000, 15000);
        room.GetNode("RewardChest").Free(); // 本专项只测试状态显示，不让奖励选牌打断HUD验证。
        var challenge = room.GetNode<ChallengeRoomController>("Challenge");
        challenge.Definitions = new(definitions);
        challenge.Settings = new ChallengeSettings { MaximumObjectives = definitions.Length, MinimumSecondsPerWave = 0,
            SingleObjectiveWeight = definitions.Length == 1 ? 1 : 0,
            TwoObjectiveWeight = definitions.Length == 2 ? 1 : 0,
            ThreeObjectiveWeight = definitions.Length == 3 ? 1 : 0 };
        var spawner = room.GetChildren().OfType<EnemySpawnManager>().First();
        challenge.BaseWaves = new() { new WaveSpawnEntry { SpawnerPaths = new() { new("../" + spawner.Name) } } };
        var waves = room.GetNode<WaveSpawnManager>("WaveSpawnManager");
        waves.WaveClearDelay = 0; waves.PollInterval = .01f; waves.LogWaveEvents = false;
        var blank = new PackedScene(); var fx = new Node2D(); blank.Pack(fx); fx.Free();
        spawner.EnemyVariants = new(); spawner.EnemyScenes = new() { GD.Load<PackedScene>("res://scenes/tests/ChallengeProbeEnemy.tscn") };
        spawner.SpawnCount = 5; spawner.EnemyAppearDelay = .01f; spawner.EnableSmartSpawnPlacement = false;
        spawner.ObstacleCheckMask = 0; spawner.SpawnBackEffectScene = blank; spawner.SpawnFrontEffectScene = blank;
        var enemies = new List<Node>(); spawner.EnemySpawned += (enemy, _) => enemies.Add(enemy);
        _world.AddChild(room); await Frames(3);
        return (room, challenge, enemies);
    }

    private async Task ChallengeHUDRules()
    {
        var hudScene = GD.Load<PackedScene>("res://scenes/ui/hud/ChallengeHUD.tscn");
        var hud = hudScene.Instantiate<ChallengeHUD>();
        var layer = new CanvasLayer { Name = "ChallengeHUDTestLayer", Layer = 1, ProcessMode = ProcessModeEnum.Pausable };
        AddChild(layer); layer.AddChild(hud); hud.SetViewer(_player);
        var title = hud.GetNode<Label>("Content/Title");
        var wave = hud.GetNode<Label>("Content/Wave");
        var time = hud.GetNode<Label>("Content/Time");
        var goals = hud.GetNode<VBoxContainer>("Content/Objectives");
        var status = hud.GetNode<Label>("Content/Status");
        Check(!hud.Visible && hud.Source == null && hud.ObjectiveRowScene != null,
            "the standalone HUD starts hidden and uses an editable objective row scene");
        Check(hud.MouseFilter == Control.MouseFilterEnum.Ignore
            && hud.FindChildren("*", "Control", true, false).Cast<Control>().All(c => c.MouseFilter == Control.MouseFilterEnum.Ignore),
            "all challenge HUD controls pass through gameplay mouse input");
        var timed = Definition(ChallengeObjectiveKind.TimedClear); timed.DisplayName = "限时清场"; timed.TimeLimit = 60;
        var damage = Definition(ChallengeObjectiveKind.DamageLimit); damage.DisplayName = "限伤挑战";
        var furniture = Definition(ChallengeObjectiveKind.PreserveFurniture); furniture.DisplayName = "设施保护";
        var a = await HUDRoom(timed, damage, furniture);
        _player.GlobalPosition = a.Room.GetNode<Node2D>("BattleArena").GlobalPosition;
        await Delay(.15);
        Check(!hud.Visible && a.Challenge.GetNodeOrNull("ChallengeHUD") == null
            && !a.Challenge.GetChildren().Any(n => n is CanvasLayer),
            "ready rooms no longer construct a local CanvasLayer or show progress before starting");
        Check(a.Challenge.StartChallenge(_player), "the first HUD fixture starts its three-objective challenge");
        await CompletionWait(() => a.Enemies.Count == 5 && hud.Source == a.Challenge && hud.Visible,
            "the single screen HUD binds the active challenge for its viewer");
        Check(title.Text == a.Challenge.ChallengeName && wave.Visible && wave.Text == "波次 1/1"
            && time.Visible && time.Text.StartsWith("剩余时间"),
            "challenge name, wave count and countdown are separate visible labels");
        Check(goals.GetChildren().OfType<Label>().Count(l => l.Visible) == 3,
            "all selected objective rows display together without duplicating a HUD");
        int target = a.Challenge.Run!.Definitions.Single(d => d.Objective == ChallengeObjectiveKind.PreserveFurniture).TargetCount;
        var item = a.Room.FindChildren("*", "", true, false).OfType<RigidBodyWorldItemEntity>()
            .First(i => i.ItemDefinition?.IsFurniture == true && a.Challenge.ContainsWorldPoint(i.PlatformGroundPosition));
        item.QueueFree(); _player.TakeDamage(1, bypassMergeWindow: true); await Delay(.15);
        var texts = goals.GetChildren().OfType<Label>().Where(l => l.Visible).Select(l => l.Text).ToArray();
        Check(texts.Contains($"受伤次数 1/{damage.MaxDamageHits}")
            && texts.Contains($"剩余家具 {a.Challenge.CountFurniture()} 件 / 至少 {target} 件") && texts.All(t => !t.Contains('%')),
            "HUD progress uses actual damage counts and the locked numeric furniture threshold");
        Check(a.Challenge.Run.State == ChallengeState.Running && a.Challenge.Run.Results.Count == 0,
            "refreshing HUD snapshots cannot settle objectives before clearing");
        title.AddThemeFontSizeOverride("font_size", 41);
        float left = hud.GetNode<Control>("Content").OffsetLeft;
        await Delay(.15);
        Check(title.GetThemeFontSize("font_size") == 41 && hud.GetNode<Control>("Content").OffsetLeft == left,
            "runtime refresh preserves scene-authored font and layout overrides");
        title.AddThemeFontSizeOverride("font_size", 30);
        GetTree().Paused = true;
        double elapsed = a.Challenge.Run.Elapsed; string pausedText = time.Text;
        await Delay(.2);
        Check(a.Challenge.Run.Elapsed == elapsed && time.Text == pausedText,
            "pausing stops challenge timing and does not advance the countdown in the HUD");
        GetTree().Paused = false;
        if (DisplayServer.GetName() != "headless")
        {
            var camera = new Camera2D { Position = a.Room.GlobalPosition, Zoom = Vector2.One * .25f }; _world.AddChild(camera);
            await Frames(4); await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
            GetViewport().GetTexture().GetImage().SavePng("res://.godot/challenge-check/challenge-hud.png");
            camera.QueueFree();
        }
        _player.GlobalPosition += new Vector2(10000, 10000); await Frames(3);
        Check(!hud.Visible && hud.Source == null, "leaving the challenge area immediately hides its progress");
        _player.GlobalPosition = a.Room.GetNode<Node2D>("BattleArena").GlobalPosition; await Delay(.15);
        Check(hud.Visible && hud.Source == a.Challenge, "returning resumes the same challenge without restarting it");

        var counter = Definition(ChallengeObjectiveKind.Counters); counter.DisplayName = "反制挑战";
        var b = await HUDRoom(counter); _player.GlobalPosition = b.Room.GetNode<Node2D>("BattleArena").GlobalPosition;
        Check(b.Challenge.StartChallenge(_player), "the second room can run its independent challenge");
        await CompletionWait(() => b.Enemies.Count == 5 && hud.Source == b.Challenge, "moving rooms switches the single HUD to the matching active source");
        Check(!time.Visible && goals.GetChildren().OfType<Label>().Count(l => l.Visible) == 1,
            "untimed challenges hide the timer and unused objective rows");
        b.Challenge.Run!.RecordCounter(); await Delay(.15);
        Check(goals.GetChildren().OfType<Label>().Single(l => l.Visible).Text == $"反制次数 1/{counter.TargetCount}",
            "counter progress updates from the challenge facts");
        hud.ShowElapsedForUntimed = true; await Delay(.15);
        Check(time.Visible && time.Text.StartsWith("已用时间"), "optional untimed elapsed display can be enabled independently");
        hud.ShowElapsedForUntimed = false;
        b.Challenge.Run.Fail("测试中断"); await Delay(.15);
        Check(b.Challenge.CombatActive && hud.Visible && status.Visible && !goals.Visible
            && status.Text.Contains("清场后解除封锁"), "failed challenges keep a clear status while the remaining battle continues");
        foreach (var enemy in b.Enemies) if (IsInstanceValid(enemy)) enemy.QueueFree();
        await CompletionWait(() => !b.Challenge.CombatActive && !hud.Visible, "finishing failed combat removes its progress HUD");
        _player.GlobalPosition = a.Room.GetNode<Node2D>("BattleArena").GlobalPosition; await Delay(.15);
        foreach (var enemy in a.Enemies) if (IsInstanceValid(enemy)) enemy.QueueFree();
        await CompletionWait(() => a.Challenge.Run.State == ChallengeState.Succeeded && !hud.Visible,
            "successful clearing also removes the HUD without changing challenge settlement");
        a.Room.QueueFree(); b.Room.QueueFree(); await Frames(4);

        var puzzle = Definition(ChallengeObjectiveKind.External); puzzle.DisplayName = "机关挑战";
        var c = await HUDRoom(puzzle); _player.GlobalPosition = c.Room.GetNode<Node2D>("BattleArena").GlobalPosition;
        Check(c.Challenge.StartChallenge(_player), "external challenges remain independent of enemy waves");
        await Delay(.15);
        Check(hud.Source == c.Challenge && hud.Visible && !wave.Visible && !time.Visible && !status.Visible,
            "puzzle progress hides wave and time rows and resets the previous failure style");
        c.Room.QueueFree(); await Frames(4);
        Check(!hud.Visible && hud.Source == null, "unloading an active room clears the cached HUD source safely");
        var preview = GD.Load<PackedScene>("res://scenes/tests/ChallengeHUDPreview.tscn").Instantiate<Control>();
        layer.AddChild(preview); await Frames(3);
        var previewHud = preview.GetNode<ChallengeHUD>("ChallengeHUD");
        Check(previewHud.PreviewMode && previewHud.Visible && !previewHud.IsProcessing(),
            "the F6 preview displays editable example labels without a player, challenge or ticking logic");
        layer.QueueFree(); await Frames(4);
    }
}
