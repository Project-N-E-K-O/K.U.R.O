using Godot;
using Kuros.Fx;
using System;

/// <summary>ShaderTest 的独立试播台。范围圈仅用于和诱饵分支的判定距离对照。</summary>
public partial class FlashPreview : Node2D
{
    [Export] public NakamuraFlash Flash { get; set; } = null!;
    [Export] public float ReferenceRadius { get; set; }

    private static readonly Color Cyan = new("75e8f8");
    private static readonly Color Paper = new("ecf4ff");
    private static readonly Color Panel = new("111924");
    private static readonly Color[] Backgrounds = { new("253446"), new("c7c4b9"), new("080a0e") };
    private static readonly (string Name, float Time)[] Poses =
    {
        ("引光", .05f), ("墨环", .25f), ("主闪", .43f), ("残光", .75f)
    };
    private int _background;
    private bool _showRange = true;
    private double _duration;
    private readonly HSlider _timeline = new() { MaxValue = 1, Step = .001 };
    private readonly Label _readout = new();

    public override void _Ready()
    {
        _duration = Flash.TotalDuration;
        LabelAt(new Label { Text = "K.U.R.O   /   FX" }, -906, -495, 24, Cyan);
        LabelAt(new Label { Text = "中村闪" }, -672, -512, 42, Paper);
        LabelAt(new Label { Text = "Yui   /   诱饵 · 分支一" }, -482, -495, 24, Cyan);
        AddButton("切换背景", 264, -504, 178, () =>
        {
            _background = (_background + 1) % Backgrounds.Length;
            QueueRedraw();
        });
        var range = AddButton($"范围  {ReferenceRadius:0} px", 464, -504, 224, () =>
        {
            _showRange = !_showRange;
            QueueRedraw();
        });
        range.ToggleMode = true;
        range.ButtonPressed = _showRange;

        AddButton("播放一次", -906, 414, 204, () => Replay(1), true);
        AddButton("慢放  ×0.1", -682, 414, 190, () => Replay(0.1));
        for (int i = 0; i < Poses.Length; i++)
        {
            var pose = Poses[i];
            AddButton($"{i + 1}   {pose.Name}", -430 + i * 190, 414, 172, () => Inspect(pose.Time));
        }
        LabelAt(_readout, 412, 427, 25, Cyan);
        _timeline.Position = new(-906, 369);
        _timeline.Size = new(1812, 30);
        _timeline.ValueChanged += value => Inspect((float)value);
        AddChild(_timeline);
        Flash.Finished += UpdateReadout;
        VisibilityChanged += () => { if (!Visible) Inspect(Flash.Progress); };
        // 首屏停在主闪，避免启动时一闪而过或持续频闪。
        Inspect(Poses[2].Time);
    }

    private void Replay(double speed)
    {
        Flash.PlaybackSpeed = speed;
        Flash.Play();
        SetProcess(true);
        UpdateReadout();
    }

    private void Inspect(float time)
    {
        Flash.Seek(time);
        UpdateReadout();
    }

    public override void _Process(double delta) => UpdateReadout();

    private void UpdateReadout()
    {
        _timeline.SetValueNoSignal(Flash.Progress);
        _readout.Text = $"{Flash.Progress * _duration * 1000:0.0}   /   {_duration * 1000:0.0} ms";
        SetProcess(Flash.IsProcessing());
    }

    public override void _Draw()
    {
        DrawRect(new Rect2(-960, -540, 1920, 1080), Panel);
        DrawRect(new Rect2(-960, -404, 1920, 752), Backgrounds[_background]);
        var line = new Color(_background == 1 ? Colors.Black : Colors.White, .055f);
        for (int x = -900; x <= 900; x += 100) DrawLine(new(x, -404), new(x, 348), line);
        for (int y = -400; y <= 300; y += 100) DrawLine(new(-960, y), new(960, y), line);
        if (!_showRange) return;
        DrawSetTransformMatrix(GlobalTransform.AffineInverse() * Flash.GlobalTransform);
        DrawArc(Vector2.Zero, ReferenceRadius, 0, Mathf.Tau, 192,
            new Color(_background == 1 ? Panel : Cyan, .38f), 2, true);
    }

    private void LabelAt(Label label, int x, int y, int size, Color color)
    {
        label.Position = new(x, y);
        label.AddThemeColorOverride("font_color", color);
        label.AddThemeFontSizeOverride("font_size", size);
        AddChild(label);
    }

    private Button AddButton(string text, int x, int y, int width, Action action, bool primary = false)
    {
        var button = new Button { Text = text, Position = new(x, y), Size = new(width, 64) };
        button.AddThemeFontSizeOverride("font_size", 24);
        foreach (string state in new[] { "normal", "hover", "pressed", "hover_pressed" })
        {
            var bg = primary ? Cyan : new Color("29394c");
            var style = new StyleBoxFlat { BgColor = state == "normal" ? bg : bg.Lightened(.15f) };
            style.SetCornerRadiusAll(9);
            button.AddThemeStyleboxOverride(state, style);
            button.AddThemeColorOverride(state == "normal" ? "font_color" : $"font_{state}_color",
                primary ? Panel : Paper);
        }
        button.Pressed += action;
        AddChild(button);
        return button;
    }
}
