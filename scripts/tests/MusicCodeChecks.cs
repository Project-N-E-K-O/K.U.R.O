using Godot;
using Kuros.Companions;
using Kuros.Core.Interactions;
using Kuros.Environments;
using Kuros.Managers;
using Kuros.UI;
using System.Linq;
using System.Threading.Tasks;

public partial class PitChallengeProbe
{
    private async Task CheckMusicCode(bool codeLockOnly = false)
    {
        MusicCodeRoom Room() => (MusicCodeRoom)Trial.Room;
        (int, int)[] Layout() => Room().Stages.Select(s => (s.Number, s.InstrumentCount)).ToArray();
        async Task ShowPanel(string expected = "0000")
        {
            await Run("move_back", () => Trial.Chest.CanInteract(Player));
            await Frames(24);
            Check(Room().EnteringCode && Room().Access.Panel is { IsOpen: true, Rejected: false } shown && shown.Entry == expected
                && !GetTree().Paused && PauseManager.Instance.PauseCount == 0
                && !WorldInteractionFocus.Reserved(Player) && !Trial.Chest.TryUnlockAndOpen(Player),
                "approaching automatically shows the dials without pausing or reserving the player");
        }
        async Task Pointer(Vector2 point, MouseButton button = MouseButton.Left)
        {
            foreach (bool pressed in new[] { true, false })
                GetViewport().PushInput(new InputEventMouseButton
                    { Position = point, GlobalPosition = point, ButtonIndex = button, Pressed = pressed }, true);
            await Frames(2);
        }

        var first = Layout();
        Check(Room().EffectiveSeed == 18778 && first.SequenceEqual(new[] { (3, 5), (1, 6), (2, 3), (4, 8) })
            && Room().Matches([6, 3, 5, 8]), "music seed reproduces the four stages and 6358 from the design");
        var handle = Trial.Chest.GetChildren().OfType<CompanionChestTarget>().Single();
        Check(Room().Footprint == new Vector2I(1, 2) && Room().StageCount == 4
            && Room().Stages.Select(s => s.Number).Order().SequenceEqual(new[] { 1, 2, 3, 4 })
            && Room().Stages.All(s => s.InstrumentCount is >= 0 and <= 9)
            && !Trial.Chest.AllowCompanionOpen && handle.Window == null && !handle.CanUse(Trial.Companion),
            "music stages have unique numbers and no companion bypass");
        void CheckProps()
        {
            Check(Room().Stages.Select(s => s.GlobalPosition).Distinct().Count() == 4,
                "four podiums occupy distinct locations");
            foreach (var stage in Room().Stages)
            {
                var children = stage.GetChildren();
                Check(children.Count(n => n.SceneFilePath == "res://scenes/environments/podiumB.tscn") == 1,
                    "each stage uses the existing podium scene");
                var props = children.OfType<StaticBody2D>().ToArray();
                Check(stage.NumberVisual is { ZAsRelative: false, ZIndex: > 2 } sign && sign.IsVisibleInTree()
                    && stage.IsAncestorOf(sign) && sign.DisplayedNumber == stage.Number,
                    "the stage number has its own drawing layer above the piano");
                int pianos = props.Count(body => body.SceneFilePath == "res://scenes/environments/InstrumentA.tscn");
                Check(pianos <= 1, $"stage {stage.Number} allows at most one piano (found {pianos})");
                Check(props.Length == stage.InstrumentCount && props.All(body =>
                    body.GetChildren().OfType<Sprite2D>().Any(s => s.IsVisibleInTree() && !s.ZAsRelative
                        && s.ZIndex == 2 && s.Texture?.ResourcePath.Contains("/Instrument") == true)
                    && body.GetWorld2D().DirectSpaceState.IntersectPoint(new PhysicsPointQueryParameters2D
                        { Position = body.GlobalPosition }).Any(hit => hit["collider"].AsGodotObject() == body)),
                    "each counted instrument has a visible sprite and a working base collision");
            }
        }
        if (!codeLockOnly) CheckProps();
        var marker = Room().Stages[0].NumberVisual;
        var other = Room().Stages[1].NumberVisual;
        var otherSize = other.ProjectedSize;
        var position = marker.Position;
        var sample = marker.PreviewNumber;
        var perspective = marker.Perspective;
        marker.PreviewNumber = 4;
        marker.Position += new Vector2(47, -30);
        marker.Perspective = 0;
        Check(marker.ProjectedSize.IsEqualApprox(Vector2.One * marker.Diameter), "zero perspective gives a circular sign");
        marker.Perspective = .5f;
        Check(marker.ProjectedSize.IsEqualApprox(new Vector2(marker.Diameter, marker.Diameter * .5f))
            && other.ProjectedSize == otherSize && marker.DisplayedNumber == 3 && Room().Matches([6, 3, 5, 8]),
            "position, preview and perspective edits affect one visual without changing the puzzle");
        marker.PreviewNumber = sample;
        marker.Position = position;
        marker.Perspective = perspective;
        Check(Room().Stages.All(stage => stage.GetChildren().Any(n =>
            n.SceneFilePath == "res://scenes/environments/InstrumentA.tscn")),
            "seed 18778 still allows one piano on each of the four stages");
        await Views("music");
        var menu = UIManager.Instance.LoadBattleMenu();
        await ShowPanel();
        await Frames(24);
        var keypad = Room().Access.Panel!;
        var bubble = InteractionBubblePresenter.For(Player)!.View;
        var visibleHints = Trial.Chest.FindChildren("*", "", true, false).Concat(bubble.FindChildren("*", "", true, false)).OfType<InteractionKeyHint>()
            .Where(h => h.IsVisibleInTree()).ToArray();
        Check(bubble is { IsOpen: true } && bubble.ConfirmButton is InteractionKeyButton { Disabled: false }
            && visibleHints.Length == 1 && bubble.ConfirmButton.IsAncestorOf(visibleHints[0]),
            "the chest bubble replaces the world hint and exposes a single confirm key");
        var labels = bubble!.FindChildren("*", "Label", true, false).OfType<Label>()
            .Where(l => l.IsVisibleInTree()).OrderBy(l => l.GlobalPosition.X).ToArray();
        Check(labels.Length == 4 && labels.All(l => l.Text == "0")
            && bubble.FindChildren("*", "Button", true, false).OfType<Button>().All(b => b.Text == ""),
            "four digits without instructions, headings or text buttons");
        Check(keypad.Dials.Accent == new Color("ffdb83"), "idle lock uses the yellow indicator color");
        Save("music-code");
        var start = Player.GlobalPosition;
        await Tap("move_back");
        Check(Player.GlobalPosition != start && keypad.Entry == "0000", "movement continues without turning the dials");
        await Press("ui_down");
        Check(Room().Access.Panel!.Entry == "9000", "dial wraps backwards from zero to nine");
        var arrows = labels[1].GetParent().GetChildren().OfType<Button>().OrderBy(b => b.GlobalPosition.Y).ToArray();
        await Pointer(arrows.First().GetGlobalRect().GetCenter());
        Check(keypad.Entry == "9100", "upper arrow changes only the clicked digit");
        await Pointer(arrows.Last().GetGlobalRect().GetCenter());
        Check(keypad.Entry == "9000", "lower arrow reverses the step");
        await Pointer(labels[3].GetGlobalRect().GetCenter(), MouseButton.WheelDown);
        Check(keypad.Entry == "9009", "wheel targets the hovered digit and wraps");
        await Pointer(labels[3].GetGlobalRect().GetCenter(), MouseButton.WheelUp);
        Check(keypad.Entry == "9000", "wheel up wraps nine to zero");
        Room().Access.FixedCode = "9000";
        await Pointer(bubble.ConfirmButton.GetGlobalRect().GetCenter());
        Check(keypad.Rejected && keypad.Entry == "9000" && !Trial.Chest.IsUnlocked, "clicking confirm rejects a wrong entry in place");
        Room().Access.FixedCode = "";
        Check(keypad.Dials.Accent == new Color("ff7362"), "rejected lock uses the red indicator color");
        Save("music-code-rejected");
        if (Rendered) SaveDialDetail(keypad, "rejected");
        await Pointer(arrows[0].GetGlobalRect().GetCenter(), MouseButton.WheelUp);
        Check(!keypad.Rejected && keypad.Entry == "9100", "scrolling over an arrow corrects the entry in place");
        await Press("ui_right");
        await Press("ui_down");
        Check(keypad.Entry == "9190", "directional UI actions move from the mouse-selected column");
        if (Rendered)
        {
            // 与正确答案、错误反馈和固定密码的截图合起来覆盖 0～9 的全部字形。
            await Press("ui_down");
            await Press("ui_down");
            for (int column = 0; column < 2; column++)
            {
                await Press("ui_left");
                for (int step = 0; step < 3; step++) await Press("ui_up");
            }
            Check(keypad.Entry == "2470", "additional dial glyphs are reachable by directional input");
            SaveDialDetail(keypad, "digits");
        }
        var saved = keypad.Entry;
        await Press("ui_cancel");
        Check(!Room().EnteringCode && !menu.IsOpen && !GetTree().Paused && !WorldInteractionFocus.Reserved(Player)
            && !Trial.Chest.IsUnlocked && Layout().SequenceEqual(first), "cancel keeps all clues and restores movement");
        UIManager.Instance.UnloadBattleMenu();
        await Run("move_forward", () => !Trial.Chest.IsInteractionAvailable(Player));
        await Frames(12);
        await ShowPanel(saved);
        await Press("ui_up");
        Check(keypad.Entry != saved, "editing a restored entry changes the selected digit");
        saved = keypad.Entry;
        await Run("move_forward", () => !Trial.Chest.IsInteractionAvailable(Player));
        await Frames(14);
        Check(!Room().EnteringCode && !GetTree().Paused && !Trial.Chest.IsUnlocked, "walking away dismisses the live lock without opening");
        await ShowPanel(saved);
        await Frames(24);
        var retry = Room().Access.Panel!;
        Check(retry.Entry == saved, "walking away and returning preserves the exact digits");
        var turns = "6358".Select((digit, i) => Mathf.PosMod(digit - saved[i] + 5, 10) - 5).ToArray();
        for (int i = 0; i < turns.Length; i++)
        {
            var point = retry.Dials.GetChild<Control>(i).GetGlobalRect().GetCenter();
            for (int j = 0; j < Mathf.Abs(turns[i]); j++)
                await Pointer(point, turns[i] > 0 ? MouseButton.WheelUp : MouseButton.WheelDown);
        }
        Check(retry.Entry == "6358", "all four digits can be entered by wheel alone");
        Save("music-code-ready");
        if (Rendered) await CheckDialInk(retry);
        await Pointer(retry.ConfirmButton.GetGlobalRect().GetCenter());
        await Pointer(retry.Dials.GetChild<Control>(1).GetGlobalRect().GetCenter(), MouseButton.WheelUp);
        await Frames(22);
        Check(retry.IsVisibleInTree() && retry.ConfirmButton.Disabled && Trial.Chest.IsUnlocked
            && retry.Entry == "6358" && retry.Dials.Accent == new Color("57baff") && retry.SuccessSeconds == .5f,
            "correct code shows a non-interactive result while the chest opens");
        if (Rendered) SaveDialDetail(retry, "success");
        await Frames(22);
        Check(!retry.IsVisibleInTree(), "success feedback disappears after the hold and closing animation");
        await Until(() => Trial.Chest.IsOpened);
        Check(!Room().EnteringCode && !GetTree().Paused && !WorldInteractionFocus.Reserved(Player),
            "pointer submission opens the chest and releases input");
        await CheckFixedChestCode();
        if (Rendered) return;

        await Reset();
        await ShowPanel();
        var previousPanel = Room().Access.Panel;
        await Reset();
        Check((!IsInstanceValid(previousPanel) || !previousPanel!.IsOpen) && !GetTree().Paused && PauseManager.Instance.PauseCount == 0
            && Layout().SequenceEqual(first), "unloading an open keypad releases pause and the same seed replays");

        // 这个种子同时覆盖空台、九件乐器、前导零和非空间顺序。实际答案仍由舞台读取。
        _preview.MusicSeed = 80;
        await Reset();
        if (!codeLockOnly) CheckProps();
        var digits = Room().Stages.OrderBy(s => s.Number).Select(s => s.InstrumentCount).ToArray();
        Check(!Layout().SequenceEqual(first) && digits[0] == 0 && digits.Contains(9)
            && !digits.SequenceEqual(Room().Stages.Select(s => s.InstrumentCount))
            && !Room().Matches(digits.Skip(1).ToArray()), "new seed includes zero and nine, requiring all four ordered digits");
        await ShowPanel();
        var panel = Room().Access.Panel!;
        var location = Player.GlobalPosition;
        await Tap(Trial.Chest.ActionName);
        Check(panel.Rejected && Room().EnteringCode && !Trial.Chest.IsUnlocked && !Trial.Chest.IsOpening,
            "incorrect code allows an immediate retry without unlocking");
        for (int i = 0; i < digits.Length; i++)
        {
            if (i > 0) await Press("ui_right");
            int steps = digits[i] <= 5 ? digits[i] : digits[i] - 10;
            for (int step = 0; step < Mathf.Abs(steps); step++)
                await Press(steps > 0 ? "ui_up" : "ui_down");
        }
        Check(!panel.Rejected && panel.Entry == string.Concat(digits) && Player.GlobalPosition == location,
            "dial input preserves the leading zero without moving the player");
        int drops = 0, opened = 0;
        Trial.Chest.Opened += () => opened++;
        Trial.Chest.DropSpawned += _ => drops++;
        await Tap(Trial.Chest.ActionName);
        await Until(() => Trial.Chest.IsOpened);
        Check(!GetTree().Paused && !Room().EnteringCode && !panel.IsOpen
            && opened == 1 && drops > 0 && !Trial.Chest.TryUnlockAndOpen(Player),
            "correct music code opens the common reward chest exactly once");

        _preview.MusicSeed = 0;
        await Reset();
        var generated = Layout();
        int seed = Room().EffectiveSeed;
        Check(seed > 0 && _preview.Details.Text.Contains($"#{seed}"), "random music puzzle displays a replay seed");
        _preview.MusicSeed = seed;
        await Reset();
        Check(Layout().SequenceEqual(generated), "the displayed seed reproduces an initially random puzzle");
        var stages = Room().Stages;
        var firstStage = stages[0];
        var answer = stages.OrderBy(s => s.Number).Select(s => s.InstrumentCount).ToArray();
        stages[0] = stages[1];
        Check(!Room().Matches(answer), "a duplicated stage cannot replace a missing clue");
        stages[0] = firstStage;
        // 下一个房型切换会在输码过程中直接卸载此实例。
        await ShowPanel();
    }
}
