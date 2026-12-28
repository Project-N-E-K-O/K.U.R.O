#if DEBUG
using System;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using Kuros.Environments;
using Kuros.Managers;
using Kuros.Scenes;
using Kuros.Systems.Cutscene;
using Kuros.UI;
using Path = System.IO.Path;

/// <summary>在指定楼层打开隔断，从真实交互区进入电脑。通过 RunBlackCardComputerChecks.ps1 隔离存档。</summary>
public partial class BlackCardComputerProbe : Node
{
    private int _checks;
    private string _output = "";

    private void Check(bool ok, string message)
    {
        if (!ok) throw new InvalidOperationException(message);
        GD.Print($"[BlackCardComputer] PASS {message}");
        _checks++;
    }

    public override async void _Ready()
    {
        await Frames();
        var tree = GetTree();
        var build = BuildSelectionManager.Instance;
        var pool = build.BlackCardPool;
        StageTest? stage = null;
        int status = 1;
        try
        {
            CheckDirectories();
            // 窗口模式可能按显示器工作区降档。预览固定使用项目设计分辨率绘制，不改变系统分辨率。
            if (_output.Length > 0)
            {
                GetWindow().ContentScaleMode = Window.ContentScaleModeEnum.Viewport;
                GetWindow().ContentScaleSize = new Vector2I(1920, 1080);
            }
            GetViewport().NotifyMouseEntered();
            foreach (var floor in new[] { "B", "C", "D" })
            {
                var room = GD.Load<PackedScene>($"res://scenes/newlevels/{floor}_hidden_01.tscn").Instantiate();
                try
                {
                    Check(room.FindChildren("*", owned: false).OfType<BlackCardTable>().Count() == 1,
                        $"{floor} 隐藏房只配置一台协议移植电脑");
                }
                finally { room.Free(); }
            }

            var saves = SaveManager.Instance;
            Check(saves.NewGame(1) && saves.DeliverHomeMail() && saves.ReadInbox().Single().Content.MailId == "hotel.check_in",
                "独立档案只投递现有入住信");
            build.ResetForNewRun();
            build.BlackCardPool = new();
            string scene = OS.GetCmdlineUserArgs().Contains("--floor-e") ? "res://scenes/tests/Stage_E_test.tscn" : "res://scenes/Stage_test.tscn";
            stage = GD.Load<PackedScene>(scene).Instantiate<StageTest>();
            stage.LayoutSeed = 4959;
            stage.HiddenRoomCount = 1;
            stage.HiddenRooms = (GridHiddenRoomSettings)stage.HiddenRooms!.Duplicate();
            stage.HiddenRooms.AccessProfiles = new() { stage.HiddenRooms.AccessProfiles.Single(p => p.Unlock == HiddenUnlockKind.Destroy) };
            tree.Root.AddChild(stage);
            tree.CurrentScene = stage;
            await CheckComputer(stage, build);
            status = 0;
        }
        catch (Exception error) { GD.PushError($"[BlackCardComputer] FAIL {error}"); }
        finally
        {
            Input.ActionRelease("interact");
            tree.CurrentScene = this;
            if (IsInstanceValid(stage)) stage!.QueueFree();
            await Frames();
            build.ResetForNewRun();
            build.BlackCardPool = pool;
            if (status == 0) GD.Print($"[BlackCardComputer] COMPLETE {_checks} checks");
            tree.Quit(status);
        }
    }

