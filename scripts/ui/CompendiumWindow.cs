using Godot;
using Kuros.Managers;
using Kuros.Scenes;

namespace Kuros.UI;

/// <summary>电脑图鉴。各页独立保存选择和滚动位置，条目尚未接入收集进度。</summary>
public partial class CompendiumWindow : Control
{
    [Signal] public delegate void CompendiumClosedEventHandler();

    [Export] public DesktopAppFrame Frame { get; private set; } = null!;
    [Export] public TabContainer Tabs { get; private set; } = null!;
    [Export] public Button EntryTemplate { get; private set; } = null!;
    public Button CloseButton => Frame.CloseButton;

    [ExportGroup("怪物")]
    [Export] public GridContainer MonsterGrid { get; private set; } = null!;
    [Export] public Label MonsterName { get; private set; } = null!;
    [Export] public TextureRect MonsterImage { get; private set; } = null!;
    [Export] public RichTextLabel MonsterDescription { get; private set; } = null!;
    [Export] public Label MonsterHpValue { get; private set; } = null!;
    [Export] public Label MonsterDefenseValue { get; private set; } = null!;
    [Export] public Label MonsterSpeedValue { get; private set; } = null!;
    [Export] public Label MonsterAttackValue { get; private set; } = null!;
    [Export] public Label MonsterRangeValue { get; private set; } = null!;
    [Export] public RichTextLabel MonsterSkillDescription { get; private set; } = null!;

    [ExportGroup("NPC")]
    [Export] public GridContainer NpcGrid { get; private set; } = null!;
    [Export] public Label NpcName { get; private set; } = null!;
    [Export] public TextureRect NpcImage { get; private set; } = null!;
    [Export] public Label NpcHeartIcon { get; private set; } = null!;
    [Export] public RichTextLabel NpcDescriptionText { get; private set; } = null!;
    [Export] public Label NpcAffectionValue { get; private set; } = null!;
    [Export] public RichTextLabel NpcQuestDescription { get; private set; } = null!;

    [ExportGroup("武器")]
    [Export] public GridContainer WeaponGrid { get; private set; } = null!;
    [Export] public Label WeaponName { get; private set; } = null!;
    [Export] public TextureRect WeaponImage { get; private set; } = null!;
    [Export] public RichTextLabel WeaponDescriptionText { get; private set; } = null!;
    [Export] public Label WeaponAttackValue { get; private set; } = null!;
    [Export] public Label WeaponElementValue { get; private set; } = null!;
    [Export] public Label WeaponWeightValue { get; private set; } = null!;
    [Export] public Label WeaponRarityValue { get; private set; } = null!;
    [Export] public Label WeaponSpecialValue { get; private set; } = null!;
    [Export] public RichTextLabel WeaponEffectDescription { get; private set; } = null!;

    public override void _Ready()
    {
        Hide();
        CloseButton.Pressed += HideWindow;
        Frame.FooterClose.Pressed += HideWindow;
        PopulatePage(0, "怪物", MonsterGrid, MonsterName, MonsterDescription);
        PopulatePage(1, "NPC", NpcGrid, NpcName, NpcDescriptionText);
        PopulatePage(2, "武器", WeaponGrid, WeaponName, WeaponDescriptionText);
    }

    private void PopulatePage(int index, string category, GridContainer grid, Label title, RichTextLabel description)
    {
        Tabs.SetTabTitle(index, category);
        var group = new ButtonGroup();
        for (int number = 1; number <= 16; number++)
        {
            string entryName = $"{category} {number:00}　·　待收录";
            var button = (Button)EntryTemplate.Duplicate();
            button.Name = $"Entry{number:00}";
            button.Text = $"{number:00}";
            button.AccessibilityName = entryName;
            button.ButtonGroup = group;
            button.Pressed += () =>
            {
                title.Text = entryName;
                description.Text = "该条目的资料尚未收录。";
            };
            grid.AddChild(button);
            button.Show();
        }
    }

    public void ShowWindow()
    {
        ProcessMode = ProcessModeEnum.Always;
        Show();
    }

    public void HideWindow()
    {
        if (!Visible) return;
        Hide();
        ProcessMode = ProcessModeEnum.Inherit;
        EmitSignal(SignalName.CompendiumClosed);
    }

    public override void _Input(InputEvent @event)
    {
        if (!IsVisibleInTree() || (!@event.IsActionPressed("ui_cancel") && !DesktopMenu.IsEscapePressed(@event))) return;
        if (UIManager.Instance?.GetUI<ItemObtainedPopup>("ItemObtainedPopup")?.Visible == true) return;

        GetViewport().SetInputAsHandled();
        HideWindow();
    }
}

