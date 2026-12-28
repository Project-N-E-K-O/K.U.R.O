using Godot;
using System.Linq;
using Kuros.Managers;
using Kuros.Systems;
using Kuros.UI;
using Kuros.Utils;

namespace Kuros.Scenes;

public partial class DesktopMenu : Control
{
    public const string ScenePath = "res://scenes/ui/menus/DesktopMenu.tscn";

    [Signal] public delegate void ComputerClosedEventHandler();

    [Export] public PackedScene SaveSlotsScene { get; set; } = null!;
    // 选档和住宅场景都会加载桌面，子窗口的贴图等到首次打开才加载。
    [Export(PropertyHint.File, "*.tscn")] public string SettingsScenePath { get; set; } = "";
    [Export(PropertyHint.File, "*.tscn")] public string CompendiumScenePath { get; set; } = "";
    [Export(PropertyHint.File, "*.tscn")] public string RunHistoryScenePath { get; set; } = "";
    [Export(PropertyHint.File, "*.tscn")] public string MailScenePath { get; set; } = "";
    [Export(PropertyHint.File, "*.tscn")] public string BlackCardScenePath { get; set; } = "";

    internal bool IsInGameComputer { get; set; }
    internal HomeDesktopPage InitialPage { get; set; }

    private Control _desktop = null!;
    private Control _appWindows = null!;
    private Control _actionMenu = null!;
    private Button _startButton = null!;
    private Button _start = null!;
    private Button _cancelAction = null!;
    private Button _settingsButton = null!;
    private Button _compendiumButton = null!;
    private Button _runHistoryButton = null!;
    private Control _tasks = null!;
    private Button _compendiumTask = null!;
    private Button _runHistoryTask = null!;
    private Button _mailButton = null!;
    private Button _mailTask = null!;
    private Button _blackCardButton = null!;
    private Button _blackCardTask = null!;
    private Control _unread = null!;
    private SaveManager? _saves;
    private Button _closeProfile = null!;
    private Label _profileLabel = null!;
    private Label _profileError = null!;
    private Control? _activeApp;
    private Button? _appShortcut;
    private Button? _appTask;
    private SaveSlotSelection? _saveSlots;
    private SettingsMenu? _settings;
    private CompendiumWindow? _compendium;
    private RunHistoryApp? _runHistory;
    private MailApp? _mail;
    private BlackCardApp? _blackCard;
    private (Node Source, SamplePlayer Player)? _terminal;
    private bool _closing;
    private bool _enteringGame;

    internal void UseBlackCardTerminal(Node source, SamplePlayer player)
    {
        if (IsInsideTree() || _terminal != null)
            throw new System.InvalidOperationException("协议移植终端须在桌面入树前绑定一次。");
        _terminal = (source, player);
        IsInGameComputer = true;
        InitialPage = HomeDesktopPage.None;
    }

    // 入场时桌面层会从根节点移到 homeTable。重新入树不会再次调用 _Ready。
    public override void _EnterTree()
    {
        if (!IsInGameComputer || SaveManager.Instance is not { } saves) return;
        _saves = saves;
        saves.CurrentSaveSelected += ResetMailbox;
        saves.InboxChanged += RefreshInbox;
    }

