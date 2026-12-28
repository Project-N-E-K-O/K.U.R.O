using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using Kuros.Actors.Enemies;
using Kuros.Actors.Enemies.Attacks;
using Kuros.Core;
using Kuros.Effects;
using Kuros.Environments;
using Kuros.Fx;
using Kuros.Managers;
using Kuros.Scenes;
using Kuros.UI;

public partial class ConsoleAllyProbe : Node2D
{
    private readonly List<SampleEnemy> _spawned = new();
    private readonly List<(Node Node, AttackContext Context)> _attacks = new();
    private EnemySpawnConsole _console = null!;
    private SamplePlayer _player = null!;
    private EnemySpawnConsoleWindow _window = null!;
    private int _requests;
    private bool _isolated;

    private static void Check(bool ok, string message)
    {
        if (!ok) throw new InvalidOperationException(message);
        GD.Print("[ConsoleAlly] PASS " + message);
    }

    private async Task Frames(int count = 1)
    {
        for (int i = 0; i < count; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
    }

    private async Task Until(Func<bool> condition, string message, int limit = 300)
    {
        for (int i = 0; i < limit && !condition(); i++) await Frames();
        Check(condition(), message);
    }

    private void Observe(Node node)
    {
        // 预警和枪口火光也可能带有上下文，只追踪实际投射物及落地伤害链。
        if (node is not (EnemyBullet or EnemyThrowProjectile or EmojiBoomEffect or BoomDmgEffect)) return;
        if (node is IAttackContextReceiver { AttackContext: { IsRestricted: true } context })
            _attacks.Add((node, context));
    }

    public override void _EnterTree()
    {
        _isolated = OS.GetEnvironment("APPDATA").Replace('\\', '/').Contains("/.godot/console-ally-check/", StringComparison.OrdinalIgnoreCase);
        if (!_isolated) return;
        foreach (var node in GetTree().Root.GetChildren())
        {
            if (node is EnemyStageWarmer enemies) enemies.EnemySceneDirs = new();
            if (node is ParticleEffectWarmer particles) particles.ScenesToWarm = new();
        }
    }

    public override async void _Ready()
    {
        if (!_isolated) { GD.PushError("Run via RunConsoleAllyChecks.ps1"); GetTree().Quit(1); return; }
        try
        {
            await Frames(2);
            GetTree().NodeAdded += Observe;
            await RunChecks();
            GD.Print("[ConsoleAlly] COMPLETE");
            GetTree().Quit();
        }
        catch (Exception error) { GD.PushError("[ConsoleAlly] FAIL " + error); GetTree().Quit(1); }
        finally { GetTree().NodeAdded -= Observe; }
    }

    private void ShowConsole()
    {
#if DEBUG
        if (!_console.DebugOpen(_player)) throw new InvalidOperationException("Player cannot interact with console");
#else
        throw new InvalidOperationException("ConsoleAllyProbe requires a Debug build");
#endif
    }

    private async Task Open(bool friendly = false, bool pauseAI = false, bool viaInteraction = false)
    {
        if (viaInteraction)
        {
            Input.ActionPress("interact");
            try { await Frames(2); }
            finally { Input.ActionRelease("interact"); }
        }
        else ShowConsole();
        await Frames(3); // 等旧行退出、暂停生效、布局更新。
        _window = UIManager.Instance.GetUI<EnemySpawnConsoleWindow>(nameof(EnemySpawnConsoleWindow));
        if (viaInteraction) Check(IsInstanceValid(_window) && _window.IsOpen, "interact opens the console in reach");
        Check(_window.IsOpen && _window.IsVisibleInTree() && GetTree().Paused &&
            _window.FriendlyCheckBox is { ButtonPressed: false }, "console opens paused in ordinary mode");
        _window.FriendlyCheckBox!.ButtonPressed = friendly;
        _window.DisableAICheckBox!.ButtonPressed = pauseAI;
    }

    private SpinBox Count(string model)
    {
        var scenes = _console.GetConfiguredEnemyScenes();
        int index = scenes.FindIndex(s => s.ResourcePath.EndsWith("/" + model + ".tscn", StringComparison.Ordinal));
        var rows = _window.EnemyListContainer!.FindChildren("*", "SpinBox", true, false).OfType<SpinBox>().ToArray();
        if (index < 0 || rows.Length != scenes.Count) throw new InvalidOperationException("Missing console row for " + model);
        return rows[index];
    }

    private async Task Capture(string name)
    {
        if (!OS.GetCmdlineUserArgs().Contains("--capture")) return;
        await Frames(5);
        Check(_window.IsOpen && _window.FriendlyCheckBox!.ButtonPressed, "friendly selection is visible");
        SaveFrame(name);
    }

    private void CaptureBattle(Node2D ally, Node2D target)
    {
        if (!OS.GetCmdlineUserArgs().Contains("--capture")) return;
        var previous = GetViewport().GetCamera2D();
        var zoom = GetViewportRect().Size.X / (Mathf.Abs(ally.GlobalPosition.X - target.GlobalPosition.X) + 600);
        var camera = new Camera2D { Zoom = Vector2.One * zoom,
            Position = ToLocal(ally.GlobalPosition.Lerp(target.GlobalPosition, .5f) + Vector2.Up * 140) };
        AddChild(camera);
        camera.MakeCurrent();
        camera.ForceUpdateScroll();
        try { SaveFrame("battle.png"); }
        finally
        {
            if (IsInstanceValid(previous)) previous!.MakeCurrent();
            camera.Free();
        }
    }

    private void SaveFrame(string name)
    {
        RenderingServer.ForceDraw(false);
        using var image = GetViewport().GetTexture().GetImage();
        var folder = System.IO.Path.GetDirectoryName(OS.GetEnvironment("APPDATA"))!;
        Check(image != null && image.SavePng(System.IO.Path.Combine(folder, name)) == Error.Ok, "captured " + name);
    }

    private async Task<SampleEnemy> Confirm(int count = 1)
    {
        int before = _spawned.Count;
        if (_window.ConfirmButton!.Disabled) throw new InvalidOperationException("Valid selection is disabled");
        _window.ConfirmButton.EmitSignal(Button.SignalName.Pressed);
        // 出场特效走后台加载，出场门控使用 Task.Delay。无头固定帧率不代表真实耗时。
        ulong deadline = Time.GetTicksMsec() + 10000;
        while ((_window.IsOpen || GetTree().Paused || _spawned.Count < before + count) &&
            Time.GetTicksMsec() < deadline) await Frames();
        Check(!_window.IsOpen && !GetTree().Paused && _spawned.Count == before + count,
            $"confirmed {count} actor(s) through the console and resumed play");
        return _spawned[before];
    }

    private async Task CheckBodyContacts(SampleEnemy ally, string model)
    {
        var saved = _player.GlobalPosition;
        var lane = ally.GlobalPosition;
        await Open(pauseAI: true);
        Count(model).Value = 1;
        var guard = await Confirm();
        guard.GlobalPosition = lane + Vector2.Right * 600;
        await Frames(4);

        // 每次从目标前方 180 像素走到身后。记录全程最大位移，避免终点恰好回到原处而漏报。
        async Task Walk(SampleEnemy actor, Vector2 direction, bool friendly)
        {
            var origin = actor.GlobalPosition;
            _player.GlobalPosition = origin - direction * 180;
            await Frames(3);
            var start = _player.GlobalPosition;
            var motion = direction * 360;
            bool playerHits = _player.MoveAndCollide(motion, true)?.GetCollider() == actor;
            bool actorHits = actor.MoveAndCollide(-motion, true)?.GetCollider() == _player;
            float peak = 0;
            for (int i = 0; i < Engine.PhysicsTicksPerSecond; ++i)
            {
                await ToSignal(GetTree(), SceneTree.SignalName.PhysicsFrame);
                _player.Velocity = motion;
                _player.MoveAndSlide();
                peak = Mathf.Max(peak, origin.DistanceTo(actor.GlobalPosition));
            }
            _player.Velocity = Vector2.Zero;
            await Frames(2);
            peak = Mathf.Max(peak, origin.DistanceTo(actor.GlobalPosition));
            float travel = (_player.GlobalPosition - start).Dot(direction);
            string metrics = $"player travel={travel:F2}, Guard3 drift={peak:F3}";
            if (friendly)
                Check(!playerHits && !actorHits && Mathf.Abs(travel - 360) < 1 && peak < .1f,
                    $"owner crosses idle ally {direction} without pushing, {metrics}");
            else
                Check(playerHits && actorHits && travel < 180, $"ordinary Guard3 still blocks the player, {metrics}");
        }

        await Walk(guard, Vector2.Right, false);
        foreach (var direction in new[] { Vector2.Right, Vector2.Left, Vector2.Up, Vector2.Down })
            await Walk(ally, direction, true);

        _player.GlobalPosition = saved;
        var npc = GD.Load<PackedScene>("res://scenes/actors/npc/SimpleNPC.tscn").Instantiate<GameActor>();
        npc.Position = ally.Position + Vector2.Left * 300;
        ally.GetParent().AddChild(npc);
        await Frames(4);
        Check(!_player.GetCollisionExceptions().Contains(ally) && ally.CollisionMask == guard.CollisionMask &&
            npc.CollisionLayer == _player.CollisionLayer && ally.MoveAndCollide(Vector2.Left * 400, true)?.GetCollider() == npc,
            "same-layer NPC remains solid without changing the player's exceptions or Guard3's movement mask");
        Check(ally.MoveAndCollide(Vector2.Right * 700, true)?.GetCollider() == guard &&
            ally.MoveAndCollide(Vector2.Down * 1000, true)?.GetCollider() is StaticBody2D,
            "ordinary enemy and test boundary still block the ally");

        // 暂停选招，隔离后撤状态，避免射击抢先截断退路检测。
        var controller = ally.FindChildren("*", "", true, false).OfType<EnemyAttackController>().Single();
        var previousMode = controller.ProcessMode;
        controller.ProcessMode = ProcessModeEnum.Disabled;
        _player.GlobalPosition = lane + Vector2.Left * 120;
        await Frames(3);
        ally.CombatProfile!.SetTarget(guard);
        Check(ally.StateMachine.ChangeState("KeepDistance"), "ally starts retreat with owner behind it");
        for (int i = 0; i < 19; ++i) await ToSignal(GetTree(), SceneTree.SignalName.PhysicsFrame);
        var retreat = ally.GlobalPosition - lane;
        Check(retreat.X < -120 && Mathf.Abs(retreat.Y) < .1f, $"ally retreats straight through owner, delta={retreat}");
        ally.CombatProfile.SetTarget(null);
        ally.StateMachine.ChangeState("Idle");
        ally.GlobalPosition = lane;
        _player.GlobalPosition = lane;
        await CheckWallPassage(ally, guard);
        controller.ProcessMode = previousMode;
        _player.GlobalPosition = saved;
        npc.QueueFree();
        guard.QueueFree();
        ally.GlobalPosition = lane;
        await Frames(6);
    }

    private async Task CheckWallPassage(SampleEnemy ally, SampleEnemy guard)
    {
        var wallScene = GD.Load<PackedScene>("res://resources/effects/FireWallA.tscn");
        // 两次用同一个墙片场景。身体位于同一条水平线的两端，等墙片恢复碰撞再实测。
        foreach (bool friendly in new[] { false, true })
        {
            var wall = wallScene.Instantiate<MeetingBarrier>();
            if (friendly)
            {
                ally.CombatProfile!.SetTarget(guard);
                var context = AttackContext.Capture(ally);
                Check(context?.IsRestricted == true && AttackContext.TryBind(wall, ally, context),
                    "wall receives the same deployment before entering the tree");
                ally.CombatProfile.SetTarget(null);
            }
            var center = (ally.GlobalPosition + guard.GlobalPosition) * .5f;
            DestructionVisuals.PlaceAndAdd(wall, ally.GetParent(), center + Vector2.Up * 190);
            await Frames(Mathf.CeilToInt(wall.CollisionEnableDelay * Engine.PhysicsTicksPerSecond) + 5);
            var body = wall.GetNode<StaticBody2D>(wall.StaticBodyPath);
            bool Blocked(GameActor actor) => actor.MoveAndCollide(center - actor.GlobalPosition, true)?.GetCollider() == body;
            Check(Blocked(guard) && Blocked(ally) != friendly && Blocked(_player) != friendly,
                friendly ? "friendly wall lets its owner and caster through and keeps blocking opponents"
                         : "ordinary wall still blocks all three actors");
            wall.QueueFree();
            await Frames(3);
        }
    }

    private async Task RunChecks()
    {
        const string ordinary = "Enemy_Normal_guard1", supported = "Enemy_Normal_guard3";
        var room = new Node2D { Name = "Range", Position = new(150, 210) };
        AddChild(room);
        room.AddChild(new RoomScope2D { Bounds = new Rect2(-1200, -2000, 7500, 4500) });
        _console = GD.Load<PackedScene>("res://scenes/actors/etc/EnemySpawnConsole.tscn").Instantiate<EnemySpawnConsole>();
        _console.EnemyAppearDelay = .05f;
        _player = GD.Load<PackedScene>("res://scenes/actors/characters/main_character.tscn").Instantiate<SamplePlayer>();
        _player.Position = _console.Position + new Vector2(180, 100);
        room.AddChild(_player);
        _player.StateMachine.ProcessMode = ProcessModeEnum.Disabled;
        if (OS.GetCmdlineUserArgs().Contains("--skills"))
        {
            // 这里只读取控制台目录。玩家被长距离击退时不能触发测试区的自动清场和回血。
            var catalog = _console.GetConfiguredEnemyScenes();
            _console.Free();
            await Frames(10);
            await CheckSkills(room, catalog);
            return;
        }
        _console.SpawnStarted += () => _requests++;
        _console.EnemySpawned += (node, _) => _spawned.Add((SampleEnemy)node);
        room.AddChild(_console);
        await Frames(10);
        if (OS.GetCmdlineUserArgs().Contains("--catalog"))
        {
            await CheckCatalog(room);
            return;
        }

        await Open(pauseAI: true, viaInteraction: true);
        Count(ordinary).Value = 2;
        var far = await Confirm(2);
        var near = _spawned[1];
        Check(_spawned.All(e => e is EnemyNormalGuard1 && e.CombatProfile == null && e.IsInGroup("enemies")),
            "ordinary Guard1 batch remains hostile");
        var center = _console.GetNode<Area2D>(_console.SpawnAreaPath).GlobalPosition + _console.EnemySpawnOffset;
        far.GlobalPosition = center + new Vector2(1100, 0);
        near.GlobalPosition = center + new Vector2(100, 0);

        await Open(pauseAI: true);
        const string boss = "Enemy_B1_thin";
        var unsupported = Count(boss);
        unsupported.Value = Count(supported).Value = 1;
        _window.FriendlyCheckBox!.ButtonPressed = true;
        Check(_window.ConfirmButton!.Disabled && _window.ValidationLabel!.Text.Contains(boss),
            "toggling friendly after entering counts identifies unsupported models");
        _window.FriendlyCheckBox.ButtonPressed = false;
        Check(!_window.ConfirmButton.Disabled && unsupported.Value == 1 && Count(supported).Value == 1,
            "switching back keeps counts and restores ordinary spawning");
        _window.FriendlyCheckBox.ButtonPressed = true;
        int requests = _requests;
        _window.ConfirmButton!.EmitSignal(Button.SignalName.Pressed);
        await Frames(3);
        Check(_window.IsOpen && _window.ConfirmButton.Disabled && _window.ValidationLabel!.Visible &&
            _requests == requests && _spawned.Count == 2, "unsupported mixed request stays open without partial spawn");
        await Capture("unsupported.png");
        unsupported.Value = 0;
        var paused = await Confirm();
        paused.GlobalPosition = center + new Vector2(-600, 450);
        await Frames(130);
        Check(paused is EnemyNormalGuard3 && paused.CombatProfile?.Beneficiary == _player &&
            paused.CombatTarget == null && _attacks.Count == 0, "paused ally neither acquires a target nor attacks");
        await CheckBodyContacts(paused, supported);

        // 另一个房间的敌人落在同一片测试区内，实际距离比两名本房敌人都近。
        var other = new Node2D { Name = "Adjacent", Position = center + new Vector2(-850, -200) };
        AddChild(other);
        other.AddChild(new RoomScope2D { Bounds = new Rect2(-100, -100, 200, 200) });
        var outside = _console.GetConfiguredEnemyScenes().Single(s => s.ResourcePath.EndsWith("/" + ordinary + ".tscn")).Instantiate<SampleEnemy>();
        other.AddChild(outside);
        outside.StateMachine.ProcessMode = ProcessModeEnum.Disabled;
        foreach (var move in outside.GetChildren().OfType<EnemyChaseMovement>()) move.ProcessMode = ProcessModeEnum.Disabled;
        await Open();
        Count(supported).Value = 1;
        _window.FriendlyCheckBox!.ButtonPressed = true;
        await Capture("friendly.png");
        var ally = await Confirm();
        var profile = ally.CombatProfile;
        Check(ally is EnemyNormalGuard3 && profile?.Beneficiary == _player && !ally.IsInGroup("enemies") &&
            !ally.GrantsScore && ally.GlobalPosition.DistanceTo(outside.GlobalPosition) < ally.GlobalPosition.DistanceTo(near.GlobalPosition),
            "active Guard3 belongs to the player and is excluded from encounter enemies");
        await Until(() => ally.CombatTarget == near, "nearest legal enemy wins over list order and the closer foreign room");
        near.QueueFree();
        await Until(() => ally.CombatTarget == far, "losing the nearest enemy retargets the remaining enemy");
        far.QueueFree();
        await Frames(135);
        Check(ally.CombatTarget == null && _attacks.Count == 0, "no legal target leaves the ally idle");

        // 移开两名旁观者，仍保留重叠房间和测试区。后续省略遮挡角色的出场特效。
        other.Position = center + new Vector2(-1650, -650);
        paused.GlobalPosition = center + new Vector2(1000, 600);
        _console.BackEffectScenePath = _console.FrontEffectScenePath = string.Empty;
        await Open(pauseAI: true);
        Count(ordinary).Value = 1;
        var next = await Confirm();
        await Until(() => next.CombatProfile == null && ally.CombatTarget == next, "new ordinary enemy reactivates the ally");
        CaptureBattle(ally, next);
        await Until(() => _attacks.Any(a => a.Context.Attacker == ally && IsInstanceValid(a.Node) &&
            a.Node is EnemyBullet or EnemyThrowProjectile), "autonomous ally launches a real attack", 480);
        var shot = _attacks.Last(a => a.Context.Attacker == ally);
        await Open();
        Check(IsInstanceValid(shot.Node) && shot.Context.ResolveTarget() == next, "clear command has a live projectile to remove");
        _window.KillAllEnemiesButton!.EmitSignal(Button.SignalName.Pressed);
        if (_window.IsOpen) _window.CancelButton!.EmitSignal(Button.SignalName.Pressed);
        await Frames(160);
        Check(!GetTree().Paused && !IsInstanceValid(ally) && !IsInstanceValid(paused) &&
            (!IsInstanceValid(next) || next.IsDeadOrDying), "clear removes active and paused allies and kills ordinary enemies");
        Check(profile!.IsCancelled && !IsInstanceValid(shot.Node) && _attacks.Count == 1,
            "cleared projectile cannot deal delayed damage or spawn descendants");
        Check(IsInstanceValid(outside) && !outside.IsDeadOrDying && outside.CurrentHealth == outside.MaxHealth,
            "clear preserves the enemy in the overlapping room");
        await CheckConsoleOwnership(room, supported);
    }

    private async Task CheckConsoleOwnership(Node2D room, string model)
    {
        int before = _spawned.Count, requests = _requests;
        _console.EnemyAppearDelay = .3f;
        await Open(friendly: true);
        Count(model).Value = 2;
        _window.ConfirmButton!.EmitSignal(Button.SignalName.Pressed);
        Check(_requests == requests + 1 && _spawned.Count == before, "batch has started but actors are still pending");
        ShowConsole(); // 在同一帧清除，避免渲染帧时长影响与出场门控的先后关系。
        _window.KillAllEnemiesButton!.EmitSignal(Button.SignalName.Pressed);
        if (_window.IsOpen) _window.CancelButton!.EmitSignal(Button.SignalName.Pressed);
        await Task.Delay(450);
        await Frames(4);
        Check(_spawned.Count == before && !GetTree().Paused, "pending batch cannot repopulate a cleared console");

        var first = _console;
        var shared = _window;
        var second = GD.Load<PackedScene>(first.SceneFilePath).Instantiate<EnemySpawnConsole>();
        second.Name = "AlternativeConsole";
        second.Position = first.Position + new Vector2(75, 30);
        second.Rotation = .06f;
        var shape = second.GetNode<Area2D>(second.SpawnAreaPath).GetChildren().OfType<CollisionShape2D>().Single();
        shape.Name = "AlternativeShape";
        shape.Position = new Vector2(10, -65);
        second.CreateTestAreaBoundary = false;
        second.BackEffectScenePath = second.FrontEffectScenePath = string.Empty;
        second.EnemyAppearDelay = 0;
        int secondRequests = 0;
        second.SpawnStarted += () => secondRequests++;
        second.EnemySpawned += (node, _) => _spawned.Add((SampleEnemy)node);
        room.AddChild(second);
        await Frames(8);
        await Open();
        _console = second;
        await Open(friendly: true, pauseAI: true);
        Count(model).Value = 1;
        var actor = await Confirm();
        var offset = ((RectangleShape2D)shape.Shape).Size.X * second.FriendlyColumnShift / 2f;
        Check(actor.GlobalPosition.DistanceTo(shape.ToGlobal(new Vector2(offset, 0)) + second.EnemySpawnOffset) < 1f,
            "friendly spawn follows the transformed and renamed area shape");
        Check(_window == shared && secondRequests == 1 && _requests == requests + 1 &&
            actor.CombatProfile?.Beneficiary == _player, "shared window delivers one request only to its current console");
        _console = first;
        await Open();
        first.QueueFree();
        await Frames(6);
        Check(!shared.IsOpen && !shared.Visible && !GetTree().Paused && PauseManager.Instance.PauseCount == 0 &&
            IsInstanceValid(actor), "unloading the open console releases pause and preserves the other console's ally");
        second.QueueFree();
        await Frames(4);
        Check(!IsInstanceValid(actor), "unloading the second console recalls its own ally");
    }
}
