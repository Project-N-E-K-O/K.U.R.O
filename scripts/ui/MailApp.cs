using Godot;
using Kuros.Managers;
using System;
using System.Linq;

namespace Kuros.UI;

public partial class MailApp : Control
{
    [Export] public DesktopAppFrame Frame { get; private set; } = null!;
    [Export] public PackedScene RowScene { get; private set; } = null!;
    [Export] public Texture2D UnreadIcon { get; private set; } = null!;
    [Export] public Texture2D ReadIcon { get; private set; } = null!;
    [Export] public StyleBox UnreadStyle { get; private set; } = null!;
    [Export] public StyleBox ReadStyle { get; private set; } = null!;

    private ScrollContainer _list = null!;
    private VBoxContainer _rows = null!;
    private ScrollContainer _reader = null!;
    private Button _back = null!;

    public override void _Ready()
    {
        _list = GetNode<ScrollContainer>("%List");
        _rows = GetNode<VBoxContainer>("%Rows");
        _reader = GetNode<ScrollContainer>("%Reader");
        _back = GetNode<Button>("%Back");
        _back.Pressed += () => ReturnToList();
    }

    internal bool ReturnToList()
    {
        if (!_reader.Visible) return false;
        ShowList(resetScroll: false);
        Frame.CloseButton.GrabFocus();
        return true;
    }

    internal void ShowList(bool resetScroll = true)
    {
        _reader.Hide();
        _back.Hide();
        GetNode<TextureRect>("%Image").Texture = null;
        _list.Show();
        if (resetScroll) _list.ScrollVertical = 0;
        RefreshList();
    }

    internal void RefreshList()
    {
        if (_reader.Visible) return;
        foreach (var row in _rows.GetChildren())
        {
            _rows.RemoveChild(row);
            row.QueueFree();
        }

        if (SaveManager.Instance is { CurrentGameData: { } profile } saves)
        {
            var letters = saves.ReadInbox().OrderBy(m => m.IsRead).ThenByDescending(m => m.ReceivedAt);
            bool? group = null;
            foreach (var mail in letters)
            {
                if (group != mail.IsRead)
                {
                    group = mail.IsRead;
                    AddHeading(mail.IsRead);
                }
                AddRow(profile, mail);
            }
        }
        GetNode<Label>("%Empty").Visible = _rows.GetChildCount() == 0;
    }

    private void AddHeading(bool read)
    {
        var bar = new PanelContainer { CustomMinimumSize = new Vector2(0, 58) };
        bar.AddThemeStyleboxOverride("panel", read ? ReadStyle : UnreadStyle);
        var line = new HBoxContainer();
        line.AddThemeConstantOverride("separation", 16);
        line.AddChild(new Control { CustomMinimumSize = new Vector2(16, 0) });
        line.AddChild(new TextureRect {
            Texture = read ? ReadIcon : UnreadIcon,
            CustomMinimumSize = new Vector2(38, 38),
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered
        });
        var label = new Label { Text = read ? "已读邮件" : "未读邮件", ThemeTypeVariation = "MenuHeading" };
        label.AddThemeFontSizeOverride("font_size", 26);
        line.AddChild(label);
        bar.AddChild(line);
        _rows.AddChild(bar);
    }

    private void AddRow(GameSaveData profile, InboxLetter letter)
    {
        var mail = letter.Content;
        var row = RowScene.Instantiate<Button>();
        var line = row.GetNode<Control>("Line");
        line.GetNode<TextureRect>("Portrait").Texture = mail.Sender.Portrait ?? (letter.IsRead ? ReadIcon : UnreadIcon);
        line.GetNode<Label>("Sender").Text = mail.Sender.DisplayName;
        var title = line.GetNode<Label>("Subject");
        title.Text = mail.Subject;
        var time = line.GetNode<Label>("Time");
        time.Text = Timestamp(letter);
        if (!letter.IsRead) title.ThemeTypeVariation = "MenuHeading";
        else title.AddThemeColorOverride("font_color", new Color("615a50"));
        time.AddThemeColorOverride("font_color", new Color(letter.IsRead ? "746858" : "344f70"));
        row.AccessibilityName = $"{mail.Sender.DisplayName}  {mail.Subject}  {time.Text}";
        row.Pressed += () => OpenLetter(profile, letter);
        _rows.AddChild(row);
    }

    private void OpenLetter(GameSaveData profile, InboxLetter letter)
    {
        var saves = SaveManager.Instance;
        if (saves?.CurrentGameData != profile) { RefreshList(); return; }
        var mail = letter.Content;
        _list.Hide();
        _back.Show();
        _reader.Show();
        _reader.ScrollVertical = 0;
        GetNode<Label>("%Subject").Text = mail.Subject;
        GetNode<TextureRect>("%Portrait").Texture = mail.Sender.Portrait ?? ReadIcon;
        GetNode<Label>("%Sender").Text = mail.Sender.DisplayName;
        var time = GetNode<Label>("%Time");
        time.Text = Timestamp(letter);
        GetNode<Label>("%Body").Text = mail.Body;
        var image = GetNode<TextureRect>("%Image");
        image.Texture = !string.IsNullOrWhiteSpace(mail.ImagePath) && ResourceLoader.Exists(mail.ImagePath, "Texture2D")
            ? ResourceLoader.Load(mail.ImagePath, "Texture2D") as Texture2D : null;
        GetNode<Control>("%Illustration").Visible = image.Texture != null;
        _back.GrabFocus();
        if (!letter.IsRead && !saves.MarkMailRead(profile, mail.MailId))
            time.Text += "   已读状态未保存";
    }

    private static string Timestamp(InboxLetter letter)
    {
        var local = letter.ReceivedAt.LocalDateTime;
        return (DateTime.Today - local.Date).Days switch
        {
            0 => $"今天 {local:HH:mm}",
            1 => $"昨天 {local:HH:mm}",
            _ => local.ToString("yyyy-MM-dd HH:mm")
        };
    }
}
