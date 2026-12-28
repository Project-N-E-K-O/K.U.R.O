using System;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using Kuros.Environments;
using Kuros.Fx;
using Kuros.Managers;
using Kuros.Scenes;
using Kuros.Systems;
using Kuros.Systems.Cutscene;
using Kuros.Systems.Mail;
using Kuros.UI;
using Path = System.IO.Path;

/// <summary>通过 RunDesktopWindowsChecks.ps1 创建独立用户目录并保存预览。</summary>
public partial class DesktopWindowsProbe : Node
{
    private enum DisplayMode { Windowed, Borderless, Fullscreen }
    private static readonly Vector2I LogicalSize = new(1920, 1080);
    private PackedScene _scene = null!;
    private int _exits;
    private bool _fullscreen;
    private string _output = "";
    private DisplayMode _mode;
    private int _preferredHeight;
    private int _height;

    public override async void _Ready()
    {
        try
        {
            _output = CheckOutputDirectory();
            var args = OS.GetCmdlineUserArgs();
            _fullscreen = args.Contains("--fullscreen-check");
            _mode = _fullscreen ? DisplayMode.Fullscreen : DisplayMode.Windowed;
            _preferredHeight = args.Contains("--720p") ? 720 : 1080;
            _height = _preferredHeight;
            GetViewport().NotifyMouseEntered();
            bool mailOnly = args.Contains("--mail-only");
            if (args.Contains("--ui-only"))
            {
                await Settle();
                await CheckInitialDisplay(null);
            }
            else if (!mailOnly) await CheckStartup();
            var table = GD.Load<PackedScene>("res://scenes/environments/homeTable.tscn").Instantiate<HomeComputerController>();
            _scene = table.DesktopScene;
            table.Free();
            if (mailOnly)
            {
                await Settle();
                await CheckMailbox();
                await CheckHomeTable();
                GD.Print("[DesktopWindowsProbe] COMPLETE mailbox");
                GetTree().Quit();
                return;
            }
            var desktop = await Open(null);
            Check(!ResourceLoader.HasCached("res://assets/ui/menu/window_frame.png"), "空闲桌面不加载大窗框");
            Check(desktop.GetNode<Button>("Desktop/Apps/Compendium").Disabled, "无档案时图鉴应禁用");
            Check(desktop.GetNode<Button>("Desktop/Apps/Mail").Disabled, "无档案时邮箱应禁用");
            var shortcuts = desktop.GetNode("Desktop/Apps").GetChildren().OfType<Button>().ToArray();
            Check(shortcuts.Length == 4, "桌面快捷方式数量");
            foreach (var button in shortcuts)
            {
                Check(button.Icon != null && button.Text.Length == 0 && button.TooltipText.Length > 0
                    && button.AccessibilityName == button.TooltipText, $"{button.Name} 只显示图标，保留提示和无障碍名称");
                foreach (var state in new[] { "normal", "hover", "pressed", "hover_pressed", "focus", "disabled" })
                    Check(button.GetThemeStylebox(state) is StyleBoxEmpty, $"{button.Name} 在 {state} 时无底框");
            }
            await Capture("desktop-no-profile");
            await Click(desktop.GetNode<Button>("Desktop/Apps/RunHistory"));
            Check(App<RunHistoryApp>(desktop).Visible, "无档案仍可查看空记录");
            await Capture("empty");
            await Escape();
            Check(!App<RunHistoryApp>(desktop).Visible && _exits == 0, "记录 Esc 只退出窗口");
            await Unload(desktop);

            await CheckMailbox();
            var profile = MakeProfile();
            desktop = await Open(profile);
            GetTree().Paused = true;
            Check(!desktop.GetNode<Button>("Desktop/Apps/Mail").Disabled, "有档案时住宅电脑开放邮箱");
            await Capture("shortcuts");
            await Click(desktop.GetNode<Button>("Desktop/Taskbar/StartButton"));
            await Click(Child<Button>(desktop.GetNode("Desktop/ActionMenu"), "Quit"));
            var quit = desktop.GetNode<ConfirmationDialog>("QuitConfirmation");
            await Capture("quit");
            Check(quit.Visible, "点击关机窗口的退出图标应显示确认框");
            Check(quit.GetThemeStylebox("panel") is StyleBoxTexture, $"退出确认应使用桌面底板，实际 {quit.GetThemeStylebox("panel").GetClass()}");
            await Escape();
            Check(!quit.Visible && _exits == 0, "Esc 取消退出并留在桌面");
            await Click(desktop.GetNode<Button>("Desktop/Taskbar/StartButton"));
            Check(desktop.GetNode<Control>("Desktop/ActionMenu").Visible, "可再次打开关机窗口");
            await Click(desktop, at: desktop.Size * 0.25f);
            Check(!desktop.GetNode<Control>("Desktop/ActionMenu").Visible, "点关机窗口外部应收起窗口");
            await CheckWindows(desktop);
            await CheckSettings(desktop);
            GetTree().Paused = false;
            Check(_exits == 0, "应用操作不应退出电脑");
            await Escape();
            Check(_exits == 1, "桌面 Esc 只退出一次");
            await Unload(desktop);

            desktop = await Open(profile, HomeDesktopPage.RunHistory);
            var history = App<RunHistoryApp>(desktop);
            Check(history.IsVisibleInTree(), "结算后应直接进入记录");
            await Click(Child<Button>(history, "FooterClose"));
            Check(!history.Visible && _exits == 1, "底部关闭应留在桌面");
            await Click(desktop.GetNode<Button>("Desktop/Apps/Compendium"));
            await Click(Child<Button>(App<CompendiumWindow>(desktop), "MinimizeButton"));
            await Unload(desktop);
            await CheckHomeTable();
            SaveManager.Instance.ClearCurrentGameData();
            await CheckMainMenu();
            GD.Print("[DesktopWindowsProbe] COMPLETE");
            GetTree().Quit();
        }
        catch (Exception e) { GD.PushError($"[DesktopWindowsProbe] {e}"); GetTree().Quit(1); }
    }