    public override void _Ready()
    {
        if (!IsInGameComputer)
        {
            UIManager.Instance?.ClearAllUI();
            DialogicUtils.CleanupPersistentState(this);
        }

        _desktop = GetNode<Control>("Desktop");
        _appWindows = GetNode<Control>("AppWindows");
        _profileLabel = GetNode<Label>("Desktop/Profile");
        _profileError = GetNode<Label>("ProfileError");
        _closeProfile = GetNode<Button>("CloseProfile");

        const string apps = "Desktop/Apps/";
        const string actions = "Content/ActionBand/Actions/";
        _actionMenu = GetNode<Control>("Desktop/ActionMenu");
        _startButton = GetNode<Button>("Desktop/Taskbar/StartButton");
        _start = _actionMenu.GetNode<Button>(actions + "StartGame");
        _cancelAction = _actionMenu.GetNode<Button>("Content/Cancel");
        _compendiumButton = GetNode<Button>(apps + "Compendium");
        _runHistoryButton = GetNode<Button>(apps + "RunHistory");
        _tasks = GetNode<Control>("Desktop/Taskbar/Tasks");
        _compendiumTask = _tasks.GetNode<Button>("Compendium");
        _runHistoryTask = _tasks.GetNode<Button>("RunHistory");
        _blackCardButton = GetNode<Button>(apps + "BlackCard");
        _blackCardTask = _tasks.GetNode<Button>("BlackCard");
        _mailButton = GetNode<Button>(apps + "Mail");
        _unread = _mailButton.GetNode<Control>("Unread");
        _mailTask = _tasks.GetNode<Button>("Mail");
        _mailButton.Pressed += OpenMail;
        _mailTask.Pressed += OpenMail;
        _settingsButton = GetNode<Button>(apps + "Settings");
        _settingsButton.Pressed += () => OpenSettings(_settingsButton);
        var returnButton = _actionMenu.GetNode<Button>(actions + "ReturnToTitle");
        var quitButton = _actionMenu.GetNode<Button>(actions + "Quit");
        var emptyFocus = new StyleBoxEmpty();
        foreach (var node in _desktop.FindChildren("*", "Button", owned: false))
            RegisterButtonFeedback((Button)node, emptyFocus);

        if (_terminal != null)
        {
            // 专用桌面不接线选档、图鉴、记录或系统操作，隐藏按钮也不能代为调用。
            foreach (var button in new[] { _compendiumButton, _compendiumTask, _runHistoryButton, _runHistoryTask,
                _closeProfile, _start, _cancelAction, returnButton, quitButton })
            {
                button.Disabled = true;
                button.Hide();
            }
            _actionMenu.Hide();
            _blackCardButton.Disabled = _blackCardTask.Disabled = false;
            _blackCardButton.Show();
            _blackCardButton.Pressed += OpenBlackCard;
            _blackCardTask.Pressed += OpenBlackCard;
            _startButton.TooltipText = "关闭电脑并返回当前游戏";
            _startButton.AccessibilityName = "返回游戏";
            _startButton.Pressed += () =>
            {
                _startButton.SetPressedNoSignal(false);
                if (_activeApp == null) CloseComputer();
            };
            RefreshDesktop();
            _blackCardButton.GrabFocus();
            return;
        }

        _blackCardButton.QueueFree();
        _blackCardTask.QueueFree();
        _closeProfile.Pressed += CloseProfiles;
        _startButton.Pressed += ToggleActionMenu;
        _cancelAction.Pressed += () => CloseActionMenu();
        _compendiumButton.Pressed += OpenCompendium;
        _runHistoryButton.Pressed += OpenRunHistory;
        _compendiumTask.Pressed += OpenCompendium;
        _runHistoryTask.Pressed += OpenRunHistory;
        var quit = GetNode<ConfirmationDialog>("QuitConfirmation");
        RegisterButtonFeedback(_closeProfile, emptyFocus);
        RegisterButtonFeedback(quit.GetOkButton(), emptyFocus);
        RegisterButtonFeedback(quit.GetCancelButton(), emptyFocus);

        _start.Pressed += () =>
        {
            CloseActionMenu();
            if (IsInGameComputer) CloseComputer();
            else EnterHome();
        };

        if (IsInGameComputer && InitialPage == HomeDesktopPage.None)
        {
            _start.TooltipText = "关闭电脑并返回当前游戏";
            _start.AccessibilityName = "返回游戏";
        }
        else if (InitialPage == HomeDesktopPage.RunHistory)
        {
            _start.TooltipText = string.Empty;
            _start.AccessibilityName = "返回住宅区";
        }

        returnButton.Pressed += () =>
        {
            CloseActionMenu();
            ReturnToTitle();
        };
        quitButton.Pressed += () =>
        {
            CloseActionMenu();
            quit.PopupCentered();
        };
        quit.Canceled += _startButton.GrabFocus;
        quit.Confirmed += () => GetTree().Quit();
        quit.WindowInput += input =>
        {
            if (!IsEscapePressed(input)) return;
            quit.SetInputAsHandled();
            quit.Hide();
            _startButton.GrabFocus();
        };

        RefreshDesktop();
        if (_start.Disabled)
            OpenProfiles();
        else if (IsInGameComputer && InitialPage == HomeDesktopPage.RunHistory)
            OpenRunHistory();
        else
        {
            _startButton.GrabFocus();
            // 从结算返回桌面时可能已有当前档案。
            if (!IsInGameComputer) Callable.From(EnterHome).CallDeferred();
        }
    }

