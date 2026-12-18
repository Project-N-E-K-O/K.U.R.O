using System;
using System.Linq;
using Godot;
using Kuros.Companions;
using Kuros.Managers;

namespace Kuros.UI;

public partial class P2HomePanel : CanvasLayer
{
    [Export] public Color Ink { get; set; } = new("202539");
    [Export] public Color Paper { get; set; } = new("fff9ed");
    [Export] public Color Highlight { get; set; } = new("77e6cd");
    [Export] public Color Price { get; set; } = new("ffce72");
    [Export] public int ListHeight { get; set; } = 444;
    [Export] public string PanelTitle { get; set; } = "Yui   /   同伴管理";
    private const string OpenGroup = "open_companion_management";
    private VBoxContainer _content = null!;
    private P2ProgressionRules _rules = null!;
    private GameSaveData? _data;
    internal event Action? ReminderDeclined;
    internal bool CanDecline { get; set; }
    private bool _ownsPause;
    internal event Action? SavedAndClosed;
    private bool _changed;
#if DEBUG
    internal bool TestMode { get; set; }
#else
    private bool TestMode => false;
#endif
    private int _slot;
    private ScrollContainer? _scroll;

    public override void _Ready()
    {
        _content = GetNode<VBoxContainer>("%Content");
        GetNode<PanelContainer>("%Card").AddThemeStyleboxOverride("panel", Surface(Paper, 24, 28, 4));
        Hide();
        SetProcessInput(false);
    }

    internal static bool IsOpenFor(Node node) => node.GetTree().GetNodesInGroup(OpenGroup)
        .Any(panel => panel.GetViewport() == node.GetViewport());

    internal void Open(P2ProgressionRules rules)
    {
        if (Visible || IsOpenFor(this) || PauseManager.Instance is not { } pauses || pauses.IsPaused) return;
        _rules = rules;
        _slot = 0;
        var saves = SaveManager.Instance;
        if (saves is { HasActiveRun: false, HasRunToFinish: true } && saves.AutosaveCurrentSlot())
            saves.ResetRunState();
        _data = saves?.CurrentGameData;
        _ownsPause = true;
        pauses.PushPause();
        AddToGroup(OpenGroup);
        Show();
        SetProcessInput(true);
        Render();
    }

    public override void _Input(InputEvent e)
    {
        if (!Visible || !e.IsActionPressed("ui_cancel")) return;
        GetViewport().SetInputAsHandled();
        Close();
    }

    public override void _ExitTree() => Close();

    internal void Close()
    {
        if (!_ownsPause) return;
        _ownsPause = false;
        Hide();
        SetProcessInput(false);
        RemoveFromGroup(OpenGroup);
        PauseManager.Instance?.PopPause();
        if (_changed && _data != null && _data == SaveManager.Instance?.CurrentGameData) SavedAndClosed?.Invoke();
        _changed = false;
        _data = null;
    }

    private void Save(Func<P2Progress, bool> edit)
    {
        if (!Visible || _data == null || SaveManager.Instance is not { } saves || saves.CurrentGameData != _data)
        {
            Close();
            return;
        }
        bool saved;
#if DEBUG
        if (TestMode)
        {
            saved = saves.DebugEditCompanion(_data, edit);
        }
        else
#endif
            saved = saves.EditCompanion(_data, edit);
        _changed |= saved;
        _data = saves.CurrentGameData;
        Render(saved ? "已保存" : "未保存，余额和装配保持不变");
    }

    private void Render(string message = "")
    {
        int scroll = _scroll?.ScrollVertical ?? 0;
        _scroll = null;
        foreach (Node child in _content.GetChildren())
        {
            _content.RemoveChild(child);
            child.QueueFree();
        }
        var heading = Row(_content);
        Text(heading, PanelTitle, 34, expand: true);
        var progress = _data == null ? null : P2Progress.Read(_data);
#if DEBUG
        if (TestMode) progress?.EnableTestPurchases();
#endif
        if (CanDecline) ActionButton(heading, "本次不再提醒", () => { ReminderDeclined?.Invoke(); Close(); });
        if (progress != null) Text(heading, $"{_rules.CurrencyName}   {progress.Balance}   ", 26);
        ActionButton(heading, "关闭", Close);
        if (progress == null || (!TestMode && SaveManager.Instance?.HasRunToFinish != false))
        {
            Text(_content, progress == null ? "请从存档进入住宅以管理技能。" : "出击尚未完成结算，请稍后再试。", 22);
            return;
        }

        var tabs = Row(_content);
        for (int i = 0; i < _rules.PresetNames.Length; i++)
        {
            int index = i;
            ActionButton(tabs, _rules.PresetNames[i], () => Save(p => p.Select(_rules, index)),
                i == progress.Selected ? Highlight : null, i == progress.Selected);
        }
        Text(tabs, TestMode ? "   调试装配 · 写入当前存档，关闭后生效" : "   选择槽位后装配技能，出击后本局固定。", 18, true);
        Text(tabs, $"永久装备槽奖励记录 {progress.PermanentSlots} / 3", 18);

        var slots = Row(_content);
        for (int i = 0; i < progress.Slots; i++)
        {
            string id = progress.SkillAt(i);
            int index = i;
            var label = id.Length == 0 ? "空槽" : _rules.Find(id)?.DisplayName ?? "技能不可用";
            ActionButton(slots, $"  {i+1:00}    {label}  ", () => { _slot = index; Render(); },
                i == _slot ? Highlight : null, i == _slot, true);
            if (id.Length != 0) ActionButton(slots, "卸下", () => Save(p => p.Equip(_rules,index,"")));
        }

        var bar = Row(_content);
        Text(bar, progress.CanBuy ? "技能库    /    分支单独购买，已购形态可免费切换。形态按方案保存。" : "完成首次出击后开放购买，放弃本局也算。", 20, true);
        if (message.Length > 0) Text(bar, message, 18);
        _scroll = new ScrollContainer { CustomMinimumSize = new(0, ListHeight),
            HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled };
        _content.AddChild(_scroll);
        var list = new VBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        list.AddThemeConstantOverride("separation", 8);
        _scroll.AddChild(list);
        foreach (var skill in _rules.Skills)
            if (skill != null && _rules.Find(skill.SkillId) == skill)
                RenderSkill(list, progress, skill);
        _scroll.SetDeferred(ScrollContainer.PropertyName.ScrollVertical, scroll);

        Text(_content, $"每击败一名精英获得 1 颗{_rules.CurrencyName}，出击结束时入账。三个技能槽始终开放。", 18);
    }