    private async Task CheckMailbox()
    {
        var saves = SaveManager.Instance;
        // 在隔离的探针进程里扩充目录，正式档案只投递酒店的入住许可。
        var catalog = GD.Load<MailCatalog>("res://resources/mail/inbox.tres");
        var permit = catalog.Letters.Single(m => m.MailId == "hotel.check_in");
        Check(permit.DeliverOn == MailTrigger.Home && permit.Sender.Portrait != null, "入住许可资源");
        foreach (var trigger in new[] { MailTrigger.Story, MailTrigger.RunFinished, MailTrigger.RunCleared })
            catalog.Letters.Add(new MailDefinition { Sender = new MailSender { DisplayName = "测试" },
                MailId = $"test.{trigger}", Subject = trigger.ToString(), Body = "测试邮件", DeliverOn = trigger });
        var empty = await Open(null);
        Check(empty.GetNode<Button>("Desktop/Apps/Mail").Disabled, "无档案时邮箱应禁用");
        await Unload(empty);
        Check(saves.NewGame(1), "创建独立的邮箱测试档案");
        var desktop = await Open(saves.CurrentGameData);
        var shortcut = desktop.GetNode<Button>("Desktop/Apps/Mail");
        var dot = shortcut.GetNode<Control>("Unread");
        var task = desktop.GetNode<Button>("Desktop/Taskbar/Tasks/Mail");
        Check(!shortcut.Disabled, "有档案时住宅电脑开放邮箱");
        Check(!dot.Visible && !ResourceLoader.HasCached(desktop.MailScenePath), "空邮箱隐藏红点且未加载窗口");
        await Click(shortcut);
        var app = App<MailApp>(desktop);
        var list = Child<ScrollContainer>(app, "List");
        var reader = Child<ScrollContainer>(app, "Reader");
        var rows = Child<VBoxContainer>(app, "Rows");
        Button[] Rows() => rows.GetChildren().OfType<Button>().ToArray();
        string[] Subjects() => Rows().Select(b => Child<Label>(b, "Subject").Text).ToArray();
        Check(Child<Label>(app, "Empty").IsVisibleInTree() && !reader.Visible, "首封投递前为空");
        await Escape();
        // 无效槽号模拟写盘失败，界面和内存都必须等到成功后再更新。
        var initial = saves.CurrentGameData!;
        initial.SlotIndex = -1;
        Check(!saves.DeliverHomeMail() && !dot.Visible && !saves.ReadInbox().Any(), "投递失败不产生幽灵邮件");
        initial.SlotIndex = 1;
        Check(saves.DeliverHomeMail() && saves.DeliverHomeMail() && saves.ReadInbox().Single().Content.MailId == permit.MailId
            && dot.Visible, "重复返家只收一次初始信");
        var welcome = saves.ReadInbox().Single();
        // 入场时桌面所在的 CanvasLayer 会从场景树根节点移到 homeTable。
        var layer = new CanvasLayer();
        AddChild(layer);
        desktop.Reparent(layer);
        await Settle();
        var unread = saves.CurrentGameData!;
        unread.SlotIndex = -1;
        Check(!saves.MarkMailRead(unread, permit.MailId) && dot.Visible && !saves.ReadInbox().Single().IsRead,
            "写入失败仍未读");
        unread.SlotIndex = 1;
        saves.BeginRun();
        Check(saves.FinishRun(RunOutcome.NotCleared, true) && saves.FinishRun(RunOutcome.NotCleared, true)
            && saves.CurrentGameData!.ReadRunHistory().Count() == 1 && saves.ReadInbox().Count() == 2,
            "结算信和结算记录均不重复");
        var manager = new CutsceneManager();
        AddChild(manager);
        var step = new DeliverMailStep { MailId = "test.Story" };
        var seq = new CutsceneSequence { SequenceId = "MailboxProbe", Steps = { new WaitStep { Duration = 0.5f }, step } };
        var owner = new Node();
        AddChild(owner);
        var cancelled = new CutsceneContext(manager, seq, owner);
        owner.QueueFree();
        await step.Execute(cancelled);
        Check(saves.ReadInbox().Count() == 2, "取消过场不投信");
        var playing = manager.PlayCutscene(seq);
        manager.RequestSkip();
        await playing;
        manager.QueueFree();
        Check(saves.ReadInbox().Count() == 3 && saves.ReadInbox().All(m => !m.IsRead), "跳过过场仍执行投递");
        Check(!ResourceLoader.HasCached(permit.ImagePath), "打开前不加载大图");

        GetTree().Paused = true;
        await Click(shortcut);
        Check(list.IsVisibleInTree() && !reader.Visible && Rows().Length == 3, "默认只展示列表");
        var first = Rows()[0];
        first.GrabFocus();
        await Settle();
        Check(saves.ReadInbox().All(m => !m.IsRead), "聚焦不等于阅读");
        await Click(Rows().Single(b => Child<Label>(b, "Subject").Text == "Story"));
        Check(!Child<Control>(app, "Illustration").Visible && saves.ReadInbox().Count(m => m.IsRead) == 1,
            "纯文字邮件点开即读");
        await Escape();
        Check(list.IsVisibleInTree() && Subjects().Last() == "Story" && dot.Visible, "返回时未读在前");
        await Click(Rows().Single(b => Child<Label>(b, "Subject").Text == welcome.Content.Subject));
        Check(reader.IsVisibleInTree() && !list.Visible && Child<TextureRect>(app, "Image").Texture != null
            && Child<Label>(app, "Body").Text == permit.Body, "图文邮件正常显示");
        await Click(app.Frame.MinimizeButton);
        Check(task.IsVisibleInTree() && !app.Visible, "邮箱收起到任务栏");
        await Click(task);
        Check(reader.IsVisibleInTree() && !task.Visible, "恢复正文");
        await Click(Child<Button>(app, "Back"));
        Check(Subjects()[0] == saves.ReadInbox().Single(m => !m.IsRead).Content.Subject, "未读邮件始终置顶");
        await Click(Rows()[0]);
        Check(!dot.Visible && saves.ReadInbox().All(m => m.IsRead), "最后一封已读后清除红点");
        await Click(app.Frame.FooterClose);
        Check(!app.Visible && !task.Visible, "关闭不最小化");
        await Click(shortcut);
        Check(list.IsVisibleInTree() && Rows().Length == 3 && rows.GetChildCount() == 4, "重开列表且无空分组");
        await Click(app.Frame.MinimizeButton);
        GetTree().Paused = false;
        var previous = saves.CurrentGameData!;
        Check(saves.NewGame(2), "创建第二个邮箱");
        await Settle();
        Check(!task.Visible && !IsInstanceValid(app) && !saves.ReadInbox().Any() && !dot.Visible
            && !saves.MarkMailRead(previous, step.MailId), "切档清理旧邮件窗口与回调");
        saves.SetCurrentGameData(saves.LoadGame(1));
        Check(saves.DeliverStoryMail(step.MailId) && saves.ReadInbox().Count() == 3 && saves.ReadInbox().All(m => m.IsRead)
            && saves.ReadInbox().Single(m => m.Content.MailId == welcome.Content.MailId).ReceivedAt == welcome.ReceivedAt,
            "读盘后不重新投递，保留已读及原收信时间");
        saves.BeginRun();
        Check(saves.FinishRun(RunOutcome.Cleared) && saves.ReadInbox().Count() == 4 &&
            saves.ReadInbox().Single(m => !m.IsRead).Content.MailId == "test.RunCleared", "通关信只在通关后发放");
        saves.SetCurrentGameData(saves.LoadGame(2));
        Check(!saves.ReadInbox().Any(), "第二个档案不串信");
        await Unload(desktop);
        layer.QueueFree();
        GC.KeepAlive(catalog);
    }