    public override void _ExitTree()
    {
        ReleaseBlackCard();
        if (_saves == null) return;
        _saves.CurrentSaveSelected -= ResetMailbox;
        _saves.InboxChanged -= RefreshInbox;
        _saves = null;
    }

    private static void RegisterButtonFeedback(Button button, StyleBoxEmpty emptyFocus)
    {
        var surface = button.GetThemeStylebox("normal");
        button.AddThemeStyleboxOverride("hover", surface);
        button.AddThemeStyleboxOverride("pressed", surface);
        button.AddThemeStyleboxOverride("hover_pressed", surface);
        button.AddThemeStyleboxOverride("focus", emptyFocus);
        button.Draw += () => UpdateButtonFeedback(button);
    }

    private static void UpdateButtonFeedback(Button button)
    {
        float brightness = button.GetDrawMode() switch
        {
            BaseButton.DrawMode.Pressed or BaseButton.DrawMode.HoverPressed => 0.80f,
            BaseButton.DrawMode.Hover => 1.16f,
            BaseButton.DrawMode.Normal when button.HasFocus() => 1.16f,
            _ => 1f,
        };

        var color = new Color(brightness, brightness, brightness);
        if (button.SelfModulate != color)
            button.SelfModulate = color;
    }

    public override void _Input(InputEvent input)
    {
        if (_enteringGame || _closing || !IsVisibleInTree()) return;

        if (_actionMenu.IsVisibleInTree() && (IsEscapePressed(input) || IsOutsideActionMenuClick(input)))
        {
            GetViewport().SetInputAsHandled();
            CloseActionMenu();
            return;
        }

        // 设置、图鉴和档案选择各自处理 Esc，包括取消设置中的改键捕获。
        if (!IsEscapePressed(input)) return;
        if (_activeApp != null)
        {
            if (_activeApp == _mail)
            {
                GetViewport().SetInputAsHandled();
                if (!_mail!.ReturnToList()) CloseApp();
            }
            else if (_activeApp == _runHistory || _activeApp == _blackCard)
            {
                GetViewport().SetInputAsHandled();
                CloseApp();
            }
            return;
        }

        GetViewport().SetInputAsHandled();
        if (IsInGameComputer) CloseComputer();
        else ReturnToTitle();
    }

    internal static bool IsEscapePressed(InputEvent input) =>
        input is InputEventKey { Pressed: true, Echo: false } key
        && (key.Keycode == Key.Escape || key.PhysicalKeycode == Key.Escape);

    private bool IsOutsideActionMenuClick(InputEvent input)
    {
        if (input is not InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.Left } mouse)
            return false;

