using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Kuros.Managers;
using Kuros.Systems;

namespace Kuros.UI;

/// <summary>嵌在游戏电脑桌面内。暂停和窗口栈归桌面，领取与装配归构筑管理器。</summary>
public partial class BlackCardApp : Control
{
    public enum Look { Routing, Orbit, Spectrum }
    [Export] public Look Appearance { get; set; }
    [ExportGroup("桌面窗口")]
    [Export] public Texture2D AppIcon { get; set; } = null!;
    [Export] public Texture2D MinimizeIcon { get; set; } = null!;
    [Export] public Texture2D CloseIcon { get; set; } = null!;
    [Export] public Texture2D TabOutline { get; set; } = null!;
    [Export] public Texture2D ClaimIcon { get; set; } = null!;
    [Export] public Texture2D LoadoutIcon { get; set; } = null!;
    [Export] public Texture2D ConfirmTexture { get; set; } = null!;
    public event Action? CloseRequested;
    public event Action? MinimizeRequested;

    private Control _window = null!;
    private NinePatchRect _frame = null!;
    private TextureRect _footerRule = null!;
    private Button _close = null!, _minimize = null!, _claimPage = null!, _loadoutPage = null!, _confirm = null!;
    private readonly List<Button> _choices = new();
    private readonly List<string> _draft = new();
    private BuildSelectionManager _builds = null!;
    private BlackCardSession? _session;
    private IReadOnlyList<BuildEffectDefinition> _cards = Array.Empty<BuildEffectDefinition>();
    private bool _loadout;
    private int _selected = -1;
    private string _issue = "";
    private Font _heading = null!, _body = null!;

    public override void _Ready()
    {
        _window = GetNode<Control>("Window");
        _frame = _window.GetNode<NinePatchRect>("Frame");
        _footerRule = _window.GetNode<TextureRect>("FooterRule");
        _window.Draw += Paint;
        _heading = GetThemeFont("font", "MenuHeading");
        _body = GetThemeDefaultFont();
        _minimize = ActionButton("Minimize", "最小化", Minimize);
        _close = ActionButton("Close", "关闭", () => CloseRequested?.Invoke());
        _claimPage = ActionButton("ClaimPage", "提取", () => Page(false));
        _loadoutPage = ActionButton("LoadoutPage", "配置", () => Page(true));
        _confirm = ActionButton("Confirm", "确认", Confirm);
        Resized += Layout;
        Layout();
    }

    public void Open(Node source, SamplePlayer player)
    {
        CloseSession();
        _builds = BuildSelectionManager.Instance;
        _issue = "";
        if (!IsInstanceValid(_builds)) _issue = "暂不可用";
        else _builds.TryOpenBlackCards(player, source, out _session, out _issue);
        Page(_session is { Claimed: true, IsCompensation: false });
    }

    public void CloseSession()
    {
        var session = _session;
        _session = null;
        session?.Close();
    }

    public override void _ExitTree() => CloseSession();
    private void Minimize() => MinimizeRequested?.Invoke();
    public void FocusDefault()
    {
        if (!IsVisibleInTree()) return;
        if (_cards.Count > 0) _choices[Math.Max(_selected, 0)].GrabFocus();
        else if (_confirm.Visible && !_confirm.Disabled) _confirm.GrabFocus();
        else _close.GrabFocus();
    }

    private Button ActionButton(string name, string caption, Action action)
    {
        var button = new Button
        {
            Name = name, Flat = true, AccessibilityName = caption,
            MouseDefaultCursorShape = CursorShape.PointingHand
        };
        var empty = new StyleBoxEmpty();
        foreach (string state in new[] { "normal", "hover", "pressed", "focus", "disabled", "hover_pressed" })
            button.AddThemeStyleboxOverride(state, empty);
        button.Pressed += action;
        button.ButtonDown += _window.QueueRedraw;
        button.ButtonUp += _window.QueueRedraw;
        button.MouseEntered += _window.QueueRedraw;
        button.MouseExited += _window.QueueRedraw;
        button.FocusEntered += _window.QueueRedraw;
        button.FocusExited += _window.QueueRedraw;
        _window.AddChild(button);
        return button;
    }