    private static string CheckOutputDirectory()
    {
        const StringComparison comparison = StringComparison.OrdinalIgnoreCase;
        static string Normalize(string path) => Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
        string output = OS.GetEnvironment("KURO_DESKTOP_CHECK_DIR");
        Check(Path.IsPathFullyQualified(output), "请通过 RunDesktopWindowsChecks.ps1 启动独立测试");
        output = Normalize(output);
        string project = Normalize(ProjectSettings.GlobalizePath("res://"));
        Check(Guid.TryParseExact(Path.GetFileName(output), "N", out _)
            && !output.Equals(project, comparison) && !output.StartsWith(project + Path.DirectorySeparatorChar, comparison)
            && Normalize(ProjectSettings.GlobalizePath("user://")).Equals(
                Path.Combine(output, "roaming", "Godot", "app_userdata", "Kuros"), comparison)
            && Normalize(OS.GetEnvironment("LOCALAPPDATA")).Equals(Path.Combine(output, "local"), comparison),
            "必须使用项目外独立的测试存档、缓存与截图目录");
        return output;
    }

    private async Task CheckStartup()
    {
        var tree = GetTree();
        var autoloads = tree.Root.GetChildren();
        Check(autoloads.OfType<EnemyStageWarmer>().Count() == 1, "敌人预热只注册一次");
        var particles = autoloads.OfType<ParticleEffectWarmer>().Single();
        var frames = new System.Collections.Generic.Dictionary<string, int>();
        void OnParticle(Node child)
        {
            // 在回调中只采样，断言留在探针的异常处理范围内。
            frames[child.SceneFilePath] = Engine.GetFramesDrawn();
        }
        particles.ChildEnteredTree += OnParticle;
        await Settle();
        var title = GD.Load<PackedScene>(TitleScreen.ScenePath).Instantiate<TitleScreen>();
        tree.Root.AddChild(title);
        tree.CurrentScene = title;
        await ToSignal(tree.CreateTimer(0.7), SceneTreeTimer.SignalName.Timeout);
        particles.ChildEnteredTree -= OnParticle;
        if (DisplayServer.GetName() != "headless")
        {
            Check(frames.Count == particles.ScenesToWarm.Count && frames.Count > 0
                && frames.Values.All(frame => frame > 0) && frames.Values.Distinct().Count() == frames.Count
                && particles.GetChildCount() == 0, "首帧后分帧预热并释放每个粒子场景");
        }
        Check(!ResourceLoader.HasCached(DesktopMenu.ScenePath), "标题页不预加载桌面");
        await CheckInitialDisplay(_fullscreen ? "title" : null);
        await PressKey(Key.Space);
        var desktop = tree.CurrentScene as DesktopMenu ?? throw new Exception("标题页按键未进入选档");
        Check(Child<Button>(desktop, "SlotButton0").IsVisibleInTree(), "标题页按键进入选档");
        foreach (var path in new[] { desktop.SettingsScenePath, desktop.CompendiumScenePath, desktop.RunHistoryScenePath, desktop.MailScenePath })
            Check(!string.IsNullOrWhiteSpace(path) && !ResourceLoader.HasCached(path), $"选档不加载 {path}");
        tree.CurrentScene = this;
        await Unload(desktop);
    }

