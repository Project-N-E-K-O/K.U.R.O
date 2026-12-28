using Godot;
using Kuros.Environments;

namespace Kuros.UI;

/// <summary>由世界气泡会话负责显示、确认和取消。方向操作仅用于拨盘，移动操作留给玩家。</summary>
public partial class ChestCodePanel : InteractionBubble
{
    [Export] public ChestCodeDials Dials { get; set; } = null!;
    /// <summary>答对后保持蓝色的秒数，不延迟宝箱开启动画。</summary>
    [Export(PropertyHint.Range, "0,5,0.05,or_greater")] public float SuccessSeconds { get; set; } = .5f;
    internal bool Rejected => Dials.Rejected;
    internal string Entry => Dials.Entry;

    public override void Open()
    {
        Dials.Bind((ChestCodeLock.DialEntry)ContentIdentity!);
        ConfirmButton.ActionMode = BaseButton.ActionModeEnum.Release;
        base.Open();
    }

    protected override double BeginClosing()
    {
        Dials.EndEditing();
        return Dials.Accepted ? SuccessSeconds : 0;
    }

    public override void _Input(InputEvent input)
    {
        if (!IsOpen || !IsVisibleInTree() || input is InputEventMouse || !input.IsPressed()
            || InteractionBubblePresenter.For(this) is not { Source: { } source } presenter
            || presenter.View != this || input.IsActionPressed(source.ActionName)) return;
        if (input.IsActionPressed("ui_left")) Dials.MoveSelection(-1);
        else if (input.IsActionPressed("ui_right")) Dials.MoveSelection(1);
        else if (input.IsActionPressed("ui_up")) Dials.Step(1);
        else if (input.IsActionPressed("ui_down")) Dials.Step(-1);
        else return;
        GetViewport().SetInputAsHandled();
    }
}