    private void Page(bool loadout)
    {
        _selected = -1;
        _loadout = loadout;
        _draft.Clear();
        _cards = Array.Empty<BuildEffectDefinition>();
        if (_session != null)
        {
            _issue = "";
            if (_loadout)
            {
                _cards = _builds.CollectedBlackCards.Where(c => c.BuildClass == _session.Core?.BuildClass).ToArray();
                _draft.AddRange(_builds.EquippedBlackCards.Select(c => c.EffectId));
            }
            else _cards = _session.Options;
        }
        while (_choices.Count < _cards.Count)
        {
            int index = _choices.Count;
            _choices.Add(ActionButton("Card" + index, "", () => SelectCard(index)));
        }
        for (int i = 0; i < _choices.Count; i++)
        {
            _choices[i].Visible = i < _cards.Count;
            if (i >= _cards.Count) continue;
            var card = _cards[i];
            _choices[i].AccessibilityName = card.DisplayName + " " + card.Description;
        }
        RefreshCoreIcons();
        Layout();
        FocusDefault();
    }

    private void SelectCard(int index)
    {
        if (_session == null || index < 0 || index >= _cards.Count) return;
        _issue = "";
        if (_loadout)
        {
            var id = _cards[index].EffectId;
            if (!_draft.Remove(id))
            {
                if (_draft.Count == BuildSelectionManager.BlackSlotCount)
                {
                    _issue = "请先断开一项协议";
                    _window.QueueRedraw();
                    return;
                }
                _draft.Add(id);
            }
        }
        _selected = index;
        UpdateSelection();
    }

    private bool Chosen(int index) => _loadout ? _draft.Contains(_cards[index].EffectId) : index == _selected;

    internal void Confirm()
    {
        if (_session == null || _confirm.Disabled || !_confirm.Visible) return;
        bool success;
        if (_loadout) success = _session.TrySetLoadout(_draft, out _issue);
        else if (_session.IsCompensation) success = _session.TryClaimCompensation(out _issue);
        else if (_selected >= 0) success = _session.TryClaim(_cards[_selected], out _issue);
        else return;
        if (success) Page(!_session.IsCompensation);
        else _window.QueueRedraw();
    }

    private void UpdateSelection()
    {
        bool cash = _session is { IsCompensation: true, Claimed: false };
        _confirm.Visible = cash || _cards.Count > 0;
        _confirm.Disabled = _loadout
            ? _draft.Count != Math.Min(_cards.Count, BuildSelectionManager.BlackSlotCount)
                || _draft.SequenceEqual(_builds.EquippedBlackCards.Select(c => c.EffectId))
            : !cash && _selected < 0;
        _confirm.AccessibilityName = ConfirmLabel;
        _window.QueueRedraw();
    }

    private string ConfirmLabel => _loadout ? (_confirm.Disabled && _draft.Count == Math.Min(_cards.Count, BuildSelectionManager.BlackSlotCount)
        ? "已接入" : "应用配置") : _session is { IsCompensation: true } ? "领取金币" : "确认提取";

#if DEBUG
    internal void SetPreviewStyle(int index)
    {
        if (!Enum.IsDefined((Look)index) || Appearance == (Look)index) return;
        Appearance = (Look)index;
        RefreshCoreIcons();
        Layout();
    }
#endif

    private void Layout()
    {
        if (_window == null || _confirm == null) return;
        var size = WindowSize;
        float scale = Math.Min(1, Math.Min(Size.X / (size.X + 48), Size.Y / (size.Y + 104)));
        _window.Scale = Vector2.One * scale;
        _window.Size = size;
        // 九宫格边距使用原图像素，标题栏和圆角在各页等高。
        _frame.Size = size / _frame.Scale;
        _footerRule.Visible = _cards.Count > 0 && (_loadout || Appearance != Look.Orbit);
        _window.Position = ((Size - size * scale) / 2 - new Vector2(0, 38 * scale)).Round();
        static void Fit(Control control, Rect2 area)
        {
            control.Size = area.Size;
            control.Position = area.Position;
        }
        Fit(_close, new Rect2(size.X - 75, 13, 52, 43));
        Fit(_minimize, new Rect2(size.X - 139, 13, 54, 43));
        float tabWidth = Mathf.Min(166, size.X / 2 - 194);
        Fit(_claimPage, new Rect2(size.X / 2 - tabWidth - 2, 16, tabWidth, 52));
        Fit(_loadoutPage, new Rect2(size.X / 2 + 2, 16, tabWidth, 52));
        _claimPage.Visible = _loadoutPage.Visible = _session is { IsCompensation: false };
        Fit(_confirm, ConfirmBounds);
        for (int i = 0; i < _cards.Count; i++)
        {
            Fit(_choices[i], ChoiceBounds(i));
        }
        UpdateSelection();
    }
}