    private async Task CheckInitialDisplay(string? screenshot)
    {
        if (DisplayServer.GetName() != "headless")
        {
            // 不主动写入任何设置，直接检查旧版 Preset 启动后得到的窗口和画面。
            if (!_fullscreen)
            {
                var workspace = DisplayServer.ScreenGetUsableRect(DisplayServer.WindowGetCurrentScreen()).Size;
                var borders = DisplayServer.WindowGetSizeWithDecorations() - DisplayServer.WindowGetSize();
                _height = new[] { 1080, 900, 720, 540 }.First(h => h <= _preferredHeight
                    && h * 16 / 9 + borders.X <= workspace.X && h + borders.Y <= workspace.Y);
            }
            CheckWindow();
            await Capture(screenshot);
        }
    }

    private async Task CheckHomeTable()
    {
        var tree = GetTree();
        var home = GD.Load<PackedScene>("res://scenes/Stage_home.tscn").Instantiate<BattleSceneManager>();
        bool generated = false;
        home.GetNode<StageGeneratorManager>("StageGeneratorManager").StageGenerated += () => generated = true;
        tree.Root.AddChild(home);
        tree.CurrentScene = home;
        for (int i = 0; i < 300 && !generated; i++) await Settle();
        Check(generated, "住宅区生成完成");
        var manager = home.GetNode<CutsceneManager>("CutsceneManager");
        var table = Child<HomeComputerController>(home, "homeTable");
        await ToSignal(tree.CreateTimer(1), SceneTreeTimer.SignalName.Timeout);
        for (int i = 0; i < 60 && manager.IsPlaying; i++) { manager.RequestSkip(); await Settle(); }
        home.Player.GlobalPosition = table.ToGlobal(Vector2.Down * 55);
        await Settle();
        Check(table.GetNode<Label>("HintLabel").IsVisibleInTree(), "靠近住宅区电脑出现交互提示");
        Input.ActionPress("interact");
        await Settle();
        Input.ActionRelease("interact");
        for (int i = 0; i < 90 && !tree.Paused; i++) await Settle();
        var desktop = Child<DesktopMenu>(table, "DesktopMenu");
        var pause = UIManager.Instance.GetUI<BattleMenu>("BattleMenu");
        Check(tree.Paused && !pause.IsOpen && desktop.CanProcess(), "电脑接管输入并暂停游戏");
        var mail = desktop.GetNode<Button>("Desktop/Apps/Mail");
        Check(mail.GetNode<Control>("Unread").IsVisibleInTree(), "住宅生成成功后收到问候");
        await Click(mail);
        var inbox = App<MailApp>(desktop);
        Check(SaveManager.Instance.ReadInbox().Single().Content.MailId == "hotel.check_in", "首封来信为入住许可");
        await Capture("mail-list");
        await Click(Child<VBoxContainer>(inbox, "Rows").GetChildren().OfType<Button>().Single());
        Check(!mail.GetNode<Control>("Unread").Visible, "看完许可清除红点");
        await Capture("mail-letter");
        await Escape();
        Check(Child<ScrollContainer>(inbox, "List").IsVisibleInTree() && tree.Paused, "阅读时 Esc 只返回列表");
        await Escape();
        Check(!inbox.Visible && !pause.IsOpen && tree.Paused, "列表 Esc 只返回电脑");
        await Click(desktop.GetNode<Button>("Desktop/Apps/Compendium"));
        Check(App<CompendiumWindow>(desktop).IsVisibleInTree(), "从电脑进入图鉴");
        await Escape();
        Check(!App<CompendiumWindow>(desktop).Visible && !pause.IsOpen && tree.Paused, "Esc 只返回电脑");
        await Escape();
        for (int i = 0; i < 90 && manager.IsPlaying; i++) await Settle();
        await Settle();
        Check(!tree.Paused && !IsInstanceValid(desktop) && !manager.IsPlaying, "退出电脑恢复游戏并释放窗口");
        await Escape();
        Check(pause.IsOpen && pause.FindChild("CompendiumButton") == null, "实际暂停菜单没有图鉴");
        await Capture("pause");
        await Click(pause.SettingsButton);
        var settings = UIManager.Instance.GetUI<SettingsMenu>("SettingsMenu");
        Check(settings.IsVisibleInTree() && settings.SceneFilePath.EndsWith("/SettingsMenu.tscn"), "暂停使用原设置");
        await Escape();
        Check(!settings.Visible && pause.IsVisibleInTree(), "原设置返回暂停菜单");
        await Escape();
        Check(!tree.Paused, "暂停菜单可继续游戏");
        home.UnloadAllUI();
        tree.CurrentScene = this;
        home.QueueFree();
        await Settle();
    }

