using System;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using Kuros.Actors.Enemies.Attacks;
using Kuros.Builds.BuildCore;
using Kuros.Builds.Replica;
using Kuros.Actors.Heroes;
using Kuros.Items;
using Kuros.Managers;
using Kuros.Systems.Inventory;
using Kuros.UI;
using Kuros.Core;
using Kuros.Core.Effects;
using Kuros.Fx;
using Kuros.Scenes;
using Kuros.Systems;

/// <summary>使用真实核心配置、玩家输入和死亡流程验证投影。两个房间在同一物理世界重叠。</summary>
public partial class ReplicaCoreProbe : Node2D
{
    private bool _isolated;
    private int _checks;

    public override void _EnterTree()
    {
        _isolated = new[] { "APPDATA", "LOCALAPPDATA" }.All(key =>
            OS.GetEnvironment(key).Replace('\\', '/').Contains("/.godot/replica-check/", StringComparison.OrdinalIgnoreCase));
        if (!_isolated) return;
        foreach (var node in GetTree().Root.GetChildren())
        {
            if (node is EnemyStageWarmer enemies) enemies.EnemySceneDirs = new();
            if (node is ParticleEffectWarmer particles) particles.ScenesToWarm = new();
        }
    }

    public override async void _Ready()
    {
        try
        {
            if (!_isolated) throw new InvalidOperationException("Run via RunReplicaCoreChecks.ps1");
            await Sync();
            await RunChecks();
            foreach (var node in GetChildren()) node.QueueFree();
            await Sync();
            GD.Print($"[ReplicaCoreProbe] COMPLETE {_checks} checks");
            GetTree().Quit();
        }
        catch (Exception error) { GD.PushError("[ReplicaCoreProbe] FAIL " + error); GetTree().Quit(1); }
    }

    private async Task Sync()
    {
        await ToSignal(GetTree(), SceneTree.SignalName.PhysicsFrame);
        await ToSignal(GetTree(), SceneTree.SignalName.PhysicsFrame);
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
    }

    private void Check(bool ok, string message)
    {
        if (!ok) throw new InvalidOperationException(message);
        _checks++;
        GD.Print("[ReplicaCoreProbe] PASS " + message);
    }

    private Node2D Room(string name, Vector2 offset)
    {
        var room = new Node2D { Name = name, Position = offset, YSortEnabled = true };
        AddChild(room);
        room.AddChild(new RoomScope2D { Bounds = new Rect2(-6000, -6000, 12000, 12000) });
        return room;
    }