    private async Task CheckComputer(StageTest stage, BuildSelectionManager build)
    {
        var tree = GetTree();
        var table = stage.FindChildren("*", owned: false).OfType<BlackCardTable>().Single();
        var player = stage.GetNode<SamplePlayer>("World/MainCharacter");
        var manager = stage.GetNode<CutsceneManager>("CutsceneManager");
        var camera = stage.GetNode<CameraFollow>("World/Camera2D");
        var hint = table.GetNode<Label>("HintLabel");
        await Frames();
        var machine = build.CorePool.Single(core => core.BuildClass == "Machine");
        Check(build.EquipCore(player, machine)
            && build.CollectedBlackCards.Count == 0, "机械开局尚未提取协议");
        Check(!hint.IsVisibleInTree() && !build.TryOpenBlackCards(player, table, out _, out _),
            "异房不能远程领取");
        var gate = stage.FindChildren("*", owned: false).OfType<DestructibleWall>().First(g => g.TryClaimDestroyEffects != null);
        gate.OpenPassage();
        player.GlobalPosition = table.ToGlobal(Vector2.Down * 65);
        await Until(() => hint.IsVisibleInTree(), $"{stage.FloorTheme} 隐藏房靠近电脑显示交互提示");
        await Frames(30);
        // 直接将角色放在桌前跳过了正常过门的跟随过程。截图前先同步相机。
        camera.SnapToTarget();
        camera.ForceUpdateScroll();
        await Frames();
        Check(hint.IsVisibleInTree() && GetViewport().GetVisibleRect().HasPoint(
            table.GetGlobalTransformWithCanvas().Origin), $"交互前桌子在画面内，玩家 {player.GlobalPosition} 电脑 {table.GlobalPosition} 镜头 {camera.GetScreenCenterPosition()}");
        await Capture("room");
        // 截图在 FramePostDraw 恢复，回到 ProcessFrame 再注入 just_pressed。
        await Frames(1);
        var zoom = camera.Zoom;
        Input.ActionPress("interact");
        await Frames();
        Input.ActionRelease("interact");
        await Until(() => tree.Paused, "交互后进入电脑");
        var desktop = table.FindChildren("*", owned: false).OfType<DesktopMenu>().Single();
        Check(desktop.CanProcess() && manager.IsPlaying && camera.Zoom.X > zoom.X
            && PauseManager.Instance.PauseCount == 1 && !build.IsSelectionActive, "推镜、暂停一次，桌面不自动抽取协议");
        var apps = desktop.GetNode("Desktop/Apps");
        var black = apps.GetNode<Button>("BlackCard");
        var mail = apps.GetNode<Button>("Mail");
        var task = desktop.GetNode<Button>("Desktop/Taskbar/Tasks/BlackCard");
        var unread = mail.GetNode<Control>("Unread");
        Check(black.IsVisibleInTree() && black.HasFocus() && !black.Disabled && mail.IsVisibleInTree() && !mail.Disabled
            && unread.IsVisibleInTree()
            && apps.GetNode<Button>("Settings").IsVisibleInTree()
            && !apps.GetNode<Button>("Compendium").IsVisibleInTree()
            && !apps.GetNode<Button>("RunHistory").IsVisibleInTree(), "专用桌面显示协议移植、邮件和设置，隐藏图鉴和出击记录");
        Check(black.AccessibilityName == "协议移植", "桌面快捷方式名称为协议移植");
        await Capture("desktop");
        await Click(apps.GetNode<Button>("Settings"));
        Check(!black.HasFocus() && tree.Paused && !build.IsSelectionActive, "设置不触发领取");
        await Escape();
        await Click(mail);
        var inbox = App<MailApp>(desktop);
        var row = inbox.FindChild("Rows", true, false).GetChildren().OfType<Button>().Single();
        await Click(row);
        Check(((Control)inbox.FindChild("Reader", true, false)).IsVisibleInTree()
            && !unread.Visible && SaveManager.Instance.ReadInbox().Single().IsRead, "电脑能读现有入住信并清除未读红点");
        await Escape();
        Check(((Control)inbox.FindChild("List", true, false)).IsVisibleInTree() && tree.Paused, "邮件正文返回列表");
        await Escape();
        Check(!inbox.IsVisibleInTree() && tree.Paused && !build.IsSelectionActive, "邮件列表返回桌面，不占选牌");

        await Click(black);
        var app = App<BlackCardApp>(desktop);
        var coins = player.GetGold();
        Check(app.IsVisibleInTree() && !app.GetNode<Button>("Window/Confirm").Visible
            && !build.IsSelectionActive && player.GetGold() == coins, "有核心而协议池为空时无提取按钮且不发金币");
        await Escape();
        build.ResetBuildState();
        await Click(black);
        app = App<BlackCardApp>(desktop);
        Check(!app.GetNode<Button>("Window/LoadoutPage").Visible && player.GetGold() == coins,
            "无核心时不提供装配且未确认不发金币");
        await Capture("compensation", app.GetNode<Control>("Window"));
        await Click(app.GetNode<Button>("Window/Confirm"));
        app.Confirm();
        Check(!app.GetNode<Button>("Window/Confirm").Visible && player.GetGold() == coins + 10,
            "空手确认领取固定补偿一次");
        await Escape();

        build.ResetBuildState();
        BlackCardPreviewData.Load(build);
        Check(build.EquipCore(player, machine), "恢复机械核心并注入两项示例协议");
        await Click(black);
        app = App<BlackCardApp>(desktop);
        Check(app.IsVisibleInTree() && build.IsSelectionActive && !task.Visible, "打开协议移植应用占用选牌");
        string first = app.GetNode<Button>("Window/Card0").AccessibilityName;
        await Escape();
        Check(tree.Paused && !IsInstanceValid(app) && !build.IsSelectionActive && build.CollectedBlackCards.Count == 0,
            "未领取时 Esc 返回桌面，无自动领取");
        await Click(black);
        app = App<BlackCardApp>(desktop);
        await Click(app.GetNode<Button>("Window/Minimize"));
        Check(!app.IsVisibleInTree() && task.IsVisibleInTree() && tree.Paused, "最小化到任务栏");
        Check(task.Text == "协议移植", "最小化后任务栏名称为协议移植");
        await Click(mail);
        Check(inbox.IsVisibleInTree() && build.IsSelectionActive && !unread.Visible, "可在协议移植最小化后查信，保留选择会话");
        await Capture("mail");
        await Click(task);
        Check(app.IsVisibleInTree() && App<BlackCardApp>(desktop) == app && !task.Visible
            && !inbox.IsVisibleInTree() && desktop.GetNode<Button>("Desktop/Taskbar/Tasks/Mail").IsVisibleInTree(),
            "从邮件切回协议移植时任务栏恢复原窗口");
        var left = app.GetNode<Button>("Window/Card0");
        var right = app.GetNode<Button>("Window/Card1");
        Check(right.IsVisibleInTree() && left.GlobalPosition.X < right.GlobalPosition.X && first == left.AccessibilityName
            && left.AccessibilityName != right.AccessibilityName, "两项不同的候选协议左右排列");
        var window = app.GetNode<Control>("Window");
        var frame = window.GetNode<NinePatchRect>("Frame");
        Check(frame.Material is ShaderMaterial && window.Material == null && frame.ShowBehindParent
            && frame.MouseFilter == Control.MouseFilterEnum.Ignore && (frame.Size * frame.Scale).IsEqualApprox(window.Size),
            "窗框独立着色并铺满提取窗口，不遮挡内容或截获点击");
        var orbs = window.GetChildren().OfType<Node2D>().Where(n => n.IsVisibleInTree()).OrderBy(n => n.Position.X).ToArray();
        string DonorScene(Button choice)
        {
            var sample = build.BlackCardPool.Single(c => choice.AccessibilityName.StartsWith(c.DisplayName, StringComparison.Ordinal));
            var source = build.FindEffectById(sample.BlackSourceCardId)!;
            return build.CorePool.Single(core => core.BuildClass == source.BuildClass).OrbScene!.ResourcePath;
        }
        Check(orbs.Length == 3 && orbs[0].SceneFilePath == DonorScene(left)
            && orbs[1].SceneFilePath == machine.OrbScene!.ResourcePath && orbs[2].SceneFilePath == DonorScene(right),
            "双路汇流按实际候选顺序展示两个来源核心，中央展示当前核心");
        await Capture("routing-ready", window);
        string selected = left.AccessibilityName;
        await Click(left, orbs[0].Position - left.Position);
        var confirm = app.GetNode<Button>("Window/Confirm");
        Check(!confirm.Disabled, "直接点击核心图案可选中协议");
        for (int i = 0; i < 3; i++)
        {
            app.SetPreviewStyle(i);
            await Frames(12);
            if (i != 0) Check(orbs.All(orb => !IsInstanceValid(orb)), "切换样式后释放双路汇流外观");
            await Click(right, app.SelectionMark(1) - right.Position);
            Check(right.HasFocus(), $"样式 {i + 1} 点第二项的圆圈可选中");
            if (i == 0) await Capture("routing-right", window);
            await Click(left, app.SelectionMark(0) - left.Position);
            Check(left.HasFocus(), $"样式 {i + 1} 点第一项的圆圈可切回");
            Check(build.CollectedBlackCards.Count == 0 && app.IsVisibleInTree(), $"样式 {i + 1} 选中左侧协议，未确认不提取");
            Check(confirm.IsVisibleInTree() && !confirm.Disabled && confirm.AccessibilityName == "确认提取",
                $"样式 {i + 1} 选中后显示可操作的确认提取按钮");
            await Capture($"style-{i + 1}");
            if (i == 0) await Capture("routing-left", window);
        }
        app.SetPreviewStyle(0);
        await Frames();
        await Click(confirm);
        var owned = build.CollectedBlackCards.Single();
        var instance = player.EffectController.GetEffect(owned.EffectId);
        Check(instance != null && build.EquippedBlackCards.Single() == owned && app.IsVisibleInTree()
            && selected.StartsWith(owned.DisplayName, StringComparison.Ordinal),
            $"提取并接入 {owned.DisplayName}");
        var icons = window.GetChildren().OfType<Node2D>().Where(n => n.IsVisibleInTree()).OrderBy(n => n.Position.Y).ToArray();
        Check(icons.Length == 2 && icons[0].SceneFilePath == machine.OrbScene!.ResourcePath
            && icons[1].SceneFilePath == DonorScene(left) && left.GetRect().HasPoint(icons[1].Position)
            && (frame.Size * frame.Scale).IsEqualApprox(window.Size),
            "配置页按当前核心和已提取的协议显示图标，窗框随行数调整");
        await Capture("claimed");
        await Capture("routing-config", window);
        await Escape();
        Check(!IsInstanceValid(app) && !build.IsSelectionActive && tree.Paused, "提取后 Esc 只关闭应用");
        await Click(black);
        app = App<BlackCardApp>(desktop);
        await Click(app.GetNode<Button>("Window/ClaimPage"));
        Check(!app.GetNode<Button>("Window/Card0").IsVisibleInTree(), "本层再次查看提取页无新候选");
        await Capture("routing-used", app.GetNode<Control>("Window"));
        await Click(app.GetNode<Button>("Window/LoadoutPage"));
        Check(app.GetNode<Button>("Window/Card0").IsVisibleInTree(), "小窗口的配置页签能切回已有协议");
        await Click(app.GetNode<Button>("Window/ClaimPage"));
        app.Confirm();
        await Frames();
        Check(build.CollectedBlackCards.Single() == owned && build.EquippedBlackCards.Single() == owned
            && player.EffectController.GetEffect(owned.EffectId) == instance && instance!.CurrentStacks == 1,
            "同层重开确认不派发或重装");
        await Click(app.GetNode<Button>("Window/Close"));
        Check(!IsInstanceValid(app) && !build.IsSelectionActive && tree.Paused, "点击标题栏关闭键释放协议会话，返回桌面");
        await CheckLoadout(desktop, black, build, player);
        await Click(black);
        await Click(App<BlackCardApp>(desktop).GetNode<Button>("Window/Minimize"));
        Check(build.IsSelectionActive && task.Visible, "带最小化会话退出电脑");
        await Escape();
        await Until(() => !tree.Paused && !manager.IsPlaying && !IsInstanceValid(desktop), "退出电脑释放桌面和交互");
        await Frames();
        Check(PauseManager.Instance.PauseCount == 0 && !build.IsSelectionActive && player.CanProcess()
            && camera.Zoom.IsEqualApprox(zoom), $"恢复控制、选牌和原镜头倍率 {zoom}，实际 {camera.Zoom}");
    }