    private void RenderSkill(Control list, P2Progress progress, P2SupportSkillDefinition skill)
    {
        var panel = new PanelContainer { CustomMinimumSize = new(0,82) };
        panel.AddThemeStyleboxOverride("panel", Surface(Paper.Darkened(0.06f), 12, 10, 0));
        list.AddChild(panel);
        var row = Row(panel);
        var name = new VBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        row.AddChild(name);
        Text(name, skill.DisplayName, 23);
        var form = skill.FindBranch(progress.Form(skill.SkillId));
        var description = Text(name, form is { Description.Length: > 0 } ? form.Description : skill.Description, 17);
        description.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        string id = skill.SkillId;
        if (!progress.Unlocked.ContainsKey(id))
        {
            ActionButton(row, $"解锁   ·   {skill.UnlockPrice}", () => Save(p=>p.Unlock(_rules,id)), Price,
                !progress.CanBuy || skill.UnlockPrice < 0 || progress.Balance < skill.UnlockPrice);
            return;
        }
        var current = progress.Form(id);
        ActionButton(row, "基础", () => Save(p=>p.SwitchForm(_rules,id,"")),
            current == "" ? Highlight : null, current == "");
        foreach (var branch in skill.Branches)
        {
            if (branch == null || skill.FindBranch(branch.Id) != branch) continue;
            bool selected = current == branch.Id;
            bool owned = progress.Owns(id, branch.Id);
            int cost = owned ? 0 : branch.Price;
            string suffix = selected ? "  ✓" : cost == 0 ? "  ·  免费" : $"  ·  {cost}";
            ActionButton(row, branch.Title + suffix, () => Save(p=>owned ? p.SwitchForm(_rules,id,branch.Id) : p.BuyBranch(_rules,id,branch.Id)),
                selected ? Highlight : Price, selected || (!owned && !progress.CanBuy) || cost < 0 || progress.Balance < cost, tooltip: branch.Description);
        }
        bool equipped = Enumerable.Range(0,progress.Slots).Any(i=>progress.SkillAt(i) == id);
        ActionButton(row, equipped ? "已装配" : $"装入槽 {_slot+1}", () => Save(p=>p.Equip(_rules,_slot,id)),
            equipped ? Highlight : null, equipped);
    }

    private static HBoxContainer Row(Control parent)
    {
        var row = new HBoxContainer();
        row.AddThemeConstantOverride("separation", 12);
        parent.AddChild(row);
        return row;
    }

    private Label Text(Control parent, string value, int size, bool expand = false)
    {
        var label = new Label { Text = value };
        if (expand) label.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        label.AddThemeFontSizeOverride("font_size",size);
        label.AddThemeColorOverride("font_color",Ink);
        parent.AddChild(label);
        return label;
    }

    private StyleBoxFlat Surface(Color color, int radius, int padding, int border)
    {
        var box = new StyleBoxFlat { BgColor = color, BorderColor = Ink };
        box.SetBorderWidthAll(border);
        box.SetCornerRadiusAll(radius);
        box.SetContentMarginAll(padding);
        return box;
    }

    private void ActionButton(Control parent, string text, Action action, Color? color = null,
        bool disabled = false, bool expand = false, string tooltip = "")
    {
        var button = new Button { Text = text, TooltipText = tooltip, Disabled = disabled, CustomMinimumSize = new(104,48) };
        if (expand) button.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        var fill = color ?? Ink;
        var normal = Surface(fill, 11, 9, 2);
        button.AddThemeStyleboxOverride("normal", normal);
        button.AddThemeStyleboxOverride("disabled", normal);
        button.AddThemeStyleboxOverride("hover", Surface(fill.Lightened(0.15f), 11, 9, 2));
        button.AddThemeStyleboxOverride("pressed", Surface(fill.Darkened(0.13f), 11, 9, 2));
        button.AddThemeFontSizeOverride("font_size", 19);
        foreach (string state in new[] { "font_color", "font_hover_color", "font_pressed_color", "font_focus_color", "font_disabled_color" })
            button.AddThemeColorOverride(state, color == null ? Paper : Ink);
        if (disabled && color != Highlight) button.Modulate = new Color(1,1,1,0.48f);
        button.Pressed += action;
        parent.AddChild(button);
    }
}
