using Godot;
using Kuros.Environments;
using Kuros.Fx;

namespace Kuros.UI;

/// <summary>显示当前锁绑定的输入。每列的框、数字和上下箭头共用稳定的手绘笔迹。</summary>
[Tool, GlobalClass]
public partial class ChestCodeDials : HBoxContainer
{
    private ChestCodeLock.DialEntry _entry = new();
    private int[] Digits => _entry.Digits;
    private bool _editing;
    private readonly Label[] _labels = new Label[ChestCodeLock.DigitCount];
    private float _ink = .05f;

    /// <summary>控制上下箭头、数字与框线的不规则程度。0 使用平滑的原始笔画。</summary>
    [Export(PropertyHint.Range, "0,0.08,0.001")]
    public float FrameIrregularity
    {
        get => _ink;
        set
        {
            _ink = Mathf.Clamp(value, 0, .08f);
            foreach (Node column in GetChildren())
                foreach (Control part in column.GetChildren())
                    part.QueueRedraw();
        }
    }

    internal bool Rejected { get; private set; }
    internal string Entry => string.Concat(Digits);
    internal bool Accepted { get; private set; }
    internal Color Accent => Accepted ? TimedChestIndicator.OpenColor
        : Rejected ? TimedChestIndicator.LockedColor : TimedChestIndicator.WarningColor;

    internal void Bind(ChestCodeLock.DialEntry entry)
    {
        _entry = entry;
        _editing = true;
        Accepted = Rejected = false;
        for (int i = 0; i < Digits.Length; i++) _labels[i].Text = Digits[i].ToString();
        Refresh();
    }

    internal void EndEditing() => _editing = false;

    public override void _Ready()
    {
        for (int i = 0; i < Digits.Length; i++)
        {
            if (Engine.IsEditorHint()) Digits[i] = i;
            AddDial(i);
        }
    }

    private void AddDial(int index)
    {
        var column = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        column.AddThemeConstantOverride("separation", 0);
        AddChild(column);
        column.AddChild(Arrow(index, 1));
        var label = new Label
        {
            Text = Digits[index].ToString(), CustomMinimumSize = new Vector2(60, 64),
            MouseFilter = Control.MouseFilterEnum.Pass, MouseDefaultCursorShape = Control.CursorShape.PointingHand
        };

        // 保留真实读数供辅助功能使用，视觉字形由画布绘制。
        label.AddThemeColorOverride("font_color", Colors.Transparent);
        label.AddThemeColorOverride("font_outline_color", Colors.Transparent);
        label.Draw += () => DrawNumber(label, index);
        label.GuiInput += input =>
        {
            if (input is InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.Left })
                Change(index, 0);
        };
        _labels[index] = label;
        column.AddChild(label);
        column.AddChild(Arrow(index, -1));
        column.GuiInput += input =>
        {
            if (input is not InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.WheelUp or MouseButton.WheelDown } wheel) return;
            column.AcceptEvent();
            Change(index, wheel.ButtonIndex == MouseButton.WheelUp ? 1 : -1);
        };
    }

    private Button Arrow(int index, int step)
    {
        var button = new Button
        {
            Flat = true, FocusMode = Control.FocusModeEnum.None, CustomMinimumSize = new Vector2(60, 42),
            MouseDefaultCursorShape = Control.CursorShape.PointingHand,
            AccessibilityName = $"第 {index + 1} 位{(step > 0 ? "加一" : "减一")}"
        };
        var empty = new StyleBoxEmpty();
        button.AddThemeStyleboxOverride("hover", empty);
        button.AddThemeStyleboxOverride("pressed", empty);
        button.Draw += () =>
        {
            var center = button.Size / 2;
            if (button.ButtonPressed) center.Y += 2;
            var color = new Color(button.IsHovered() ? "b66410" : "24212b");
            float seed = index * 2.4f + step;
            button.DrawSetTransform(center, 0, new Vector2(.25f, .25f * step));
            InkDigits.Stroke(button, new(-44, 20), new(-30, 8), new(-17, -7), new(1, -22), color, 23, _ink, seed);
            InkDigits.Stroke(button, new(1, -22), new(16, -8), new(30, 10), new(43, 19), color, 23, _ink, seed);
            button.DrawSetTransform(Vector2.Zero);
        };
        button.Pressed += () => Change(index, step);
        return button;
    }

    private void DrawNumber(Label label, int index)
    {
        bool selected = index == _entry.Selected;
        var center = label.Size / 2;
        var axes = center - Vector2.One * 3;
        var border = new Color(selected || Accepted || Rejected ? "24212b" : "bcb5c4");
        var fill = selected || Accepted || Rejected ? Accent : new Color("f4f1f6");
        float seed = index * 2.4f + 1;
        // 将单位圆投影到圆角方框。内外沿同向起伏，笔压只改变线宽。
        const int steps = 112;
        var outer = new Vector2[steps + 1];
        var inner = new Vector2[steps + 1];
        for (int i = 0; i < steps; i++)
        {
            float angle = i * (Mathf.Tau / steps);
            var dir = Vector2.FromAngle(angle);
            var square = dir * dir;
            dir /= Mathf.Sqrt(Mathf.Sqrt(square.LengthSquared()));
            var radius = axes * (1 + _ink * InkProjection.Drift(angle, seed));
            float width = (selected || Accepted || Rejected ? 3.25f : 2) + _ink * 22 * InkProjection.Pressure(angle, seed);
            outer[i] = center + radius * dir;
            inner[i] = center + (radius - Vector2.One * width) * dir;
        }
        outer[^1] = outer[0];
        inner[^1] = inner[0];
        label.DrawColoredPolygon(outer, border);
        label.DrawPolyline(outer, border, 1, true);
        label.DrawColoredPolygon(inner, fill);
        label.DrawPolyline(inner, fill, 1, true);
        label.DrawSetTransform(center, 0, Vector2.One * .33f);
        InkDigits.Draw(label, Digits[index], new Color("1b1722"), _ink, seed);
        label.DrawSetTransform(Vector2.Zero);
    }

    internal void MoveSelection(int direction) => Change(_entry.Selected + direction, 0);
    internal void Step(int direction) => Change(_entry.Selected, direction);

    private void Change(int index, int step)
    {
        if (!_editing) return;
        _entry.Selected = Mathf.PosMod(index, Digits.Length);
        if (step != 0)
        {
            Digits[_entry.Selected] = Mathf.PosMod(Digits[_entry.Selected] + step, 10);
            _labels[_entry.Selected].Text = Digits[_entry.Selected].ToString();
            Rejected = false;
        }
        Refresh();
    }

    internal void Accept()
    {
        Accepted = true;
        Rejected = false;
        Refresh();
    }

    internal void Reject()
    {
        Rejected = true;
        Refresh();
    }

    private void Refresh()
    {
        foreach (var label in _labels) label.QueueRedraw();
    }
}