    private async Task CheckMainMenu()
    {
        var main = GD.Load<PackedScene>("res://scenes/ui/menus/MainMenu.tscn").Instantiate<MainMenuManager>();
        AddChild(main);
        await Settle();
        await Click(main.SettingsButton);
        var settings = UIManager.Instance.GetUI<SettingsMenu>("SettingsMenu");
        Check(settings.IsVisibleInTree() && settings.SceneFilePath.EndsWith("/SettingsMenu.tscn"), "主菜单使用原设置");
        await Capture("original-settings");
        await Click(settings.BackButton);
        Check(!settings.Visible && main.SettingsButton.IsVisibleInTree(), "原设置返回主菜单");
        main.QueueFree();
        await Settle();
    }

    private static GameSaveData MakeProfile()
    {
        var data = new GameSaveData();
        var cards = new[] { "Normal_A_001", "Machine_B_009", "Normal_C_001", "Machine_B_001", "Normal_B_002",
            "Machine_A_003", "Normal_A_003", "Normal_C_006", "Machine_A_001", "Machine_A_002" }
            .Select(id => RunCard.FromEffect(GD.Load<BuildEffectDefinition>($"res://resources/builds/Build{id}.tres"), 1, true)).ToArray();
        var items = new[] { "回旋镖", "法棍", "激光笔", "机械冲撞臂" }
            .Select((name, i) => new RunItem(name, name, "", $"res://assets/weapons/{name}.png", i + 1)).ToArray();
        for (int i = 0; i < 24; i++)
            data.AppendRunRecord(new RunRecord($"run-{i}", 1796032200 + i * 3720, 1230 + i * 33,
                i % 3 == 2 ? RunOutcome.Cleared : RunOutcome.NotCleared, 120 + i, cards, items, Died: i % 3 == 1));
        return data;
    }

    private async Task CheckWindows(DesktopMenu desktop)
    {
        var apps = desktop.GetNode<Control>("Desktop/Apps");
        var tasks = desktop.GetNode<Control>("Desktop/Taskbar/Tasks");
        await Click(apps.GetNode<Button>("RunHistory"));
        var history = App<RunHistoryApp>(desktop);
        var entries = Child<VBoxContainer>(history, "Entries");
        Check(entries.GetChildCount() == 20, "记录第一页应显示 20 条");
        await Capture("history");
        await Click(Child<Button>(history, "Next"));
        Check(entries.GetChildCount() == 4, "记录第二页应显示剩余 4 条");
        var row = entries.GetChild<Button>(1);
        await Click(row);
        Check(Child<Label>(history, "Result").Text == "通关" && Child<Control>(history, "Items").GetChildCount() == 4,
            "记录选择应更新结算结果和道具");
        var cards = Child<BuildCardList>(history, "BuildCardList");
        await Click(cards, MouseButton.WheelDown);
        int scroll = cards.ScrollVertical;
        Check(row.ButtonPressed && scroll > 0, "选择第二条记录并滚动构筑");
        await Click(Child<Button>(history, "MinimizeButton"));
        var historyTask = tasks.GetNode<Button>("RunHistory");
        Check(!history.Visible && historyTask.IsVisibleInTree(), "记录收起到任务栏");

        await Click(apps.GetNode<Button>("Compendium"));
        var book = App<CompendiumWindow>(desktop);
        var tabs = book.Tabs.GetTabBar();
        var grids = new[] { book.MonsterGrid, book.NpcGrid, book.WeaponGrid };
        var titles = new[] { book.MonsterName, book.NpcName, book.WeaponName };
        for (int i = 0; i < grids.Length; i++)
        {
            await Click(tabs, at: tabs.GetTabRect(i).GetCenter());
            Check(book.Tabs.CurrentTab == i && grids[i].IsVisibleInTree() && grids[i].Columns == 4, $"图鉴分类 {i}");
            var cell = grids[i].GetChild<Button>(1);
            string previous = titles[i].Text;
            await Click(cell);
            Check(cell.ButtonPressed && titles[i].Text != previous, $"图鉴分类 {i} 选择条目并更新详情");
            if (i == 0) await Capture("compendium");
        }
        var gridScroll = (ScrollContainer)book.WeaponGrid.GetParent();
        await Click(gridScroll, MouseButton.WheelDown);
        int bookScroll = gridScroll.ScrollVertical;
        Check(bookScroll > 0, "图鉴列表可滚动");
        await Click(Child<Button>(book, "MinimizeButton"));
        var bookTask = tasks.GetNode<Button>("Compendium");
        Check(!book.Visible && bookTask.IsVisibleInTree() && historyTask.IsVisibleInTree(), "两个窗口均可从任务栏恢复");
        await Capture("desktop");
        await Click(historyTask);
        Check(history.IsVisibleInTree() && entries.GetChildCount() == 4 && row.ButtonPressed && cards.ScrollVertical == scroll,
            "恢复记录保留分页、选择和滚动位置");
        await Click(bookTask);
        Check(!history.Visible && historyTask.Visible && book.Visible && gridScroll.ScrollVertical == bookScroll,
            "从前景窗口切换任务并保留图鉴滚动位置");
        await Click(historyTask);
        Check(history.Visible && row.ButtonPressed && !book.Visible, "任务切换后仍为同一条记录");
        await Click(Child<Button>(history, "CloseButton"));
        Check(!history.Visible && !historyTask.Visible && bookTask.IsVisibleInTree(), "关闭记录不影响图鉴");
        await Click(bookTask);
        Check(book.IsVisibleInTree() && book.Tabs.CurrentTab == 2 && book.WeaponGrid.GetChild<Button>(1).ButtonPressed,
            "恢复图鉴保留页签和选择");
        await Click(Child<Button>(book, "FooterClose"));
        Check(!book.Visible && !bookTask.Visible, "图鉴底部关闭");
        await Click(apps.GetNode<Button>("Compendium"));
        await Escape();
        Check(!book.IsVisibleInTree(), "图鉴 Esc 返回桌面");
    }