    // 独立测试关使用当前场景作为楼层标识，分开模拟剩余三次领取，交互仍在真实电脑上完成。
    private async Task CheckLoadout(DesktopMenu desktop, Button shortcut, BuildSelectionManager build, SamplePlayer player)
    {
        var tree = GetTree();
        var stage = tree.CurrentScene;
        var floors = new Node[] { new(), new(), new() };
        BlackCardProbe.AddTestCards(build);
        try
        {
            foreach (var floor in floors)
            {
                tree.Root.AddChild(floor);
                tree.CurrentScene = floor;
                await Click(shortcut);
                var window = App<BlackCardApp>(desktop).GetNode<Control>("Window");
                await Click(window.GetNode<Button>("Card1"));
                await Click(window.GetNode<Button>("Confirm"));
                Check(build.EquippedBlackCards.Count == 2, "有空位自动接入，两项接满后保持配置");
                if (floor != floors.Last()) await Escape();
            }
            var app = App<BlackCardApp>(desktop);
            var cards = build.CollectedBlackCards.ToArray();
            Check(cards.Length == 4 && build.EquippedBlackCards.SequenceEqual(cards.Take(2)), "四次提取后仍接入前两项协议");
            var apply = app.GetNode<Button>("Window/Confirm");
            var spare = app.GetNode<Button>("Window/Card3");
            await Click(spare);
            Check(apply.Disabled && build.EquippedBlackCards.SequenceEqual(cards.Take(2)), "直接点第三项协议不能超出两个槽位");
            var list = app.GetNode<Control>("Window");
            Check(list.GetChildren().OfType<Node2D>().Count(n => n.IsVisibleInTree()) == cards.Length + 1
                && spare.GetRect().End.Y < apply.Position.Y, "四项配置和宿主图标齐全，末行不遮挡应用按钮");
            await Capture("routing-full", list);
            await Click(app.GetNode<Button>("Window/Card0"));
            await Click(spare);
            Check(!apply.Disabled && build.EquippedBlackCards.SequenceEqual(cards.Take(2)), "确认前保持原组合");
            await Click(apply);
            Check(build.EquippedBlackCards.SequenceEqual(new[] { cards[1], cards[3] })
                && player.EffectController.GetEffect(cards[0].EffectId) == null
                && player.EffectController.GetEffect(cards[3].EffectId) != null, "确认配置时断开原协议并接入备用协议");
            await Escape();
        }
        finally
        {
            tree.CurrentScene = stage;
            foreach (var floor in floors) floor.QueueFree();
        }
    }

