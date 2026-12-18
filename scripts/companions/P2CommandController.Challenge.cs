using Godot;
using Kuros.Core;
using Kuros.Core.Interactions;
using Kuros.Environments;
using Kuros.Managers;
using Kuros.Scenes;
using Kuros.Systems.Challenges;

namespace Kuros.Companions;

public partial class P2CommandController
{
    [ExportGroup("Challenge")]
    [Export] public Control? ChallengeBubble { get; set; }
    [Export] public Node2D? ChallengeSpeaker { get; set; }
    [Export] public string CancelAction { get; set; } = InputActions.CompanionCancel;
    [Export] public string RefreshQuestion { get; set; } = "确认要我修改指令吗？";
    [Export] public string StartQuestion { get; set; } = "挑战已刷新，要开始吗？";
    private CompanionChestTarget? _box;
    private long _boxOrder;
    private ChallengeRun? _expected;
    private RoomScope2D? _boxRoom;
    private GameActor? _reader;
    private bool _remoteStart, _armed, _configured;
    private string _shown = "";
    internal bool IsConfirming(GameActor player) => _reader==player;

    private void PrepareChallengeBubble()
    {
        ProcessPriority = -10;
        if (ChallengeBubble == null) return;
        Callable.From(() => {
            if (!WorldInteractionFocus.Valid(this) || !WorldInteractionFocus.Valid(ChallengeBubble)
                || !ChallengeBubble.HasMethod("configure_hint") || !ChallengeBubble.HasMethod("set_message")) return;
            var dialogue = Companion.Dialogue;
            ChallengeBubble.Set("node_to_point_at", ChallengeSpeaker ?? dialogue?.HintAnchor ?? Companion);
            ChallengeBubble.Call("configure_hint",dialogue?.HintStyle ?? "",dialogue?.P2CharacterPath ?? "");
            _configured = true;
        }).CallDeferred();
    }

    private bool InsideRoom(CompanionChestTarget box, RoomScope2D? room) =>
        WorldInteractionFocus.Valid(box) && box.GetViewport()==GetViewport() && box.GetWorld2D()==Companion.GetWorld2D()
        && box.IsVisibleInTree() && box.CanProcess() && WorldInteractionFocus.Valid(box.Chest)
        && (room == null || WorldInteractionFocus.Valid(room) && room.Contains(box.Point) && room.Contains(box.Chest.GlobalPosition));

    private bool CanRefresh(CompanionChestTarget box) =>
        _configured && WorldInteractionFocus.Valid(ChallengeBubble) && box.CanAccess(Companion)
        && _tasks.Cracking is { AllowChallengeRefresh:true } && !box.Chest.IsUnlocked
        && box.Chest.AccessPolicy is ChallengeChestAccess { CanRefresh:true };

    private bool SendToChest(CompanionChestTarget box)
    {
        if (!InsideRoom(box,_room) || box.Chest.AccessPolicy is not ChallengeChestAccess { Challenge.Run:{ } run }
            || !_tasks.TryCommand(P2TaskKind.HoldPosition,box.Point)) return false;
        _box = box;
        _boxOrder = _tasks.TaskId;
        _expected = run;
        _boxRoom = _room;
        return true;
    }

    private void EndChallengePrompt()
    {
        bool releaseOrder = _box != null && IsInstanceValid(_tasks) && _tasks.Active && _tasks.TaskId == _boxOrder;
        if (_reader != null) WorldInteractionFocus.Release(_reader,this);
        _reader = null;
        _box = null;
        _expected = null;
        _boxRoom = null;
        _remoteStart = _armed = false;
        HideBubble();
        if (releaseOrder) _tasks.Cancel();
    }

    private void HideBubble()
    {
        if (_shown.Length == 0) return;
        _shown = "";
        if (IsInstanceValid(ChallengeBubble)) ChallengeBubble!.Hide();
        if (IsInstanceValid(Companion) && IsInstanceValid(Companion.Dialogue)) Companion.Dialogue!.CommandPrompt = false;
    }