    private async Task CheckSettings(DesktopMenu desktop)
    {
        var pause = GD.Load<PackedScene>("res://scenes/ui/menus/BattleMenu.tscn").Instantiate<BattleMenu>();
        Check(pause.FindChild("CompendiumButton") == null && pause.FindChild("SettingsButton") is Button, "暂停菜单只保留设置入口");
        pause.Free();
        var shortcut = desktop.GetNode<Button>("Desktop/Apps/Settings");
        await Click(shortcut);
        var menu = App<SettingsMenu>(desktop);
        CheckDisplayOptions(menu);
        var pages = Child<TabContainer>(menu, "SettingsTabs");
        var names = new[] { "Display", "Audio", "Input", "Api" };
        var original = GD.Load<PackedScene>("res://scenes/ui/menus/SettingsMenu.tscn").Instantiate<SettingsMenu>();
        original.Hide();
        AddChild(original);
        for (int i = 0; i < names.Length; i++)
        {
            await Click(menu.TabButtons[i]);
            Check(pages.CurrentTab == i && pages.GetCurrentTabControl().IsVisibleInTree(), $"设置切页 {names[i]}");
            if (i == 1)
            {
                var initial = original.MasterVolumeSlider.Value;
                menu.MasterVolumeSlider.Value = 63;
                Check(original.MasterVolumeSlider.Value == 63, "电脑音量同步至原设置");
                original.MasterVolumeSlider.Value = 82;
                Check(menu.MasterVolumeSlider.Value == 82, "原设置音量同步至电脑");
                await Capture("audio");
                original.MasterVolumeSlider.Value = initial;
            }
            else await Capture(i == 0 ? "settings" : names[i].ToLowerInvariant());
            if (i == 0 || i == 3)
            {
                var option = i == 0 ? menu.WindowModeOption : menu.AIProviderOption;
                int previous = option.Selected;
                await Click(option);
                var popup = option.GetPopup();
                Check(popup.Visible && popup.GetThemeStylebox("panel") is StyleBoxTexture
                    && popup.GetThemeStylebox("hover") is StyleBoxTexture, $"{option.Name} 展开美术下拉框");
                await Capture(i == 0 ? "dropdown" : "api-dropdown");
                await Escape();
                Check(!popup.Visible, $"Esc 应收起 {option.Name} 下拉列表");
                Check(menu.IsVisibleInTree() && option.Selected == previous, "收起下拉列表应保留设置窗口和原值");
            }
            if (i == 2)
            {
                var badges = menu.FindChildren("*", owned: false).OfType<KeyHintBadge>().Where(b => b.IsVisibleInTree()).ToArray();
                Check(badges.Length > 0 && badges.All(b => b.GetChildren().OfType<Panel>().Any(p =>
                    p.GetThemeStylebox("panel") is StyleBoxTexture) && !b.GetChildren().OfType<CanvasGroup>().Any()),
                    "电脑改键提示使用贴图键帽，无手绘着色器分组");
                var rebind = menu.RebindList.GetChild(0).GetChildren().OfType<Button>().First();
                string before = rebind.Text;
                await Click(rebind);
                Check(rebind.Text != before, "点击改键开始捕获");
                await Escape();
                Check(menu.IsVisibleInTree() && rebind.Text == before, "捕获中 Esc 只取消改键");
            }
            if (i == 3)
                Check(!menu.FindChildren("*", owned: false).OfType<InteractionKeyHint>().Any(h => h.IsVisibleInTree()),
                    "切换到 API 页不应残留改键提示");
        }
        menu.HoldThresholdSlider.Value = 0.55;
        await Click(menu.AIModelInput);
        menu.AIModelInput.Text = "desktop-preview1";
        menu.AIModelInput.CaretColumn = menu.AIModelInput.Text.Length;
        await PressKey(Key.Backspace);
        Check(menu.IsVisibleInTree() && menu.AIModelInput.Text == "desktop-preview", "API 输入框退格只删除字符");
        await PressKey(Key.Enter);
        Check(menu.IsVisibleInTree() && pages.CurrentTab == 3, "API 输入框确认不应关闭设置");
        await Click(menu.TabButtons[0]);
        CheckSavedDisplay();
        if (_fullscreen) await ExerciseDisplay(menu, restoreFullscreen: false);
        await Click(menu.CrtToggle!);
        Check(menu.CrtToggle!.ButtonPressed && menu.CrtStateLabel?.Text == "开启", "CRT 开关和文字一致");
        await Click(menu.BackButton);
        Check(!menu.Visible && shortcut.HasFocus(), "关闭设置后焦点回到桌面快捷方式");
        original.Show();
        await Settle();
        Check(original.CrtToggle!.ButtonPressed && original.AIModelInput.Text == "desktop-preview"
            && Mathf.IsEqualApprox(original.HoldThresholdSlider.Value, 0.55), "已缓存的暂停设置同步电脑更改");
        CheckDisplayOptions(original);
        original.CrtToggle.ButtonPressed = false;
        if (_fullscreen) await ExerciseDisplay(original, restoreFullscreen: true);
        original.HoldThresholdSlider.Value = 0.35;
        original.AIModelInput.Text = "";
        original.AIModelInput.EmitSignal(LineEdit.SignalName.TextChanged, "");
        original.QueueFree();
        await Settle();
        await Click(shortcut);
        CheckDisplayOptions(menu);
        CheckSavedDisplay();
        Check(!menu.CrtToggle.ButtonPressed && menu.CrtStateLabel?.Text == "关闭" && menu.AIModelInput.Text == ""
            && Mathf.IsEqualApprox(menu.HoldThresholdSlider.Value, 0.35), "已缓存的电脑设置同步暂停菜单更改");
        await Escape();
        Check(!menu.IsVisibleInTree(), "设置 Esc 返回桌面");
    }

