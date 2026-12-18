using Godot;
using Kuros.Core;
using Kuros.Core.Interactions;
using Kuros.Managers;
using Kuros.UI;
using Kuros.Scenes;
using System.Linq;
using Map = Godot.Collections.Dictionary;

namespace Kuros.Companions;

public partial class P2HomeInteraction : WorldActionInteractable
{
    [Export] public P2ProgressionRules? Rules { get; set; }
    [Export] public P2HomePanel? Panel { get; set; }
    [Export] public P2CompanionController? Companion { get; set; }
    [Export] public StringName StationGroup { get; set; } = "companion_home_anchor";
    [Export] public Control? Reminder { get; set; }
    [Export] public Marker2D? Speaker { get; set; }
    [Export] public bool AllowCommandsWhileStationed { get; set; } = true;
    [Export] public bool AllowSkillsWhileStationed { get; set; } = true;
    [Export] public bool ReturnAfterTask { get; set; } = true;
    [Export(PropertyHint.Range, "0,30,0.1,or_greater")] public float ReturnDelay { get; set; } = 2;
    private float _returnRemaining;
    private bool _away;
    private Marker2D? _station;
    internal bool InStationRoom => WorldInteractionFocus.Valid(_station);
    internal bool ReturningToStation => InStationRoom && !_away;
    internal bool AtStation => ReturningToStation && Companion is { IsStationed: true } actor &&
        actor.GlobalPosition.DistanceTo(_station!.GlobalPosition) <= actor.ArriveDistance;
    private GameSaveData? _data;
    private Map? _snapshot;
    private bool _declined;

    public override void _Ready()
    {
        base._Ready();
        if (IsInstanceValid(Companion)) Companion!.Home = this;
        if (Panel != null) Panel.ReminderDeclined += DeclineReminder;
    }

    internal void ConfigureReminder(P2DialogueController? dialogue)
    {
        if (Reminder == null) return;
        if ((dialogue?.HintAnchor ?? Speaker) is { } anchor)
            Reminder.Set("node_to_point_at", anchor);
        if (Reminder.HasMethod("configure_hint"))
            Reminder.Call("configure_hint", dialogue?.HintStyle ?? "", dialogue?.P2CharacterPath ?? "");
    }

    public override void _ExitTree()
    {
        if (IsInstanceValid(Companion) && Companion!.Home == this)
        {
            SetHintSuppression(false);
            Companion.Home = null;
        }
        if (IsInstanceValid(Panel)) Panel!.ReminderDeclined -= DeclineReminder;
        base._ExitTree();
    }

    internal Marker2D? StationFor(SamplePlayer player)
    {
        Marker2D? next = null;
        if (RoomScope2D.TryResolve(player, out var room) && room != null)
        {
            foreach (var node in GetTree().GetNodesInGroup(StationGroup))
                if (node is Marker2D marker && room.GetParent().IsAncestorOf(marker)
                    && WorldInteractionFocus.Valid(marker) && room.Contains(marker.GlobalPosition))
                {
                    next = marker;
                    break;
                }
        }
        if (_station != next)
        {
            _station = next;
            _away = false;
            _returnRemaining = 0;
            _declined = false;
            _data = null;
            _snapshot = null;
        }
        return next;
    }

    internal Vector2? IdleTarget(float delta, bool busy)
    {
        if (!InStationRoom) return null;
        if (busy)
        {
            _away = true;
            _returnRemaining = ReturnDelay;
            return null;
        }
        if (_away && !ReturnAfterTask) return null;
        if (_away && (_returnRemaining -= delta) > 0) return Companion?.GlobalPosition;
        _away = false;
        return _station!.GlobalPosition;
    }

    internal void Recalled()
    {
        _away = false;
        _returnRemaining = 0;
    }

    public override void _Process(double delta)
    {
        base._Process(delta);
        var saves = SaveManager.Instance;
        var data = WorldInteractionFocus.Valid(_station) && saves is { HasRunToFinish: false }
            ? saves.CurrentGameData : null;
        if (_data != data)
        {
            if (_data?.SlotIndex != data?.SlotIndex) _declined = false;
            _data = data;
            _snapshot = data != null && Rules != null ? Describe(P2Progress.Read(data), Rules) : null;
            if (_snapshot != null) _snapshot["reminder_id"] = System.Guid.NewGuid().ToString("N");
        }
        bool show = _snapshot != null && !_declined && AtStation && IsVisibleInTree();
        SetHintSuppression(show && WorldInteractionFocus.Valid(Reminder));
        if (Panel != null) Panel.CanDecline = show;
        if (Reminder != null) Reminder.Visible = show && CanShowReminder;
    }

