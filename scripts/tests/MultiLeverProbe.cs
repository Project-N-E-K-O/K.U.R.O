using Godot;
using Kuros.Companions;
using Kuros.Environments;
using Kuros.Systems.Puzzles;
using Kuros.Tests;
using System;
using System.Linq;
using System.Threading.Tasks;

public partial class MultiLeverProbe : Node2D
{
    internal Func<ChallengeTrial> CreateTrial { get; init; } = null!;
    private ChallengeTrial _trial = null!;
    private MultiLeverRoom Room => (MultiLeverRoom)_trial.Room;
    private SamplePlayer Player => _trial.Player;
    private P2CompanionController Companion => _trial.Companion;
    private int _checks;
    private void Check(bool ok, string message)
    {
        if (!ok) throw new InvalidOperationException(message);
        GD.Print("[MultiLever] PASS " + message);
        _checks++;
    }

    private async Task Frames(int count = 1)
    {
        for (int i = 0; i < count; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
    }

    private async Task Until(Func<bool> condition, int limit = 300)
    {
        for (int i = 0; i < limit && !condition(); i++) await Frames();
        if (!condition()) throw new TimeoutException(!IsInstanceValid(_trial) ? "Condition not met" :
            $"pos={Player.GlobalPosition}, paused={GetTree().Paused}, suspended={Kuros.Core.Interactions.WorldInteractionFocus.Suspended(Player)}, " +
            $"scale={Engine.TimeScale}, remaining={Room.LeftLever.Remaining}/{Room.RightLever.Remaining}, order={Companion.Tasks?.Stage}");
    }

    private string _sample = "policy";
    private int _starts, _opens, _drops;
    private CompanionChestTarget Target => Room.Chest.GetChildren().OfType<CompanionChestTarget>().Single();

    public override async void _Ready()
    {
        if (!ChallengeRoomPreview.Isolated("multi-lever")) { GD.PushError("Use RunMultiLeverChecks.ps1 to isolate test saves."); GetTree().Quit(1); return; }
        try
        {
            CheckDifficulty();
            await CheckPolicy();
            await CheckRoomInstances();
            await CheckPreview();
            if (DisplayServer.GetName() == "headless")
                await CheckAllLayouts();
            GC.Collect();
            GC.WaitForPendingFinalizers();
            await Frames(5);
            GD.Print($"[MultiLever] COMPLETE {_checks} checks");
            GetTree().Quit();
        }
        catch (Exception error)
        {
            GD.PushError($"[MultiLever] {_sample}: {error}");
            GetTree().Quit(1);
        }
    }

    private async Task CheckRoomInstances()
    {
        _sample = "instances";
        var scene = GD.Load<PackedScene>("res://scenes/newlevels/C_challenge_05.tscn");
        var first = scene.Instantiate<MultiLeverRoom>();
        var other = scene.Instantiate<MultiLeverRoom>();
        first.Name = "EastHall";
        first.ReplayIds = ["A", "B"];
        first.Position = new(7200, 450);
        first.Rotation = .12f;
        other.Name = "WestHall";
        other.ReplayIds = ["C"];
        other.Position = new(-6800, -1920);
        AddChild(first);
        AddChild(other);
        await Frames(3);
        Check(first.Profile == other.Profile && first.ExtraLever.Visible && !other.ExtraLever.Visible
            && !first.ExtraLever2.Visible && other.ExtraLever2.Visible
            && first.LeftLever.ReturnSeconds < other.LeftLever.ReturnSeconds
            && first.Access.CompanionWindow != null && other.Access.CompanionWindow != null,
            "renamed, rotated rooms share configuration without sharing state");
        // 公文包掉落可以在重开时还没展开。整房清理不能往正在卸载的父节点追加效果。
        var effect = new Kuros.Effects.BriefcaseOpenEffect { DelaySeconds = 2 };
        var marker = new Node2D();
        using var effectScene = new PackedScene();
        effectScene.Pack(marker);
        marker.Free();
        effect.EffectScene = effectScene;
        first.AddChild(effect);
        int added = 0;
        first.ChildEnteredTree += _ => added++;
        first.QueueFree();
        await Frames(3);
        Check(added == 0 && !IsInstanceValid(effect) && other.Access.CompanionWindow != null,
            "unloading one room cancels pending drops and preserves its neighbour");
        other.QueueFree();
        await Frames(3);
    }

    private async Task CheckAllLayouts()
    {
        foreach (string ids in new[] { "", "A", "B", "C", "AB", "AC", "BC" })
        {
            await Start(ids, "cooperation");
            await Cooperate();
            await Start(ids, "retry");
            await RetrySolo();
            await Start(ids, "delegation");
            await Delegate();
        }
    }

    private async Task CheckPreview()
    {
        _sample = "preview";
        var preview = ChallengeRoomPreview.Create(ChallengeRoomPreview.Kind.MultiLever);
        AddChild(preview);
        _trial = preview.Trial;
        await Frames(12);
        Check(preview.Selector.ItemCount == 8 && Room.Selection.Tier == PuzzleTier.Simple
            && !Room.ExtraLever.Visible && !Room.ExtraLever2.Visible, "F6 starts with the two-lever puzzle");
        void Save(string name)
        {
            if (DisplayServer.GetName() == "headless") return;
            RenderingServer.ForceDraw(false);
            using var frame = GetViewport().GetTexture().GetImage();
            Check(frame.SavePng("res://.godot/multi-lever-check/" + name + ".png") == Error.Ok, "saved " + name);
        }
        Save("entry");
        var lever = Room.LeftLever;
        var handle = lever.CompanionHandle!;
        var rest = handle.Point;
        var tasks = Companion.Tasks!;
        Check(tasks.TryCommand(handle.Kind, target: handle), "Yui accepts the left lever");
        var order = tasks.TaskId;
        await Until(() => lever.Cycle > 0, 420);
        for (int i = 0; i < 12; i++)
        {
            if (handle.Holder != Companion || tasks.TaskId != order || lever.Fraction != 1
                || Companion.GlobalPosition.DistanceTo(handle.Point) > 0.1f)
                throw new InvalidOperationException($"hold frame {i}: Yui={Companion.GlobalPosition}, knob={handle.Point}, stage={tasks.Stage}");
            await Frames();
        }
        Check(rest.DistanceTo(handle.Point) > handle.Reach && lever.Cycle == 1,
            "same hold follows the full knob swing from the activation frame");
        Save("knob-hold");
        tasks.Cancel();
        await Frames(5);
        Check(handle.Holder == null && lever.Fraction < 1 && handle.Point.DistanceTo(rest) > 0,
            "cancel releases the knob during rebound");
        var previous = _trial;
        preview.Selector.Select((int)ChallengeRoomPreview.Layout.AC);
        preview.Selector.EmitSignal(OptionButton.SignalName.ItemSelected, preview.Selector.Selected);
        await Frames(6);
        _trial = preview.Trial;
        Check(!IsInstanceValid(previous) && Room.ExtraLever.Visible && Room.ExtraLever2.Visible
            && Room.Access.Levers.Count == 4, "F6 switching to A+C replaces the entire trial with four levers");
        await PressAt(Room.LeftLever, Vector2.Down * 100);
        await PressAt(Room.ExtraLever2, Vector2.Down * 100);
        // 离开南杆的交互区，确认两根杆各自倒计时，截图中保留完整机关和连线。
        Player.GlobalPosition = Room.ExtraLever2.GlobalPosition + (Room.LeftLever.GlobalPosition - Room.Chest.GlobalPosition) * .5f;
        await Frames(84);
        Check(Room.Access.OpenCount == 2 && !Room.Access.WindowOpen && !Room.ExtraLever2.CanInteract(Player)
            && preview.Status.Text.Contains("2 / 4") && preview.Details.Text.Length == 0,
            "A+C displays two of four timers without opening the chest or showing a combat prompt");
        CheckNoEncounter();
        Save("four-levers");
        previous = _trial;
        preview.Cracking.ButtonPressed = true;
        await Frames(8);
        _trial = preview.Trial;
        Check(!IsInstanceValid(previous) && Room.Access.OpenCount == 0 && Companion.Tasks!.TryCommand(Target.Kind, target: Target),
            "toggling cracking resets the timers and authorizes delegated orders");
        preview.Restart.EmitSignal(BaseButton.SignalName.Pressed);
        await Frames(6);
        Check(!IsInstanceValid(_trial) && !preview.Trial.Companion.Tasks!.Active
            && preview.Trial.Room is MultiLeverRoom { Selection.ExtraLever: true, Selection.ExtraLever2: true, Access.Levers.Count: 4 },
            "restarting releases active tasks without changing the preset");
        preview.QueueFree();
        await Frames(6);
    }

    private async Task Start(string ids, string path)
    {
        _sample = $"{(ids.Length == 0 ? "base" : ids)}/{path}";
        Kuros.Managers.BuildSelectionManager.Instance?.ResetForNewRun();
        _trial = CreateTrial();
        Room.Chest.RandomSeed = 123;
        Room.ReplayIds = ids.Select(c => c.ToString()).ToArray();
        foreach (var dialogue in Companion.GetChildren().OfType<P2DialogueController>()) dialogue.EnableHints = false;
        _starts = _opens = _drops = 0;
        Room.Chest.OpeningStarted += _ => _starts++;
        Room.Chest.Opened += () => _opens++;
        Room.Chest.DropSpawned += _ => _drops++;
        AddChild(_trial);
        await Frames(8);
        bool north = ids.Contains('A'), south = ids.Contains('C');
        bool Matches(ReboundLever lever, LeverLink2D link, bool active) =>
            Room.Access.Levers.Contains(lever) == active && lever.IsEnabled == active && lever.Visible == active
            && lever.CompanionHandle!.Enabled == active && lever.CanProcess() == active
            && link.Visible == active && link.CanProcess() == active && link.Lever == lever && link.Chest == Room.Chest;
        Check(Room.Selection.Ids.SequenceEqual(Room.ReplayIds) && Room.Selection.ExtraLever == north && Room.Selection.ExtraLever2 == south
            && Room.Access.Levers.Count == 2 + (north ? 1 : 0) + (south ? 1 : 0)
            && Room.Access.Levers.Contains(Room.LeftLever) && Room.Access.Levers.Contains(Room.RightLever)
            && Room.Access.Levers.All(l => l.ReturnSeconds == Room.Selection.LeverSeconds && l.IsEnabled)
            && Matches(Room.ExtraLever, Room.ExtraLink, north) && Matches(Room.ExtraLever2, Room.ExtraLink2, south)
            && !Room.Chest.TryUnlockAndOpen(Player) && !Room.Chest.IsUnlocked && Companion.Player == Player,
            _sample + " starts with its own layout, locked chest and real player");
        CheckNoEncounter();
    }

    private async Task PressAt(ReboundLever lever, Vector2 offset)
    {
        Player.GlobalPosition = lever.GlobalPosition + offset;
        await Frames(4);
        if (!lever.CanInteract(Player)) throw new InvalidOperationException("Out of reach: " + lever.Name);
        lever.Interact(Player);
    }

    private async Task Finish(bool returnAfterOpening = false)
    {
        await Until(() => Room.Chest.IsOpened);
        Check(_opens == 1 && _starts == 1 && _drops > 0
            && Room.Access.Levers.All(l => !l.IsEnabled && !l.CompanionHandle!.Enabled && l.CompanionHandle.Holder == null),
            _sample + " paid once and retired all active levers");
        int paid = _drops;
        if (returnAfterOpening) await LeaveAndReturn();
        Check(!Room.Chest.TryUnlockAndOpen(Player) && _drops == paid && _opens == 1 && _starts == 1,
            _sample + " cannot repeat payout");
        _trial.QueueFree();
        await Frames(6);
    }

    private async Task Cooperate()
    {
        var tasks = Companion.Tasks!;
        var held = Room.Selection.ExtraLever2 ? Room.ExtraLever2 : Room.LeftLever;
        var handle = held.CompanionHandle!;
        Check(!tasks.TryCommand(Target.Kind, target: Target) && tasks.TryCommand(handle.Kind, target: handle),
            "no skill is needed to hold, opening requires cracking");
        await Until(() => held.Held, 420);
        if (Room.Selection.ExtraLever2)
        {
            await DashRoute(southHeld: true);
            await Finish(true);
            return;
        }
        bool extra = Room.Selection.ExtraLever;
        await PressAt(Room.RightLever, new(-225, extra ? -110 : 110));
        try
        {
            Input.ActionPress("move_left");
            if (extra)
            {
                Input.ActionPress("move_forward");
                await Until(() => Player.GlobalPosition.Y <= Room.ExtraLever.GlobalPosition.Y + 165);
                Input.ActionRelease("move_forward");
                await Until(() => Room.ExtraLever.CanInteract(Player));
                Input.ActionRelease("move_left");
                Room.ExtraLever.Interact(Player);
                Input.ActionPress("move_back");
            }
            await Until(() => Room.Chest.IsInteractionAvailable(Player), 190);
        }
        finally
        {
            foreach (var action in new[] { "move_forward", "move_left", "move_back" })
                Input.ActionRelease(action);
        }
        await Frames(3);
        Check(Room.Chest.CanInteract(Player) && Room.Access.WindowOpen && Room.LeftLever.Fraction == 1
            && Room.Access.UrgentLever == Room.RightLever && !Room.Chest.IsUnlocked,
            $"{_sample} Yui holds, player walks with {Room.RightLever.Remaining:F2}s left");
        Input.ActionPress(Room.Chest.ActionName);
        await Frames(3);
        Input.ActionRelease(Room.Chest.ActionName);
        await Finish(true);
    }

    private async Task Delegate()
    {
        var tasks = Companion.Tasks!;
        Check(_trial.EquipCracking() && tasks.TryCommand(Target.Kind, target: Target), "cracking accepts advance order");
        await Until(() => tasks.Stage == P2TaskStage.Waiting);
        await PressAt(Room.LeftLever, Vector2.Down * 100);
        if (Room.Selection.ExtraLever2) await PressAt(Room.ExtraLever2, Vector2.Down * 100);
        if (Room.Selection.ExtraLever) await PressAt(Room.RightLever, Vector2.Down * 100);
        Check(Room.Access.OpenCount == Room.Access.Levers.Count - 1 && !Room.Access.WindowOpen
            && !Room.Chest.IsUnlocked && _starts == 0 && tasks.Active, "a partial set keeps the companion waiting");
        await PressAt(Room.Selection.ExtraLever ? Room.ExtraLever : Room.RightLever, Vector2.Down * 100);
        await Until(() => _starts == 1);
        Check(!Room.Chest.IsInteractionAvailable(Player), "Yui accepted the opening far from the player");
        await Finish();
    }

    private async Task RetrySolo()
    {
        await LeaveAndReturn();
        Check(!Room.Chest.IsUnlocked && _drops == 0, "leaving and returning grants no treasure");
        var left = Room.LeftLever;
        await PressAt(left, Vector2.Down * 100);
        if (Room.Selection.ExtraLever) await PressAt(Room.ExtraLever, Vector2.Down * 100);
        if (Room.Selection.ExtraLever2) await PressAt(Room.RightLever, Vector2.Down * 100);
        Check(Room.Access.OpenCount == Room.Access.Levers.Count - 1 && !Room.Access.WindowOpen
            && !Room.Chest.TryUnlockAndOpen(Player), "all but the last lever cannot open the chest");
        await PressAt(Room.Selection.ExtraLever2 ? Room.ExtraLever2 : Room.RightLever, Vector2.Down * 100);
        Check(Room.Access.WindowOpen && Room.Access.Cycle == 1, "first full window");
        await Until(() => Room.Access.OpenCount == 0, 380);
        Check(!Room.Chest.TryUnlockAndOpen(Player) && _drops == 0, "expired attempt stays locked");
        await DashRoute();
        await Finish();
    }

    // 只在起点摆放玩家。由正式跑步、冲刺、碰撞和交互范围决定后续路线是否可行。
    private async Task DashRoute(bool southHeld = false)
    {
        bool extra = Room.Selection.ExtraLever;
        bool visitSouth = Room.Selection.ExtraLever2 && !southHeld;
        var chest = Room.Chest;
        var left = Room.LeftLever;
        Player.GlobalPosition = left.GlobalPosition + new Vector2(225, extra ? -80 : 110);
        await Frames(4);
        async Task Tap(string action)
        {
            Input.ActionPress(action);
            await Frames(2);
            Input.ActionRelease(action);
        }
        await Tap(left.ActionName);
        try
        {
            Input.ActionPress("run");
            Input.ActionPress("move_right");
            if (extra)
            {
                Input.ActionPress("move_forward");
                await Until(() => Player.GlobalPosition.Y <= Room.ExtraLever.GlobalPosition.Y + 200, 90);
                Input.ActionRelease("move_forward");
            }
            await Frames(3);
            await Tap("dash");
            if (extra)
            {
                await Until(() => Room.ExtraLever.CanInteract(Player), 100);
                await Tap(Room.ExtraLever.ActionName);
                await Until(() => Player.GlobalPosition.X >= chest.GlobalPosition.X + 400, 75);
                Input.ActionPress("move_back");
                await Until(() => Player.GlobalPosition.Y >= chest.GlobalPosition.Y + 100, 85);
                Input.ActionRelease("move_back");
            }
            await Until(() => Room.RightLever.CanInteract(Player), 200);
            await Tap(Room.RightLever.ActionName);
            Input.ActionRelease("move_right");
            Input.ActionPress("move_left");
            if (visitSouth)
            {
                Input.ActionPress("move_back");
                await Until(() => Player.GlobalPosition.Y >= Room.ExtraLever2.GlobalPosition.Y - 200, 90);
                Input.ActionRelease("move_back");
            }
            await Frames(3);
            await Tap("dash");
            if (visitSouth)
            {
                await Until(() => Room.ExtraLever2.CanInteract(Player), 100);
                await Tap(Room.ExtraLever2.ActionName);
                Input.ActionRelease("move_left");
                Input.ActionPress("move_forward");
            }
            await Until(() => chest.IsInteractionAvailable(Player), 115);
            Input.ActionRelease(visitSouth ? "move_forward" : "move_left");
            await Frames(2);
            bool correctTask = southHeld
                ? Companion.Tasks!.Active && Room.ExtraLever2.CompanionHandle!.Holder == Companion && Room.ExtraLever2.Fraction == 1
                : !Companion.Tasks!.Active;
            Check(Player.LastDashFrameMs > 0 && correctTask && Room.Access.Cycle == (southHeld ? 1 : 2)
                && Room.Access.WindowOpen && Room.Access.UrgentLever == left && chest.CanInteract(Player),
                $"{_sample} dash reaches the chest with {left.Remaining:F2}s left");
            await Tap(chest.ActionName);
        }
        finally
        {
            foreach (var action in new[] { "run", "dash", "move_forward", "move_back", "move_left", "move_right" })
                Input.ActionRelease(action);
        }
    }
}