    private void CheckDisplayOptions(SettingsMenu menu)
    {
        var modes = menu.WindowModeOption;
        var sizes = menu.ResolutionOption;
        Check(modes.IsVisibleInTree() && !modes.Disabled && modes.ItemCount == 3 && modes.Selected == (int)_mode
            && sizes.IsVisibleInTree() && !sizes.Disabled && sizes.GetSelectedId() == _height
            && sizes.GetItemText(sizes.Selected) == $"{_height * 16 / 9} × {_height}",
            $"{menu.SceneFilePath} 应显示 {_mode} / {_height}p，实际 {modes.Text} / {sizes.Text}");
    }

    private void CheckSavedDisplay()
    {
        using var config = new ConfigFile();
        Check(config.Load("user://config/window_settings.cfg") == Error.Ok
            && config.GetValue("Window", "Mode", "").AsString() == _mode.ToString()
            && config.GetValue("Window", "ResolutionHeight", 0).AsInt32() == _preferredHeight,
            $"设置变更后应分开保存 {_mode} 和首选分辨率 {_preferredHeight}p");
    }

    private void CheckWindow()
    {
        var pixels = DisplayServer.WindowGetSize();
        var mode = DisplayServer.WindowGetMode();
        var screen = DisplayServer.ScreenGetSize(DisplayServer.WindowGetCurrentScreen());
        if (_mode == DisplayMode.Fullscreen)
            Check(mode == DisplayServer.WindowMode.Fullscreen && pixels == screen, $"应为非独占全屏 {screen}，实际 {mode} {pixels}");
        else
            Check(mode == DisplayServer.WindowMode.Windowed
                && DisplayServer.WindowGetFlag(DisplayServer.WindowFlags.Borderless) == (_mode == DisplayMode.Borderless)
                && pixels == new Vector2I(_height * 16 / 9, _height)
                && GetWindow().ContentScaleMode == Window.ContentScaleModeEnum.CanvasItems,
                $"应为 {_mode} {_height}p 窗口，实际 {mode} {pixels}");
        Check(GetViewport().GetVisibleRect().Size.IsEqualApprox(LogicalSize),
            $"逻辑视口应保持 {LogicalSize}，实际 {GetViewport().GetVisibleRect()}");
    }

    private async Task ExerciseDisplay(SettingsMenu menu, bool restoreFullscreen)
    {
        // 桌面停在无边框，由已经缓存的原设置接着切换并恢复全屏。
        if (_mode != DisplayMode.Fullscreen) await ChangeDisplay(menu, DisplayMode.Fullscreen, _height);
        var screen = DisplayServer.ScreenGetSize(DisplayServer.WindowGetCurrentScreen());
        if (screen.X >= 2560 && screen.Y >= 1440)
            await ChangeDisplay(menu, DisplayMode.Fullscreen, 1440);
        if (_height != 900) await ChangeDisplay(menu, DisplayMode.Fullscreen, 900);
        await ChangeDisplay(menu, DisplayMode.Fullscreen, 720);
        await ChangeDisplay(menu, DisplayMode.Windowed, 720);
        if (menu.ResolutionOption.GetItemIndex(900) >= 0)
            await ChangeDisplay(menu, DisplayMode.Windowed, 900);
        await ChangeDisplay(menu, DisplayMode.Borderless, _height);
        if (!restoreFullscreen) return;
        if (menu.ResolutionOption.GetItemIndex(1080) >= 0)
            await ChangeDisplay(menu, DisplayMode.Borderless, 1080);
        await ChangeDisplay(menu, DisplayMode.Fullscreen, _height);
        if (_height != 1080) await ChangeDisplay(menu, DisplayMode.Fullscreen, 1080);
    }