    private async Task Frames(int n = 1)
    {
        for (int i = 0; i < n; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
    }

    private static void Aim(SamplePlayer player, Vector2 offset)
    {
        var point = player.GetCanvasTransform() * (player.GlobalPosition + offset);
        player.EffectController.GetEffect<ReplicaCoreEffect>()!.VirtualCursor = point;
    }

    private async Task Key(int frames = 4, string action = InputActions.CoreSkill)
    {
        Input.ActionPress(action);
        await Frames(frames);
        Input.ActionRelease(action);
        await Frames(3);
    }

    private static SampleEnemy Guard(Node2D room, Vector2 position, int index = 3)
    {
        var enemy = GD.Load<PackedScene>($"res://scenes/actors/characters/Enemy_Normal_guard{index}.tscn")
            .Instantiate<SampleEnemy>();
        enemy.Name = "Renamed" + enemy.GetInstanceId();
        enemy.Position = room.ToLocal(position);
        enemy.MaxHealth = 1000;
        enemy.GrantsScore = false;
        foreach (var ai in enemy.FindChildren("*", "", true, false).OfType<EnemyAttackController>())
            ai.PlayerDetectionAreaPath = new NodePath();
        room.AddChild(enemy);
        enemy.StateMachine.ProcessMode = ProcessModeEnum.Disabled;
        foreach (var movement in enemy.GetChildren().OfType<EnemyChaseMovement>())
            movement.ProcessMode = ProcessModeEnum.Disabled;
        enemy.IgnoreHitStateOnDamage = true;
        return enemy;
    }

    private void Capture(string label, Action<Image>? verify = null)
    {
        if (DisplayServer.GetName() == "headless") return;
        RenderingServer.ForceDraw(false);
        using var image = GetViewport().GetTexture().GetImage();
        var folder = System.IO.Path.GetDirectoryName(OS.GetEnvironment("APPDATA"))!;
        Check(image.SavePng(System.IO.Path.Combine(folder,label+".png")) == Error.Ok, "capture " + label);
        verify?.Invoke(image);
    }

    private async Task RunChecks()
    {
        var bg = new ColorRect { Color = Color.FromHtml("696974"), Position = new(-2000,-1800), Size = new(4000,3600), ZIndex = -50 };
        AddChild(bg);
        YSortEnabled = true;
        var room = Room("Arena", new(342,-270));
        var other = Room("AlsoHere", new(-313,125));
        var player = GD.Load<PackedScene>("res://scenes/actors/characters/main_character.tscn").Instantiate<SamplePlayer>();
        player.Position = room.ToLocal(Vector2.Zero);
        room.AddChild(player);
        var layer = new CanvasLayer();
        AddChild(layer);
        var hud = GD.Load<PackedScene>("res://scenes/ui/hud/BattleHUD.tscn").Instantiate<BattleHUD>();
        layer.AddChild(hud);
        hud.AttachActor(player);
        AddChild(new Camera2D { Position = new(150,-225), Zoom = new(.83f,.83f) });
        await Frames(8);
        var manager = BuildSelectionManager.Instance;
        var definition = manager.CorePool.Single(c => c.CoreId == "ReplicaCore");
        Check(definition.Equippable && manager.EquipCore(player, definition), "registered core equips via normal effect controller");
        var core = player.EffectController.GetEffect<ReplicaCoreEffect>()!;
        var panel = hud.CoreDisplay!.ReplicaPanel!;
        var disk = (ShaderMaterial)panel.Disk.Material;
        Aim(player, Vector2.Up * 240);
        Check(core.Catalog?.Models.Count == 20 && core.Battery == 1 && !core.Deployed, "model catalog, full charge, no free deployment");
        var scannable = core.Catalog!.Models.Where(model => model.Scannable).ToArray();
        Check(scannable.Length == 15 && scannable.All(model => model.PortraitIndex is > 0 and <= 15)
            && scannable.Select(model => model.PortraitIndex).Distinct().Count() == scannable.Length,
            "each scannable model has its own portrait outside the default slot");
#if DEBUG
        if (OS.GetCmdlineUserArgs().Contains("--geishabody"))
        {
            await GeishaBodyChecks(room, player, core);
            return;
        }
        if (OS.GetCmdlineUserArgs().Contains("--enemybody"))
        {
            await EnemyBodyChecks(room, player, core);
            return;
        }
        if (OS.GetCmdlineUserArgs().Contains("--enemycards"))
        {
            await EnemyCardChecks(room, other, player, core, panel);
            return;
        }
        if (OS.GetCmdlineUserArgs().Contains("--pursuit"))
        {
            await PursuitChecks(room, other, player, core);
            return;
        }
        if (OS.GetCmdlineUserArgs().Contains("--damage"))
        {
            await DamageChecks(room, other, player, core);
            return;
        }
        if (OS.GetCmdlineUserArgs().Contains("--overdrive"))
        {
            await OverdriveChecks(room, player, core);
            return;
        }
        if (OS.GetCmdlineUserArgs().Contains("--policy"))
        {
            await AttackPolicyChecks(room, other, player, core);
            return;
        }
        if (OS.GetCmdlineUserArgs().Contains("--burst"))
        {
            await BurstChecks(room, player, core, disk);
            return;
        }
        if (OS.GetCmdlineUserArgs().Contains("--giantbody"))
        {
            await GiantBodyChecks(room, other, player, core);
            return;
        }
        if (OS.GetCmdlineUserArgs().Contains("--giant"))
        {
            await GiantChecks(room, other, player, core);
            return;
        }
        if (OS.GetCmdlineUserArgs().Contains("--playercards"))
        {
            await PlayerCardChecks(room, other, player, core, disk);
            return;
        }
        if (OS.GetCmdlineUserArgs().Contains("--cards"))
        {
            await CardChecks(room, other, player, core, panel);
            return;
        }
#endif
        if (OS.GetCmdlineUserArgs().Contains("--feedback"))
        {
            await FeedbackChecks(room, other, player, core);
            return;
        }
        if (OS.GetCmdlineUserArgs().Contains("--visual"))
        {
            await VisualChecks(room, other, player, core);
            return;
        }
        if (OS.GetCmdlineUserArgs().Contains("--body"))
        {
            await BodyChecks(room, player, core);
            return;
        }
        if (OS.GetCmdlineUserArgs().Contains("--skills"))
        {
            await SkillChecks(room, other, player, core);
            return;
        }
        var mouse = player.GetGlobalMousePosition() - player.GlobalPosition;
        core.VirtualCursor = null;
        await Key();
        var actual = core.Projection!.GlobalPosition - player.GlobalPosition;
        Check(mouse.IsZeroApprox() || actual.Normalized().DistanceTo(mouse.Normalized()) < .001f, "live mouse chooses direction");
        await Key();
        Aim(player, new(300, 120));
        await Key();
        Check(core.Projection != null && core.Projection.GlobalPosition.DistanceTo(player.GlobalPosition + new Vector2(300, 120)) < .1f,
            $"deploy at cursor in transformed room, mouse={player.GetGlobalMousePosition()} deployed={core.Projection?.GlobalPosition}");
        await Frames(23);
        Capture("mouse-placement");
        await Key();
        async Task ExpectPoint(Vector2 aim, Vector2 expected)
        {
            await Frames(60); // 各落点独立验证，连续部署由 BurstChecks 覆盖。
            Aim(player, aim);
            await Key();
            Check(core.Projection != null && core.Projection.GlobalPosition.DistanceTo(player.GlobalPosition + expected) < .1f,
                $"cursor {aim} -> {expected}, got {core.Projection?.GlobalPosition}");
            await Key();
        }
        await ExpectPoint(new(-6, 0), new(-240, 0));
        await ExpectPoint(Vector2.Zero, player.FacingRight ? new(240, 0) : new(-240, 0));
        await ExpectPoint(new(0, 5), new(0, 160));
        await ExpectPoint(new(0, -900), new(0, -320));
        await ExpectPoint(new(576, 512), new(288, 256));
        core.SetDeployRangeBonus("one", .15f);
        core.SetDeployRangeBonus("one", .25f);
        core.SetDeployRangeBonus("two", .25f);
        await ExpectPoint(new(900, 0), new(720, 0));
        await ExpectPoint(new(2, 0), new(240, 0));
        core.RemoveDeployRangeBonus("one");
        await ExpectPoint(new(900, 0), new(600, 0));
        core.RemoveDeployRangeBonus("two");
        await ExpectPoint(new(900, 0), new(480, 0));
        await Frames(100);
        Aim(player, Vector2.Up * 240);
        StaticBody2D Block(Vector2 side)
        {
            var block = new StaticBody2D { Position = room.ToLocal(player.GlobalPosition + side * 240) };
            block.AddChild(new CollisionShape2D { Shape = new RectangleShape2D { Size = new(130, 100) } });
            room.AddChild(block);
            return block;
        }
        var upper = Block(Vector2.Up);
        var lower = Block(Vector2.Down);
        await Frames(3);
        await Key();
        Check(!core.Deployed && core.Battery == 1, "both sides blocked, no deployment or charge lost");
        lower.QueueFree();
        await Frames(3);
        await Key();
        Check(!core.Deployed && core.Battery == 1, "blocked cursor never redirects to opposite side");
        Aim(player, Vector2.Down * 240);
        await Key();
        Check(core.Deployed && core.Projection!.GlobalPosition.DistanceTo(player.GlobalPosition + Vector2.Down * 240) < .1f,
            "explicit downward aim deploys below");
        upper.QueueFree();
        await Key();
        Aim(player, Vector2.Up * 240);
        await Frames(4);
        await Key(38);
        Check(!core.Deployed && core.SampleLabel == "", "long press without sample cannot summon a copy");
        await Key();
        Check(core.Projection is PlayerReplica && !core.Projection.IsInGroup("player") &&
            GetTree().GetNodesInGroup("player").Count == 1, "short press creates one independent copy only");
        var twin = core.Projection!;
        Check((twin.GlobalPosition - player.GlobalPosition).IsEqualApprox(Vector2.Up * 240), "side spawn in transformed parent");
        await Frames(8);
        Capture("twin");
        var start = player.GlobalPosition;
        await Key(18,"move_right");
        Check(player.GlobalPosition.X > start.X + 20 &&
              (twin.GlobalPosition - player.GlobalPosition).DistanceTo(Vector2.Up * 240) < .5f,
              $"both move on player input {player.GlobalPosition} {twin.GlobalPosition}");

        var wall = new StaticBody2D { Position = room.ToLocal(twin.GlobalPosition + new Vector2(98,0)) };
        wall.AddChild(new CollisionShape2D { Shape = new RectangleShape2D { Size = new(28,92) } });
        room.AddChild(wall);
        await Frames(3);
        await Key(24,"move_right");
        Check(player.GlobalPosition.X - twin.GlobalPosition.X > 20, "wall separates the two lanes without snapping back");
        wall.QueueFree();
        player.GlobalPosition = Vector2.Zero;
        twin.GlobalPosition = Vector2.Up * 240;
        player.FlipFacing(true);
        var top = Guard(room,twin.GlobalPosition + new Vector2(130,0));
        var bottom = Guard(room,player.GlobalPosition + new Vector2(130,0));
        var outside = Guard(other,top.GlobalPosition);
        player.BasicAttackMultiplier = 2;
        int damage = Mathf.RoundToInt(player.AttackDamage * player.BasicAttackMultiplier);
        int mirror = Mathf.RoundToInt(damage * core.PlayerDamageRatio);
        await Frames(4);
        player.PerformAttackCheck();
        await Frames(15);
        int Loss(SampleEnemy enemy) => enemy.MaxHealth - enemy.CurrentHealth;
        Check(Loss(top) == mirror && Loss(bottom) == damage && Loss(outside) == 0,
              $"split attacks use enhanced damage and ignore overlapping room {Loss(top)}/{Loss(bottom)}/{Loss(outside)} expected {mirror}/{damage}/0");
        // 两个脚底保持合法间距，同一名敌人站在两段攻击的交叠位置。
        twin.GlobalPosition = player.GlobalPosition + Vector2.Up * ((PlayerReplica)twin).OwnerSpacing;
        bottom.GlobalPosition = (player.GlobalPosition + twin.GlobalPosition) * .5f + Vector2.Right * 130;
        await Frames(3);
        player.PerformAttackCheck();
        await Frames(15);
        Check(Loss(bottom) == 2*damage + mirror, "both contributions hit one enemy without a duplicate penalty");
        twin.GlobalPosition = Vector2.Up * 240;
        bottom.QueueFree();
        await Frames(4);
        player.PerformAttackCheck();
        await Frames(14);
        Check(Loss(top) == 2*mirror, "copy can hit when original misses");
        top.QueueFree();
        outside.QueueFree();
        await Key();
        Check(!IsInstanceValid(twin) && !core.Deployed && core.Battery is > 0 and < 1, "manual recall keeps remaining energy");
        float battery = core.Battery;
        await Frames(18);
        Check(core.Battery > battery, "recharges off field");
        player.BasicAttackMultiplier = 1;
        var here = player.GlobalPosition + new Vector2(108,0);
        SampleEnemy Defeat(Node2D parent, int index)
        {
            var enemy = Guard(parent,here,index);
            // 固定扫描条件，避免随机掉落的武器和金币覆盖标记或进入交互范围。
            enemy.LootTable = null;
            enemy.StateMachine.ProcessMode = ProcessModeEnum.Inherit;
            enemy.TakeDamage(enemy.MaxHealth, enemy.GlobalPosition, null);
            return enemy;
        }
        Defeat(other, 3);
        var cleaned = Guard(room,here,1);
        cleaned.DefeatForRoomCompletion();
        await Frames(6);
        Check(core.SampleCount == 0, "scripted cleanup and foreign death cannot create samples");
        cleaned.QueueFree();
        var corpse = Defeat(room, 3);
        await Frames(6);
        var guard3 = core.Catalog!.Find(corpse)!;
        Check(core.CanScan && core.SampleCount == 1, "same-room normal death produces one sample without an owner kill");
        int Portrait() => disk.GetShaderParameter("portrait_index").AsInt32();
        var target = room.GetChildren().OfType<ReplicaScanMarker>().Single();
        var material = (ShaderMaterial)target.Material;
        Vector4 ScanState(ReplicaScanMarker marker) =>
            ((ShaderMaterial)marker.Material).GetShaderParameter("scan_state").AsVector4();
        Check(target.SceneFilePath == core.ScanMarkerScene.ResourcePath && target.Model == guard3
            && target.GlobalPosition.IsEqualApprox(corpse.GlobalPosition + core.MarkerOffset)
            && material.GetShaderParameter("cell").AsVector2() == new Vector2(3, 0)
            && Mathf.IsEqualApprox(material.GetShaderParameter("height_ratio").AsSingle(), .7f)
            && !target.FindChildren("*", "Label", true, false).Any(), "gunner uses a text-free ground portrait with 1:0.7 ring");
        // 同一帧段保留两个同场景实例。远端无人扫描，近端在原倒计时结束前锁定。
        var unattended = Guard(room, here + Vector2.Right * (core.ScanRange * 2), 2);
        unattended.LootTable = null;
        unattended.StateMachine.ProcessMode = ProcessModeEnum.Inherit;
        unattended.TakeDamage(unattended.MaxHealth, unattended.GlobalPosition, null);
        await Frames(165);
        Check(!IsInstanceValid(corpse) && core.CanScan, "marker outlives unmodified corpse");
        var distant = room.GetChildren().OfType<ReplicaScanMarker>().Single(mark => mark != target);
        Check(target.Texture == distant.Texture && material != distant.Material && ScanState(target).W == 1
            && ScanState(distant).W == 0 && target.Scale.X > distant.Scale.X, "only the nearest marker enlarges with a shared atlas");
        Input.ActionPress(InputActions.CoreSkill);
        await Frames(27);
        Check(core.ScanProgress is > .3f and < 1 && !core.Deployed,
            $"highlight takes priority on hold (held={Input.IsActionPressed(InputActions.CoreSkill)}, " +
            $"focused={core.CanScan}, progress={core.ScanProgress}, state={player.StateMachine.CurrentState?.Name})");
        Check(panel.IsVisibleInTree() && Portrait() == guard3.PortraitIndex
            && Mathf.IsEqualApprox(ScanState(target).Z, core.ScanProgress) && ScanState(distant).Z == -1,
            "lock previews the focused portrait without advancing a second marker");
        Capture("scan");
        player.GlobalPosition -= Vector2.Right * 250;
        await Frames(38);
        Input.ActionRelease(InputActions.CoreSkill);
        await Frames(3);
        Check(!core.CanScan && !core.Deployed && core.SampleLabel == "", "leaving range cancels without fallback");
        Check(Portrait() == 0 && ScanState(target).Z == -1 && ScanState(target).W == 0,
            "cancelled scan restores the previous portrait and releases focus");
        Capture("scan-cancelled");
        player.GlobalPosition = Vector2.Zero;
        await Frames(128);
        Capture("scan-ready");
        await Frames(63);
        Capture("scan-wave");
        await Frames(37);
        Check(core.CanScan, "late scan can start just before expiry");
        Check(ScanState(distant).X > 0 && ScanState(distant).X < distant.WaveWarningSeconds && ScanState(distant).Z == -1,
            "unclaimed marker reaches its wave warning on the original countdown");
        Capture("scan-expiring");
        Input.ActionPress(InputActions.CoreSkill);
        await Frames(30);
        Check(!IsInstanceValid(distant) && IsInstanceValid(target) && ScanState(target).X < 0 && ScanState(target).Z > 0,
            "only the locked marker survives its deadline");
        Capture("scan-locked");
        await Frames(26);
        Input.ActionRelease(InputActions.CoreSkill);
        await Frames(3);
        Check(core.SampleLabel == guard3.Label && !core.Deployed && core.SampleCount == 0,
            "started in time, scan finishes beyond eight seconds");
        Check(Portrait() == guard3.PortraitIndex && material.GetShaderParameter("finish").AsSingle() is > 0 and < 1,
            "saved portrait is available while the unselectable marker closes");
        Capture("scan-closing");
        Aim(player, new(-320, 90));
        await Key(32);
        Check(!IsInstanceValid(target), "completed marker leaves after its closing animation");
        Check(core.Projection is SampleEnemy summoned &&
            summoned.GlobalPosition.DistanceTo(player.GlobalPosition + new Vector2(-320, 90)) < .1f,
            "scanned guard uses cursor on long press");
        await Key();
        Aim(player, Vector2.Up * 240);
        var rear = Guard(room,new(840,-240));
        var near = Guard(room,new(300,-240));
        await Key(32);
        var gunner = core.Projection as SampleEnemy;
        Check(gunner is { CombatProfile: not null } && gunner.CombatTarget == rear &&
              core.ActiveLabel == guard3.Label && !gunner.IsInGroup("enemies"), "Guard3 deploys and chooses rear target");
        float before = core.Battery;
        await Frames(30);
        Check(Mathf.Abs(before - core.Battery - guard3.DrainPerSecond*.5f) < .003f, "model-specific drain");
        Capture("gunner");
        int hp = player.CurrentHealth;
        for (int i = 0; i < 300 && Loss(near) + Loss(rear) == 0; ++i) await Frames();
        Check(Loss(near) + Loss(rear) > 0 && player.CurrentHealth == hp, "autonomous attack hurts enemies only");
        var guard1 = core.Catalog.Find(Defeat(room,1))!;
        await Frames(6);
        Input.ActionPress(InputActions.CoreSkill);
        await Frames(26);
        Check(Portrait() == guard1.PortraitIndex && core.SampleLabel == guard3.Label,
            "new target preview leaves the prior sample intact");
        Input.ActionRelease(InputActions.CoreSkill);
        await Frames(4);
        Check(Portrait() == guard3.PortraitIndex && core.Projection == gunner,
            "releasing an unfinished scan restores the saved portrait and leaves the old team active");
        await Key(56);
        Check(core.SampleLabel == guard1.Label && core.Projection == gunner && core.ActiveLabel == guard3.Label,
            "scanning replaces only the stored sample");
        Check(Portrait() == guard3.PortraitIndex && disk.GetShaderParameter("deployed").AsBool(),
            "active portrait returns to the deployed gunner after recording a different sample");
        Capture("scan-replaced");
        var profile = gunner!.CombatProfile!;
        await Key(36);
        Check(!core.Deployed && !IsInstanceValid(gunner) && profile.IsCancelled, "long press recalls only and cancels attack profile");
        Check(Portrait() == guard1.PortraitIndex && !disk.GetShaderParameter("deployed").AsBool(),
            "recall reveals the replacement sample at normal opacity");
        await Key(33);
        Check(core.Projection is SampleEnemy fighter && fighter.CombatTarget == near &&
            core.ActiveLabel == guard1.Label, "following hold deploys guard model and protects owner");
        await Key();
        near.QueueFree();
        rear.QueueFree();
        await Frames(4);
        core.PlayerDrainPerSecond = 1;
        core.RechargePerSecond = .3f;
        // 前面换样本时旧投影仍在耗电。等自然回满并结束过载，再单独验证低电重开。
        for (int i = 0; i < 220 && (core.Battery < 1 || core.OverloadRemaining > 0); ++i) await Frames();
        Check(core.Battery == 1 && core.NextPlayerPercent == 0, "low battery scenario starts fully charged without a surcharge");
        await Key();
        for (int i = 0; i < 80 && core.Battery > .21f; ++i) await Frames();
        await Key();
        Check(!core.Exhausted && !core.Deployed && core.Battery < core.RestartAt, "manual recall below 30 percent does not lock");
        bool WarnsInOrange() => !disk.GetShaderParameter("exhausted").AsBool()
            && disk.GetShaderParameter("low_battery").AsBool()
            && disk.GetShaderParameter("alert_color").AsColor().IsEqualApprox(panel.WarningColor)
            && panel.Percent.SelfModulate.IsEqualApprox(panel.WarningColor);
        Check(WarnsInOrange(), "usable low battery displays orange corners and digits");
        void CheckBatteryFace(Image frame, bool exhausted)
        {
            var transform = panel.Disk.GetGlobalTransformWithCanvas();
            var scale = (Vector2)frame.GetSize() / GetViewportRect().Size;
            Color Pixel(Vector2 uv) => frame.GetPixelv((Vector2I)((transform * (panel.Disk.Size * uv)) * scale));
            foreach (float x in new[] { .25f, .75f })
            {
                var glass = Pixel(new Vector2(x, .46f));
                Check(exhausted ? glass.R > 2 * glass.B && glass.R < .55f : glass.B > 2 * glass.R,
                    $"inner glass follows battery state (exhausted={exhausted}, color={glass})");
            }
            // 检查头像区域，避开外壳、电量数字及其描边。
            int portrait = 0, red = 0;
            float redBias = 0;
            for (int y = 0; y < 14; y++)
            for (int x = 0; x < 20; x++)
            {
                var c = Pixel(new Vector2(.35f + .015f * x, .29f + .015f * y));
                if (c.G > .5f && c.B > .5f)
                {
                    portrait++;
                    redBias += c.R - c.G;
                }
                if (c.R > .75f && c.G < .5f && c.B < .5f) red++;
            }
            Check(portrait > 20 && red < 5, $"portrait stays visible without a lock (portrait={portrait}, red={red})");
            // 只比较头像亮部，排除暗红底色和衣物的影响。
            float meanRedBias = redBias / portrait;
            Check(exhausted ? meanRedBias > .03f : meanRedBias < -.02f,
                $"portrait highlights turn pink only during shutdown (exhausted={exhausted}, R-G={meanRedBias:F3})");
        }
        Check(core.NextPlayerPercent > 0 && core.Battery > core.NextPlayerPercent / 100,
            "manual recall leaves enough charge for the immediate restart fee");
        Capture("battery-low", frame => CheckBatteryFace(frame, false));
        var rest = panel.Art.Position;
        await Key();
        Check(core.Deployed && core.Battery < core.RestartAt, "immediate redeploy before full exhaustion");
        Check(panel.Art.Position == rest, "usable low battery does not shake the gauge");
        await Key();
        await Frames(60);
        Check(core.NextPlayerPercent == 0, "low charge deployment cost expires before exhaustion test");
        await Key();
        Check(core.Deployed, "deployment after overload expiry succeeds");
        bool sawUrgent = false;
        for (int i = 0; i < 80 && core.Deployed; ++i)
        {
            await Frames();
            if (!sawUrgent && core.Battery > 0 && core.Battery <= core.UrgentAt && core.Deployed)
            {
                Check(WarnsInOrange(), "the final usable 10 percent stays orange");
                Capture("battery-urgent", frame => CheckBatteryFace(frame, false));
                sawUrgent = true;
            }
        }
        Check(sawUrgent, "active projection passed through urgent charge before exhaustion");
        Check(core.Exhausted && core.Battery < .01f && !core.Deployed, "empty immediately removes active projection");
        await Frames(7);
        Check(panel.Art.Position == rest, "exhaustion alone leaves the gauge still");
        Check(disk.GetShaderParameter("exhausted").AsBool()
            && panel.LockedColor.R > panel.LockedColor.G * 2 && panel.LockedColor.V < panel.WarningColor.V
            && panel.Percent.SelfModulate.IsEqualApprox(panel.LockedColor)
            && disk.GetShaderParameter("alert_color").AsColor().IsEqualApprox(panel.LockedColor),
            "exhaustion colors override the low battery warning");
        Check(Portrait() == guard1.PortraitIndex, "exhaustion retains the saved guard portrait");
        Capture("battery-locked", frame => CheckBatteryFace(frame, true));

        // 给短按和长按各留出完整的断电反馈窗口，长按期间不松键。
        core.RechargePerSecond = .1f;
        foreach (bool hold in new[] { false, true })
        {
            Input.ActionPress(InputActions.CoreSkill);
            await Frames(4);
            Check(panel.Art.Position == rest, "no shake before the deployment command is decided");
            if (!hold) Input.ActionRelease(InputActions.CoreSkill);
            float left = 0, right = 0;
            for (int i = 0; i < (hold ? 44 : 20); ++i)
            {
                await Frames();
                float x = panel.Art.Position.X - rest.X;
                left = Mathf.Min(left, x);
                right = Mathf.Max(right, x);
            }
            if (hold) Input.ActionRelease(InputActions.CoreSkill);
            Check(core.Exhausted && !core.Deployed, "empty battery lockout prevents premature redeploy");
            Check(left <= -1 && right >= 1 && panel.Art.Position == rest,
                $"locked {(hold ? "sample" : "self")} summon shakes both ways then settles ({left}..{right})");
        }
        core.RechargePerSecond = .3f;
        await Frames(55);
        Check(!core.Exhausted && core.Battery >= core.RestartAt, "empty lockout clears at restart threshold");
        Check(!disk.GetShaderParameter("exhausted").AsBool() && Portrait() == guard1.PortraitIndex
            && !panel.Percent.SelfModulate.IsEqualApprox(panel.LockedColor),
            "unlock keeps the stored portrait and clears the exhaustion color");
        Capture("battery-recovered", frame => CheckBatteryFace(frame, false));
        core.PlayerDrainPerSecond = .1f;
        await Key();
        Check(core.Deployed, "recharged projection available");
        var old = core.Projection;
        player.Reparent(other);
        await Frames(4);
        Check(!core.Deployed && !IsInstanceValid(old) && core.SampleLabel == guard1.Label,
            "room change recalls only the projection");
        player.Reparent(room);
        await Frames(4);
        await Key();
        var state = core.State;
        float stored = core.Battery;
        old = core.Projection;
        hud.DetachActor(player);
        player.QueueFree();
        await Frames(6);
        var replacement = GD.Load<PackedScene>("res://scenes/actors/characters/main_character.tscn").Instantiate<SamplePlayer>();
        room.AddChild(replacement);
        await Frames(5);
        manager.RestoreBuildState(replacement);
        var restored = replacement.EffectController.GetEffect<ReplicaCoreEffect>()!;
        Check(!IsInstanceValid(old) && restored != core && restored.State == state && restored.Battery == stored &&
            restored.SampleLabel == guard1.Label && !restored.Deployed, "one run retains charge and sample across actor recreation");
        player = replacement;
        hud.AttachActor(player);

        await Frames(8);
        player.GlobalPosition = Vector2.Zero;
        var inv = player.InventoryComponent!;
        var bar = new InventoryContainer { SlotCount = inv.GetUnlockedWeaponSlots() };
        room.AddChild(bar);
        inv.SetQuickBar(bar);
        player.ConnectQuickBarSignals();
        bar.SetStack(0, new InventoryItemStack(GD.Load<ItemDefinition>("res://resources/items/Weapon_Stab_LaserPointer.tres"), 1));
        bar.SetStack(1, new InventoryItemStack(GD.Load<ItemDefinition>("res://resources/items/Weapon_Throw_ECore.tres"), 1));
        player.TrySwitchQuickBarSlot(0);
        await Frames(8);
        player.FlipFacing(true);
        Aim(player, Vector2.Up * 240);
        await Key();
        var armed = (PlayerReplica)restored.Projection!;
        var direct = Guard(room, player.GlobalPosition + Vector2.Right * 460);
        var echoed = Guard(room, armed.GlobalPosition + Vector2.Right * 460);
        await Frames(7);
        var laser = player.FindChildren("*", "", true, false)
            .OfType<Kuros.Actors.Heroes.Attacks.PlayerLaserPointerAttack>().Single();
        var batteryManager = WeaponBatteryManager.Instance;
        await Key(4,"attack");
        // 在起手读取，武器电池的回充延时使用墙钟，渲染截图耗时也算在内。
        float chargeAtStart = batteryManager.GetCharge(laser.BatterySkillId);
        Check(chargeAtStart == 80, $"one laser charge consumed, remaining {chargeAtStart}");
        bool bothBeams = false;
        for(int i = 0; i < 88; ++i)
        {
            await Frames();
            if (!bothBeams && Loss(direct) > 0 && player.EffectController.GetEffect<Kuros.Effects.LaserPointerBeam>() != null &&
                armed.EffectController.GetEffect<Kuros.Effects.LaserPointerBeam>() != null)
            {
                bothBeams = true;
                await Frames(7);
                Capture("beams");
            }
        }
        Check(bothBeams && Loss(direct) == 72 && Loss(echoed) == 36,
            $"laser native three-stage damage, two origins and one weapon {Loss(direct)}/{Loss(echoed)} beam={bothBeams}");

        // 等首招收招和光束退场，下一次必须从空闲状态起手。
        for (int i = 0; i < 90 && (player.AttackTimer > 0 || laser.IsRunning ||
            player.EffectController.GetEffect<Kuros.Effects.LaserPointerBeam>() != null); i++) await Frames();
        await Frames(4);
        var skill = GD.Load<Kuros.Items.Weapons.WeaponSkillDefinition>("res://resources/items/skills/WeaponSkill_Stab_LaserPointer.tres");
        OS.DelayMsec((int)(skill.CooldownSeconds * 1000) + 20); // 控制器用墙钟，固定帧跑得更快
        await Key(4,"attack");
        for (int i = 0; i < 50 && armed.EffectController.GetEffect<Kuros.Effects.LaserPointerBeam>() == null; ++i)
            await Frames();
        Check(armed.EffectController.GetEffect<Kuros.Effects.LaserPointerBeam>() != null, $"second beam launched, attack={laser.IsRunning} main={player.EffectController.GetEffect<Kuros.Effects.LaserPointerBeam>() != null} state={player.StateMachine.CurrentState?.Name}, deployed={restored.Deployed} charge={restored.Battery}");
        await Key();
        int afterRecall = Loss(echoed);
        await Frames(85);
        Check(!IsInstanceValid(armed) && Loss(echoed) == afterRecall, "no more laser hits from recalled copy");
        player.TrySwitchQuickBarSlot(1);
        await Frames(8);
        await Key();
        var holding = (PlayerReplica)restored.Projection!;
        Check(inv.GetSelectedQuickBarStack()?.Item?.IsThrowable == true &&
            !holding.Weapon!.Visible, "throwable selected with invisible replica item");
        int previous = Loss(echoed);
        player.PerformAttackCheck();
        await Frames(14);
        Check(Loss(echoed) == previous, "holding a throwable cannot deal a second attack");
        Capture("holding");
        int spawned = 0;
        void Watch(Node n)
        {
            if (n is Kuros.Items.World.RigidBodyWorldItemEntity item &&
                item.SceneFilePath == "res://scenes/weapons/Weapon_Throw_eCore.tscn") spawned++;
        }
        GetTree().NodeAdded += Watch;
        await Key(3, "throw");
        await Frames(4);
        Check(player.StateMachine.CurrentState is Kuros.Actors.Heroes.States.PlayerThrowState &&
            !holding.Weapon!.Visible, "native throw begins without an item in the copy's hand");
        Capture("throw");
        await Frames(36);
        GetTree().NodeAdded -= Watch;
        Check(spawned == 1 && inv.GetSelectedQuickBarStack()?.IsThrowOnCooldown == true,
            $"one throw, one cooldown, world launches {spawned}");
        await Key();
        // 旧的瞬移打击按全局组查找，同一世界里的重叠房间必须相互隔离。
        player.FlipFacing(true);
        var point = player.GlobalPosition + new Vector2(116, 0);
        var localTarget = Guard(room,point);
        var remoteTarget = Guard(other,point);
        await Frames(4);
        var teleport = GD.Load<PackedScene>("res://resources/effects/TeleportStrikeEffect.tscn").Instantiate<Kuros.Effects.TeleportStrikeEffect>();
        player.ApplyEffect(teleport);
        await Frames(14);
        Check(Loss(localTarget) == 40 && Loss(remoteTarget) == 0, $"path damage isolated {Loss(localTarget)}/{Loss(remoteTarget)}");
        var cube = GD.Load<ItemDefinition>("res://resources/items/Furniture_A_CubeA.tres");
        Check(inv.AddFurnitureItem(new InventoryItemStack(cube, 1), player, false) == 1, "one-use item equipped");
        await Frames(8);
        await Key();
        var carrier = (PlayerReplica)restored.Projection!;
        int cubes = 0;
        void WatchCube(Node n)
        {
            if (n is Kuros.Items.World.RigidBodyWorldItemEntity item && item.ItemDefinition == cube) cubes++;
        }
        GetTree().NodeAdded += WatchCube;
        await Key(3, "throw");
        Check(player.StateMachine.CurrentState is Kuros.Actors.Heroes.States.PlayerThrowState &&
            !carrier.Weapon!.Visible, "one-use item throw mirrors empty hand");
        await Frames(37);
        GetTree().NodeAdded -= WatchCube;
        Check(cubes == 1 && !inv.HasFurnitureItem, $"one-use item launched once, count={cubes}");
        manager.ClearBuildState();
        hud.DetachActor(player);
        await Frames(5);
    }
}