    private void ShowBubble(string message)
    {
        if (_shown == message) return;
        _shown = message;
        if (Companion.Dialogue is { } dialogue)
        {
            dialogue.CommandPrompt = true;
            dialogue.CancelActiveHint();
        }
        ChallengeBubble!.Call("set_message",message);
        ChallengeBubble.Show();
    }

    private static string Binding(string action)
    {
        if (GameSettingsManager.Instance is { } settings) return settings.GetActionKeyDisplayName(action);
        return InputMap.ActionGetEvents(action) is { Count: >0 } events ? events[0].AsText() : "?";
    }

    private void UpdateChallengePrompt(RoomScope2D? room)
    {
        if (!_configured || !WorldInteractionFocus.Valid(ChallengeBubble)) { EndChallengePrompt(); return; }
        var player = Companion.Player!;
        if (_box == null)
        {
            ChallengeChestAccess? nearest = null;
            float distance = float.PositiveInfinity;
            foreach (var node in GetTree().GetNodesInGroup(CompanionInteractable2D.Group))
            {
                if (node is not CompanionChestTarget candidate || !InsideRoom(candidate,room)
                    || candidate.Chest is not { IsEnabled:true, IsUnlocked:false, IsOpened:false,
                        AccessPolicy:ChallengeChestAccess { HasPreview:true, Challenge.Run:not null } preview }
                    || !candidate.Chest.ContainsInteractionPoint(Companion.GlobalPosition)) continue;
                float d = candidate.Point.DistanceSquaredTo(Companion.GlobalPosition);
                if (d < distance) { distance = d; nearest = preview; }
            }
            if (nearest == null || WorldInteractionFocus.Resolve(player) != null) { HideBubble(); return; }
            var data = nearest.DescribePreview(player);
            ShowBubble(data.Title+"\n"+data.Description);
            return;
        }

        var box = _box;
        if (room != _boxRoom || !InsideRoom(box,room) || !box.CanAccess(Companion)
            || _tasks.Cracking is not { AllowChallengeRefresh:true } || box.Chest.IsUnlocked
            || !_tasks.Active || _tasks.TaskId != _boxOrder || _reader != null && _reader != player
            || box.Chest.AccessPolicy is not ChallengeChestAccess { Challenge:{ CanStart:true } controller } access
            || controller.Run != _expected || (!_remoteStart && !access.CanRefresh))
        { EndChallengePrompt(); return; }
        if (_tasks.Stage != P2TaskStage.Holding) { HideBubble(); return; }
        if (!box.Chest.ContainsInteractionPoint(Companion.GlobalPosition)) { EndChallengePrompt(); return; }
        if (_reader == null)
        {
            if (!WorldInteractionFocus.Reserve(player,this)) { EndChallengePrompt(); return; }
            _reader = player;
        }
        var action = box.Chest.ActionName;
        var info = access.DescribePreview(player);
        string question = _remoteStart ? StartQuestion : RefreshQuestion;
        if (_remoteStart && !info.CanConfirm) question = info.Reason;
        ShowBubble($"{info.Title}\n{info.Description}\n{question}\n{Binding(action)}  确认     {Binding(CancelAction)}  取消");
        if (!_armed)
        {
            _armed = !Input.IsActionPressed(action) && !Input.IsActionPressed(CancelAction);
            return;
        }
        if (_pending || Input.IsActionJustPressed(ActionName)) return;
        if (Input.IsActionJustPressed(CancelAction))
        {
            WorldInteractionFocus.Consume(CancelAction);
            EndChallengePrompt();
            return;
        }
        if (!Input.IsActionJustPressed(action) || WorldInteractionFocus.IsConsumed(action)) return;
        WorldInteractionFocus.Consume(action);
        _armed = false;
        if (_remoteStart)
        {
            if (info.CanConfirm && controller.StartChallenge(player)) EndChallengePrompt();
            return;
        }
        if (!access.TryRefresh(_expected!)) { EndChallengePrompt(); Speak("order_failed"); return; }
        _expected = controller.Run;
        _remoteStart = true;
        HideBubble();
    }
}
