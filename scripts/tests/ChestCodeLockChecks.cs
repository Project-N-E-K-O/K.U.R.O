using Godot;
using Kuros.Core.Interactions;
using Kuros.Environments;
using Kuros.Managers;
using Kuros.UI;
using System.Linq;
using System.Threading.Tasks;

public partial class PitChallengeProbe
{
    private async Task Press(string action)
    {
        Input.ParseInputEvent(new InputEventAction { Action = action, Pressed = true });
        await Frames();
        Input.ParseInputEvent(new InputEventAction { Action = action, Pressed = false });
        await Frames(2);
    }

    private Rect2I PixelBounds(Rect2 rect) => (Rect2I)(GetViewport().GetStretchTransform() * rect);

    private void SaveDialDetail(ChestCodePanel panel, string state)
    {
        RenderingServer.ForceDraw(false);
        using var frame = GetViewport().GetTexture().GetImage();
        var actions = panel.Dials.GetParent<Control>().GetGlobalRect();
        using var crop = frame.GetRegion(PixelBounds(actions.Grow(26)));
        Check(crop.SavePng($"res://.godot/pit-challenge-check/dials-{state}.png") == Error.Ok,
            $"dial detail {state}");
    }

    private async Task CheckDialInk(ChestCodePanel panel)
    {
        var dials = panel.Dials;
        var column = dials.GetChild<Control>(0);
        // 等气泡跟随锚点的插值完全停下，再对比同一屏幕区域的笔迹和点击范围。
        Rect2 previous = default;
        await Until(() =>
        {
            var current = column.GetGlobalRect();
            bool settled = previous == current;
            previous = current;
            return settled;
        });
        var buttons = column.GetChildren().OfType<Button>().ToArray();
        var cell = column.GetChildren().OfType<Label>().Single().GetGlobalRect();
        var before = column.GetGlobalRect();
        var ink = dials.FrameIrregularity;
        SaveDialDetail(panel, "ink");
        using var rough = GetViewport().GetTexture().GetImage();
        dials.FrameIrregularity = 0;
        await Frames(2);
        SaveDialDetail(panel, "smooth");
        using var smooth = GetViewport().GetTexture().GetImage();
        bool Changed(Rect2 area)
        {
            using var left = rough.GetRegion(PixelBounds(area));
            using var right = smooth.GetRegion(PixelBounds(area));
            return !left.GetData().SequenceEqual(right.GetData());
        }
        Check(buttons.Length == 2 && buttons.All(b => Changed(b.GetGlobalRect().Grow(-6))),
            "ink amount changes both arrow strokes");
        Check(Changed(new Rect2(cell.GetCenter() - new Vector2(16, 20), new Vector2(32, 40)))
            && Changed(new Rect2(cell.Position, new Vector2(10, cell.Size.Y))),
            "ink amount changes the numeral and the frame independently");
        dials.FrameIrregularity = ink;
        await Frames(2);
        using var restored = GetViewport().GetTexture().GetImage();
        using var initial = rough.GetRegion(PixelBounds(before));
        using var final = restored.GetRegion(PixelBounds(before));
        Check(column.GetGlobalRect() == before && panel.Entry == "6358"
            && initial.GetData().SequenceEqual(final.GetData()), "ink redraw is stable and preserves entry and hit areas");
    }

    private async Task CheckFixedChestCode()
    {
        // 独立的普通奖励箱，不使用音乐房提供的谜面、提示节点覆盖或策略名称。
        var chestScene = GD.Load<PackedScene>("res://scenes/environments/reward_chest.tscn");
        var lockScene = GD.Load<PackedScene>("res://scenes/environments/chest_code_lock.tscn");
        var holder = new Node2D { Position = new Vector2(145, -70), Scale = Vector2.One * .95f };
        Trial.AddChild(holder);
        var spot = Trial.Scope.ToGlobal(Trial.Scope.Bounds.GetCenter() + Vector2.Up * 1150);
        (RewardChest, ChestCodeLock) AddBox(string name, string code, Vector2 at)
        {
            var chest = chestScene.Instantiate<RewardChest>();
            chest.Name = name;
            chest.Position = holder.ToLocal(at);
            chest.RandomSeed = 123;
            var policy = lockScene.Instantiate<ChestCodeLock>();
            policy.Name = "Combination";
            policy.FixedCode = code;
            chest.AddChild(policy);
            chest.AccessPolicyPath = chest.GetPathTo(policy);
            holder.AddChild(chest);
            return (chest, policy);
        }
        var (box, padlock) = AddBox("BlueBox", "01x9", spot);
        var (other, otherLock) = AddBox("GreenBox", "0000", spot + Vector2.Up * 750);
        Player.GlobalPosition = spot + Vector2.Down * 240;
        await Frames(12);
        Check(box.IsInteractionAvailable(Player) && !box.CanInteract(Player) && !box.TryUnlockAndOpen(Player),
            "invalid fixed code fails closed even inside the interaction area");
        padlock.FixedCode = "0019";
        padlock.Source = (MusicCodeRoom)Trial.Room;
        Check(!box.CanInteract(Player), "another chest's dynamic source cannot fall back to the fixed code");
        padlock.Source = null;
        await Frames(6);
        await Frames(24);
        Check(padlock.Panel is { Entry: "0000", IsOpen: true } && !otherLock.EnteringCode
            && padlock.Source == null && PauseManager.Instance.PauseCount == 0,
            "reusable lock opens on an ordinary renamed chest with its default world hint");
        await Tap(box.ActionName);
        Check(padlock.Panel!.Rejected && !box.IsUnlocked && !other.IsUnlocked, "another chest's fixed code is rejected");
        await Press("ui_right");
        await Press("ui_right");
        await Press("ui_up");
        Player.GlobalPosition = other.GlobalPosition + Vector2.Down * 240;
        await Frames(26);
        Check(otherLock.Panel is { IsOpen: true, Entry: "0000" } && !padlock.EnteringCode,
            "switching locks does not copy a single edited digit");
        await Press("ui_down");
        Player.GlobalPosition = spot + Vector2.Down * 240;
        await Frames(26);
        Check(padlock.Panel is { IsOpen: true, Entry: "0010" }, "first lock restores its own single digit");
        await Press("ui_right");
        await Press("ui_down");
        Check(padlock.Panel.Entry == "0019", "fixed code preserves two leading zeroes");
        Save("code-lock-fixed");
        if (Rendered) SaveDialDetail(padlock.Panel, "fixed");
        var result = padlock.Panel;
        result.SuccessSeconds = .1f;
        await Tap(box.ActionName);
        Check(result.IsVisibleInTree() && result.Dials.Accepted, "short success hold still shows blue");
        await Frames(16);
        Check(!result.IsVisibleInTree(), "custom success duration replaces the default hold");
        result.SuccessSeconds = .5f;
        await Until(() => box.IsOpened);
        Check(!GetTree().Paused && !other.IsUnlocked && !WorldInteractionFocus.Reserved(Player)
            && !box.TryUnlockAndOpen(Player), "only the addressed fixed-code chest opens once");
        Player.GlobalPosition = other.GlobalPosition + Vector2.Down * 240;
        await Frames(12);
        await Frames(14);
        Check(otherLock.Panel is { IsOpen: true, Entry: "9000" } && !otherLock.Panel.Dials.Accepted,
            "second lock restores its own digit without inheriting success");
        holder.QueueFree();
        await Frames(5);
        Check(!GetTree().Paused && !WorldInteractionFocus.Reserved(Player)
            && PauseManager.Instance.PauseCount == 0, "removing a reusable lock during opening releases input");
    }
}