    private void SetHintSuppression(bool suppress)
    {
        if (IsInstanceValid(Companion) && Companion!.Home == this &&
            Companion.Dialogue is { } dialogue && IsInstanceValid(dialogue))
            dialogue.SuppressHints(suppress);
    }

    private bool CanShowReminder => IsVisibleInTree() && Panel?.Visible != true &&
        Companion?.Dialogue?.IsShowingHint != true && !WorldInteractionFocus.Suspended(this);

    internal bool TryDeclineReminder(string id)
    {
        if (_declined || _snapshot == null || !WorldInteractionFocus.Valid(_station) ||
            _snapshot["reminder_id"].AsString() != id || _data != SaveManager.Instance?.CurrentGameData) return false;
        DeclineReminder();
        return true;
    }

    internal static Map? Describe(P2Progress progress, P2ProgressionRules rules)
    {
        var equipped = Enumerable.Range(0, progress.Slots).Select(progress.SkillAt).ToArray();
        int empty = equipped.Count(id => id == "");
        var available = new System.Collections.Generic.List<string>();
        var buy = new System.Collections.Generic.List<string>();
        var upgrade = new System.Collections.Generic.List<string>();
        foreach (var skill in rules.Skills)
        {
            if (skill == null || rules.Find(skill.SkillId) != skill) continue;
            if (progress.Unlocked.ContainsKey(skill.SkillId))
            {
                if (empty > 0 && !equipped.Contains(skill.SkillId)) available.Add(skill.SkillId);
                if (progress.CanBuy && skill.Branches.Any(b => b != null && skill.FindBranch(b.Id) == b
                    && !progress.Owns(skill.SkillId, b.Id) && b.Price >= 0 && progress.Balance >= b.Price)) upgrade.Add(skill.SkillId);
            }
            else if (progress.CanBuy && skill.UnlockPrice >= 0 && progress.Balance >= skill.UnlockPrice)
                buy.Add(skill.SkillId);
        }
        if (available.Count + buy.Count + upgrade.Count == 0) return null;
        return new Map { ["stars"] = progress.Balance, ["empty_slots"] = empty,
            ["unassigned"] = available.ToArray(), ["affordable_skills"] = buy.ToArray(),
            ["affordable_upgrades"] = upgrade.ToArray() };
    }

    public void DeclineReminder()
    {
        if (_snapshot == null) return;
        _declined = true;
        SetHintSuppression(false);
        Reminder?.Hide();
    }

    internal Map? ReminderSnapshot()
    {
        if (_snapshot == null || !WorldInteractionFocus.Valid(_station)) return null;
        var copy = _snapshot.Duplicate(true);
        copy["declined"] = _declined;
        copy["should_remind"] = !_declined && AtStation && CanShowReminder;
        return copy;
    }

    protected override string GetPrompt(GameActor actor) => "[{KEY}]";
    // 焦点选择先于 CanActivate，离站时也要让出附近物品的交互提示。
    public override bool IsInteractionAvailable(GameActor actor) =>
        WorldInteractionFocus.Valid(Companion) && Companion!.Home == this && Companion.Player == actor &&
        AtStation && Companion.Flight == null && Companion.Tasks is not { Active: true } &&
        base.IsInteractionAvailable(actor) && RoomScope2D.TryResolve(Companion.Player!, out var room) &&
        room != null && room.GetParent().IsAncestorOf(_station!) && room.Contains(_station!.GlobalPosition)
        && room.Contains(Companion.GlobalPosition);

    protected override bool CanActivate(GameActor actor) => Rules != null &&
        WorldInteractionFocus.Valid(Panel) && !Panel!.Visible &&
        !WorldInteractionFocus.Suspended(this) && SaveManager.Instance?.HasActiveRun != true;

    protected override void PerformAction(GameActor actor)
    {
        if (CanActivate(actor)) Panel!.Open(Rules!);
    }
}