    private static T App<T>(DesktopMenu desktop) where T : Control =>
        desktop.GetNode("AppWindows").GetChildren().OfType<T>().Single();

    private async Task Frames(int count = 4)
    {
        for (int i = 0; i < count; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
    }

    private async Task Until(Func<bool> condition, string message)
    {
        for (int i = 0; i < 90 && !condition(); i++) await Frames();
        Check(condition(), message);
    }

    private async Task Click(Button button, Vector2? local = null)
    {
        var point = button.GetGlobalTransformWithCanvas() * (local ?? button.Size / 2);
        Check(button.IsVisibleInTree() && !button.Disabled && GetViewport().GetVisibleRect().HasPoint(point),
            $"点击 {button.Name} @ {point}");
        GetViewport().PushInput(new InputEventMouseMotion { Position = point, GlobalPosition = point }, true);
        foreach (bool down in new[] { true, false })
            GetViewport().PushInput(new InputEventMouseButton
                { Position = point, GlobalPosition = point, Pressed = down, ButtonIndex = MouseButton.Left, Factor = 1 }, true);
        await Frames();
    }

    private async Task Escape()
    {
        foreach (bool down in new[] { true, false })
            GetViewport().PushInput(new InputEventKey { PhysicalKeycode = Key.Escape, Keycode = Key.Escape, Pressed = down });
        await Frames();
    }

    private void CheckDirectories()
    {
        static string Full(string path) => Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
        string root = Full(OS.GetEnvironment("KURO_BLACK_COMPUTER_ROOT"));
        string project = Full(ProjectSettings.GlobalizePath("res://"));
        static bool Inside(string path, string parent) => path.Equals(parent, StringComparison.OrdinalIgnoreCase)
            || path.StartsWith(parent + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
        _output = OS.GetEnvironment("KURO_BLACK_COMPUTER_OUTPUT");
        Check(Guid.TryParseExact(Path.GetFileName(root), "N", out _) && !Inside(root, project)
            && Full(ProjectSettings.GlobalizePath("user://")).Equals(
                Path.Combine(root, "roaming", "Godot", "app_userdata", "Kuros"), StringComparison.OrdinalIgnoreCase)
            && (_output.Length == 0 || Path.IsPathFullyQualified(_output) && !Inside(Full(_output), project)),
            "测试存档和预览图使用工程外目录");
    }

    private async Task Capture(string name, Control? window = null)
    {
        if (_output.Length == 0) return;
        await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        using var frame = GetViewport().GetTexture().GetImage();
        if (window != null)
        {
            var bounds = window.GetGlobalTransformWithCanvas() * new Rect2(Vector2.Zero, window.Size);
            using var view = frame.GetRegion((Rect2I)bounds);
            Check(view.SavePng(Path.Combine(_output, name + ".png")) == Error.Ok, $"保存协议移植窗口 {name}.png");
            return;
        }
        Check(frame.GetSize() == new Vector2I(1920, 1080)
            && frame.SavePng(Path.Combine(_output, name + ".png")) == Error.Ok, $"保存 1920×1080 {name}.png，视口 {frame.GetSize()}");
    }
}
#endif