        // 窗口缩放或快速移动时，按本次点击的位置判断，避免误关操作面板。
        var position = GetCanvasTransform().AffineInverse() * mouse.Position;
        return !_actionMenu.GetGlobalRect().HasPoint(position) && !_startButton.GetGlobalRect().HasPoint(position);
    }

    private void ToggleActionMenu()
    {
        if (_terminal != null) return;
        if (_actionMenu.Visible)
        {
            CloseActionMenu();
            return;
        }

        _actionMenu.Show();
        _startButton.SetPressedNoSignal(true);
        (_start.Disabled ? _cancelAction : _start).GrabFocus();
    }

    private void CloseActionMenu(bool restoreFocus = true)
    {
        _actionMenu.Hide();
        _startButton.SetPressedNoSignal(false);
        if (restoreFocus) _startButton.GrabFocus();
    }

    private void RefreshDesktop()
    {
        RefreshMailShortcut();
        if (_terminal != null)
        {
            _profileLabel.Hide();
            return;
        }
        var profile = SaveManager.Instance?.CurrentGameData;
        _start.Disabled = !IsInGameComputer && profile == null;
        _compendiumButton.Disabled = !IsInGameComputer || profile == null;
        _profileLabel.Visible = profile != null;
        if (profile != null) _profileLabel.Text = $"当前档案  {profile.SlotIndex + 1}";
    }

    internal void FocusComputerCloseButton()
    {
        if (_terminal != null)
        {
            if (_activeApp == null) _blackCardButton.GrabFocus();
        }
        else if (_activeApp != null && _activeApp == _runHistory)
            _runHistory?.Frame.CloseButton.GrabFocus();
        else
            _startButton.GrabFocus();
    }

    private void CloseComputer()
    {
        if (_closing) return;
        _closing = true;
        ReleaseBlackCard();
        EmitSignal(SignalName.ComputerClosed);
    }

    private void OpenProfiles()
    {
        if (_terminal != null) return;
        if (_saveSlots == null)
        {
            _saveSlots = SaveSlotsScene.Instantiate<SaveSlotSelection>();
            _saveSlots.SelectProfileOnly = true;
            _saveSlots.SlotSelected += SelectProfile;
            _saveSlots.BackRequested += CloseProfiles;
            AddApp(_saveSlots);
        }
        OpenApp(_saveSlots);
        _closeProfile.Show();
        _saveSlots.RefreshSlots();
        _saveSlots.SlotButton0?.GrabFocus();
    }

    private void CloseProfiles()
    {
        if (_terminal != null) return;
        // 未选择档案时，关闭选择器会回到标题页。
        if (SaveManager.Instance?.CurrentGameData == null)
        {
            ReturnToTitle();
            return;
        }
        CloseApp();
    }

    private void ReturnToTitle()
    {
        if (_terminal != null || _enteringGame) return;

        var error = GetTree().ChangeSceneToFile(TitleScreen.ScenePath);
        if (error == Error.Ok)
        {
            RunStateReset.AfterSceneChange();
            SaveManager.Instance?.ClearCurrentGameData();
        }
        else
            GD.PushError($"[DesktopMenu] 无法返回标题页：{error}");
    }

    private void SelectProfile(int slotIndex)
    {
        if (_terminal != null) return;
        var saves = SaveManager.Instance;
        if (_enteringGame || saves == null) return;

        if (saves.HasSave(slotIndex))
        {
            var profile = saves.LoadGame(slotIndex);
            if (profile == null)
            {
                ShowError("读取档案失败");
                return;
            }
            saves.SetCurrentGameData(profile);
        }
        else if (!saves.NewGame(slotIndex))
        {
            ShowError("创建档案失败");
            return;
        }

        CloseApp();
        EnterHome();
    }

    private void ShowError(string message)
    {
        _profileError.Text = message;
        _profileError.Show();
    }

    private T? LoadApp<T>(string path, Button shortcut) where T : Control
    {
        var scene = !string.IsNullOrWhiteSpace(path) && ResourceLoader.Exists(path, "PackedScene")
            ? ResourceLoader.Load(path, "PackedScene") as PackedScene : null;
        var instance = scene?.Instantiate();
        if (instance is T app) return app;

        // 配置指向了其他场景时，释放未挂入场景树的实例，保留原来的桌面和窗口。
        instance?.Free();
        GD.PushWarning($"[DesktopMenu] 无法加载 {typeof(T).Name}：{path}");
        ShowError($"无法打开{shortcut.AccessibilityName}");
        if (_activeApp == null) shortcut.GrabFocus();
        return null;
    }

    private void OpenSettings(Button shortcut)
    {
        if (_closing || _activeApp != null) return;
        if (_settings == null)
        {
            _settings = LoadApp<SettingsMenu>(SettingsScenePath, shortcut);
            if (_settings == null) return;
            _settings.BackRequested += () => { if (_activeApp == _settings) CloseApp(); };
            AddApp(_settings);
        }
        OpenApp(_settings, shortcut);
        _settings.BackButton.GrabFocus();
    }

    private void OpenCompendium()
    {
        if (_terminal != null || _compendiumButton.Disabled) return;
        if (_compendium == null)
        {
            _compendium = LoadApp<CompendiumWindow>(CompendiumScenePath, _compendiumButton);
            if (_compendium == null) return;
            AddApp(_compendium);
            _compendium.CompendiumClosed += CloseApp;
            _compendium.Frame.MinimizeButton.Pressed += MinimizeApp;
        }
        OpenWindow(_compendium, _compendiumButton, _compendiumTask);
        _compendium.ShowWindow();
        _compendium.Frame.CloseButton.GrabFocus();
    }

    // 设置独占输入。有前景窗口时只有已最小化的任务能恢复。
    private bool CanOpenWindow(Button task) =>
        !_closing && (_activeApp == null || (_appTask != null && task.Visible));

    private void OpenBlackCard()
    {
        if (_terminal is not { } terminal || !CanOpenWindow(_blackCardTask)) return;
        if (!IsInstanceValid(terminal.Source) || !terminal.Source.IsInsideTree() || terminal.Source.IsQueuedForDeletion()
            || !IsInstanceValid(terminal.Player) || !terminal.Player.IsInsideTree() || terminal.Player.IsDeadOrDying)
        {
            CloseComputer();
            return;
        }

        bool restoring = _blackCard != null;
        if (_blackCard == null)
        {
            _blackCard = LoadApp<BlackCardApp>(BlackCardScenePath, _blackCardButton);
            if (_blackCard == null) return;
            AddApp(_blackCard);
            _blackCard.CloseRequested += CloseBlackCard;
            _blackCard.MinimizeRequested += MinimizeBlackCard;
        }
        var app = _blackCard;
        OpenWindow(app, _blackCardButton, _blackCardTask);
        if (!restoring) app.Open(terminal.Source, terminal.Player);
        if (_activeApp == app) app.FocusDefault();
    }

    private void CloseBlackCard()
    {
        if (_blackCard != null && _activeApp == _blackCard) CloseApp();
    }

    private void MinimizeBlackCard()
    {
        if (_blackCard != null && _activeApp == _blackCard) MinimizeApp();
    }

    private void ReleaseBlackCard()
    {
        var app = _blackCard;
        _blackCard = null;
        if (app == null || !IsInstanceValid(app)) return;
        app.CloseRequested -= CloseBlackCard;
        app.MinimizeRequested -= MinimizeBlackCard;
        app.CloseSession();
        app.QueueFree();
        _blackCardTask.Hide();
    }

    private void RefreshMailShortcut()
    {
        _mailButton.Disabled = _saves?.CurrentGameData == null;
        _unread.Visible = !_mailButton.Disabled && _saves!.ReadInbox().Any(m => !m.IsRead);
    }

    private void RefreshInbox()
    {
        RefreshMailShortcut();
        if (_mail != null && (_mail.Visible || _mailTask.Visible)) _mail.RefreshList();
    }

    private void ResetMailbox()
    {
        if (_mail != null)
        {
            if (_activeApp == _mail) CloseApp();
            _mailTask.Hide();
            _mail.QueueFree();
            _mail = null;
        }
        RefreshMailShortcut();
    }

    private void OpenMail()
    {
        if (_mailButton.Disabled || !CanOpenWindow(_mailTask)) return;
        if (_mail == null)
        {
            _mail = LoadApp<MailApp>(MailScenePath, _mailButton);
            if (_mail == null) return;
            AddApp(_mail);
            var mail = _mail;
            void CloseMail() { if (_activeApp == mail) CloseApp(); }
            mail.Frame.MinimizeButton.Pressed += () => { if (_activeApp == mail) MinimizeApp(); };
            mail.Frame.CloseButton.Pressed += CloseMail;
            mail.Frame.FooterClose.Pressed += CloseMail;
        }
        bool restoring = _mailTask.Visible;
        OpenWindow(_mail, _mailButton, _mailTask);
        if (!restoring) _mail.ShowList();
        _mail.Frame.CloseButton.GrabFocus();
    }

    private void OpenRunHistory()
    {
        if (_terminal != null) return;
        if (_runHistory == null)
        {
            _runHistory = LoadApp<RunHistoryApp>(RunHistoryScenePath, _runHistoryButton);
            if (_runHistory == null) return;
            AddApp(_runHistory);
            _runHistory.Frame.MinimizeButton.Pressed += MinimizeApp;
            _runHistory.Frame.CloseButton.Pressed += CloseApp;
            _runHistory.Frame.FooterClose.Pressed += CloseApp;
        }
        bool restoring = _runHistoryTask.Visible;
        OpenWindow(_runHistory, _runHistoryButton, _runHistoryTask);
        if (!restoring) _runHistory.Refresh();
        _runHistory.Frame.CloseButton.GrabFocus();
    }

    // 任务栏只列出已最小化的实例。切换任务时先收起前景窗口，不重建其内容。
    private void OpenWindow(Control app, Button shortcut, Button task)
    {
        if (_appTask != null) MinimizeApp();
        task.Hide();
        OpenApp(app, shortcut);
        _appTask = task;
        app.MouseFilter = MouseFilterEnum.Ignore;
        _tasks.MouseBehaviorRecursive = MouseBehaviorRecursiveEnum.Enabled;
        _tasks.FocusBehaviorRecursive = FocusBehaviorRecursiveEnum.Enabled;
    }

    private void MinimizeApp()
    {
        if (_appTask is not { } task) return;
        task.Show();
        HideApp();
        task.GrabFocus();
    }

    private void AddApp(Control app)
    {
        app.Hide();
        _appWindows.AddChild(app);
    }

    private void OpenApp(Control app, Button? shortcut = null)
    {
        CloseActionMenu(restoreFocus: false);
        _profileError.Hide();
        _desktop.Visible = app != _saveSlots;
        _desktop.MouseBehaviorRecursive = MouseBehaviorRecursiveEnum.Disabled;
        _desktop.FocusBehaviorRecursive = FocusBehaviorRecursiveEnum.Disabled;
        _profileLabel.Hide();
        _activeApp = app;
        _appShortcut = shortcut;
        app.Show();
    }

    private void CloseApp()
    {
        bool closingBlackCard = _blackCard != null && _activeApp == _blackCard;
        HideApp();
        if (closingBlackCard) ReleaseBlackCard();
    }

    private void HideApp()
    {
        _activeApp?.Hide();
        _activeApp = null;
        _appTask = null;
        _closeProfile.Hide();
        _profileError.Hide();
        _desktop.Show();
        _desktop.MouseBehaviorRecursive = MouseBehaviorRecursiveEnum.Inherited;
        _desktop.FocusBehaviorRecursive = FocusBehaviorRecursiveEnum.Inherited;
        _tasks.MouseBehaviorRecursive = MouseBehaviorRecursiveEnum.Inherited;
        _tasks.FocusBehaviorRecursive = FocusBehaviorRecursiveEnum.Inherited;
        RefreshDesktop();

        if (_appShortcut is { Disabled: false } shortcut)
            shortcut.GrabFocus();
        else
            _settingsButton.GrabFocus();
        _appShortcut = null;
    }

    private void EnterHome()
    {
        if (IsInGameComputer || _enteringGame || !IsInsideTree() || SaveManager.Instance?.CurrentGameData == null)
            return;

        _enteringGame = true;
        var error = StageHomeArrivalController.EnterFromDesktop(GetTree());
        if (error == Error.Ok) return;

        GD.PushError($"[DesktopMenu] 无法进入 Stage_home：{error}");
        _enteringGame = false;
        OpenProfiles();
        ShowError("无法进入住宅区，请重试");
    }
}