    private async Task ChangeDisplay(SettingsMenu menu, DisplayMode mode, int height)
    {
        bool changeMode = _mode != mode;
        var option = changeMode ? menu.WindowModeOption : menu.ResolutionOption;
        int index = changeMode ? (int)mode : option.GetItemIndex(height);
        Check(index >= 0 && !option.IsItemDisabled(index), $"缺少可用选项 {mode} / {height}p");
        option.Select(index);
        option.EmitSignal(OptionButton.SignalName.ItemSelected, index);
        await Settle();
        _mode = mode;
        if (!changeMode) _preferredHeight = height;
        _height = height;
        CheckWindow();
        CheckDisplayOptions(menu);
        CheckSavedDisplay();
        await Capture(null);
        // 用实际窗口像素发送事件，核对不同渲染尺寸下的鼠标映射。
        var toggle = menu.CrtToggle!;
        await Click(toggle, fromWindow: true);
        Check(toggle.ButtonPressed, $"{mode} / {height}p 点击 CRT 开关");
        await Click(toggle, fromWindow: true);
        Check(!toggle.ButtonPressed, $"{mode} / {height}p 恢复 CRT 状态");
        GD.Print($"[DesktopWindowsProbe] {menu.SceneFilePath} {mode} {height}p");
    }

    private async Task<DesktopMenu> Open(GameSaveData? data, HomeDesktopPage page = HomeDesktopPage.None)
    {
        SaveManager.Instance.SetCurrentGameData(data);
        var desktop = _scene.Instantiate<DesktopMenu>();
        desktop.ProcessMode = ProcessModeEnum.Always;
        desktop.IsInGameComputer = true;
        desktop.InitialPage = page;
        desktop.ComputerClosed += () => _exits++;
        AddChild(desktop);
        await Settle();
        return desktop;
    }

    private async Task Unload(DesktopMenu desktop)
    {
        desktop.QueueFree();
        await Settle();
        Check(!IsInstanceValid(desktop), "桌面卸载");
    }

    private static T Child<T>(Node node, string name) where T : Node =>
        node.FindChild(name, true, false) as T ?? throw new Exception($"缺失 {node.Name}/{name}");
    private static T App<T>(DesktopMenu desktop) where T : Control =>
        desktop.GetNode("AppWindows").GetChildren().OfType<T>().Single();

    private async Task Click(Control control, MouseButton button = MouseButton.Left, Vector2? at = null, bool fromWindow = false)
    {
        var point = control.GetGlobalTransformWithCanvas() * (at ?? control.Size / 2);
        Check(control.IsVisibleInTree() && GetViewport().GetVisibleRect().HasPoint(point), $"点击 {control.Name} @ {point}");
        if (fromWindow)
        {
            Vector2 pixels = DisplayServer.WindowGetSize();
            float scale = Mathf.Min(pixels.X / LogicalSize.X, pixels.Y / LogicalSize.Y);
            point = (pixels / 2 + (point - (Vector2)LogicalSize / 2) * scale).Round();
        }
        GetViewport().PushInput(new InputEventMouseMotion { Position = point, GlobalPosition = point }, !fromWindow);
        foreach (bool pressed in new[] { true, false })
            GetViewport().PushInput(new InputEventMouseButton
                { Position = point, GlobalPosition = point, ButtonIndex = button, Pressed = pressed, Factor = 1 }, !fromWindow);
        await Settle();
    }

    private Task Escape() => PressKey(Key.Escape);

    private async Task PressKey(Key key)
    {
        foreach (bool pressed in new[] { true, false })
            GetViewport().PushInput(new InputEventKey { Keycode = key, PhysicalKeycode = key, Pressed = pressed });
        await Settle();
    }

    private async Task Settle()
    {
        for (int i = 0; i < 4; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
    }

    private async Task Capture(string? name)
    {
        if (DisplayServer.GetName() == "headless") return;
        await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        using var frame = GetViewport().GetTexture().GetImage();
        Check(frame.GetSize() == new Vector2I(_height * 16 / 9, _height), $"{_mode} {_height}p 实际绘制 {frame.GetSize()}");
        var drawn = GameSettingsManager.GetRenderTransform(GetViewport()) * GetViewport().GetVisibleRect();
        Check(drawn.Size.IsEqualApprox(frame.GetSize()), $"描边与遮罩应与画面像素一致，实际 {drawn.Size} / {frame.GetSize()}");
        if (name != null)
            Check(frame.SavePng(Path.Combine(_output, $"{name}.png")) == Error.Ok, $"保存 {name}");
    }

    private static void Check(bool condition, string message)
    {
        if (!condition) throw new Exception(message);
    }
}
