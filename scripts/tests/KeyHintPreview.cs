using System.Collections.Generic;
using Godot;
using Kuros.Fx;
using Kuros.UI;

/// <summary>F6 持续预览。只读取当前动作绑定，不写设置、不发放物品、不启动游戏流程。</summary>
public partial class KeyHintPreview : Control
{
    [Export(PropertyHint.Range, "0,3,0.05")] public float Roughness { get; set; } = 1f;
    /// <summary>额外镂空描边相对字号的比例；0 为字体本身的粗细。</summary>
    [Export(PropertyHint.Range, KeyHintGlyph.StrokeRatioRange)] public float GlyphStrokeRatio { get; set; } = KeyHintGlyph.DefaultStrokeRatio;
    [Export(PropertyHint.Range, "16,64,1")] public int FontSize { get; set; } = 36;
    [Export(PropertyHint.Range, "0,256,1")] public float KeySize { get; set; }
    [Export(PropertyHint.Range, "0,255,1")] public int GlyphFillAlpha { get; set; } = KeyHintBadge.DefaultGlyphFillAlpha;
    [Export] public string PreviewKey { get; set; } = "E";
    [Export] public string LiveActionName { get; set; } = "interact";
    [Export] public bool Checkerboard { get; set; } = true;
    [Export] public Color BackgroundColor { get; set; } = new("#40515a");

    private readonly List<InteractionKeyHint> _hints = new();
    private InteractionKeyHint _custom = null!, _live = null!, _mixed = null!;
    private HSlider _roughness = null!, _glyphStroke = null!, _fontSize = null!, _keySize = null!, _glyphFill = null!;
    private Label _roughnessValue = null!, _glyphStrokeValue = null!, _fontValue = null!, _keySizeValue = null!, _glyphFillValue = null!, _liveCaption = null!;
    private LineEdit _keyInput = null!;
    private CheckButton _checker = null!;
    private (float Roughness, float GlyphStrokeRatio, int FontSize, float KeySize, int GlyphFillAlpha, string Key, string Action, bool Checker, Color Background)? _last;

    public override void _EnterTree()
    {
        // 独立 UI 预览无需预热整层敌人和特效；不修改任何共享资源文件。
        if (GetNodeOrNull<EnemyStageWarmer>("/root/EnemyStageWarmer") is { } enemies) enemies.EnemySceneDirs = new();
        if (GetNodeOrNull<ParticleEffectWarmer>("/root/ParticleEffectWarmer") is { } particles) particles.ScenesToWarm = new();
    }

    public override void _Ready()
    {
        ProcessMode = ProcessModeEnum.Always;
        Theme = new Theme { DefaultFont = GD.Load<Font>("res://assets/fonts/NotoSansSC-VF.ttf"), DefaultFontSize = 20 };
        Resized += QueueRedraw;
        var scroll = new ScrollContainer { HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled };
        AddChild(scroll); scroll.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        var margin = new MarginContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        foreach (string side in new[] { "left", "right", "top", "bottom" }) margin.AddThemeConstantOverride("margin_" + side, 28);
        scroll.AddChild(margin);
        var page = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        page.AddThemeConstantOverride("separation", 18); margin.AddChild(page);
        page.AddChild(Text("涂鸦镂空按键预览", 30));
        var introduction = Text("持续预览：F8 停止运行。下方调整只影响本场景，不修改正式 UI 或玩家键位。", 18);
        introduction.AutowrapMode = TextServer.AutowrapMode.WordSmart; page.AddChild(introduction);

        var toolbar = new HFlowContainer();
        toolbar.AddThemeConstantOverride("h_separation", 24); toolbar.AddThemeConstantOverride("v_separation", 12);
        page.AddChild(toolbar);
        var roughRow = new HBoxContainer(); toolbar.AddChild(roughRow);
        roughRow.AddChild(Text("Roughness"));
        _roughness = new HSlider { MinValue = 0, MaxValue = 3, Step = .05, Value = Roughness, CustomMinimumSize = new Vector2(180, 28) };
        roughRow.AddChild(_roughness); _roughnessValue = Text("", 18); roughRow.AddChild(_roughnessValue);
        _roughness.ValueChanged += value => Roughness = (float)value;
        var strokeRow = new HBoxContainer(); toolbar.AddChild(strokeRow);
        strokeRow.AddChild(Text("Glyph Stroke"));
        _glyphStroke = new HSlider { Name = "GlyphStrokeSlider", MinValue = 0, MaxValue = KeyHintGlyph.MaxStrokeRatio, Step = .005, Value = GlyphStrokeRatio,
            CustomMinimumSize = new Vector2(180, 28) };
        strokeRow.AddChild(_glyphStroke); _glyphStrokeValue = Text("", 18); strokeRow.AddChild(_glyphStrokeValue);
        _glyphStroke.ValueChanged += value => GlyphStrokeRatio = (float)value;
        var sizeRow = new HBoxContainer(); toolbar.AddChild(sizeRow);
        sizeRow.AddChild(Text("Font Size"));
        _fontSize = new HSlider { MinValue = 16, MaxValue = 64, Step = 1, Value = FontSize, CustomMinimumSize = new Vector2(150, 28) };
        sizeRow.AddChild(_fontSize); _fontValue = Text("", 18); sizeRow.AddChild(_fontValue);
        _fontSize.ValueChanged += value => FontSize = (int)value;
        var keySizeRow = new HBoxContainer(); toolbar.AddChild(keySizeRow);
        keySizeRow.AddChild(Text("Key Size"));
        _keySize = new HSlider { Name = "KeySizeSlider", MinValue = 0, MaxValue = 256, Step = 1,
            Value = KeySize, CustomMinimumSize = new Vector2(150, 28) };
        keySizeRow.AddChild(_keySize); _keySizeValue = Text("", 18); keySizeRow.AddChild(_keySizeValue);
        _keySize.ValueChanged += value => KeySize = (float)value;
        var fillRow = new HBoxContainer(); toolbar.AddChild(fillRow);
        fillRow.AddChild(Text("Glyph Fill Alpha"));
        _glyphFill = new HSlider { Name = "GlyphFillAlphaSlider", MinValue = 0, MaxValue = 255, Step = 1,
            Value = GlyphFillAlpha, CustomMinimumSize = new Vector2(150, 28) };
        fillRow.AddChild(_glyphFill); _glyphFillValue = Text("", 18); fillRow.AddChild(_glyphFillValue);
        _glyphFill.ValueChanged += value => GlyphFillAlpha = (int)value;
        var keyRow = new HBoxContainer(); toolbar.AddChild(keyRow);
        keyRow.AddChild(Text("测试键"));
        _keyInput = new LineEdit { Text = PreviewKey, MaxLength = 20, CustomMinimumSize = new Vector2(130, 32) };
        keyRow.AddChild(_keyInput); _keyInput.TextChanged += value => PreviewKey = value;
        _checker = new CheckButton { Text = "棋盘背景", ButtonPressed = Checkerboard };
        toolbar.AddChild(_checker); _checker.Toggled += value => Checkerboard = value;
        var color = new ColorPickerButton { Color = BackgroundColor, CustomMinimumSize = new Vector2(50, 32) };
        toolbar.AddChild(color); color.ColorChanged += value => BackgroundColor = value;

        var examples = new HFlowContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        examples.AddThemeConstantOverride("h_separation", 20); examples.AddThemeConstantOverride("v_separation", 20);
        page.AddChild(examples);
        _custom = Sample(examples, "自定义按键", PreviewKey);
        Sample(examples, "普通字母", "F");
        Sample(examples, "固定数字", "1");
        Sample(examples, "长键名", "Shift");
        Sample(examples, "空格", "Space");
        Sample(examples, "鼠标左键", "鼠标左键");
        Sample(examples, "鼠标右键", "鼠标右键");
        _live = Sample(examples, "当前交互绑定", "?"); _liveCaption = (Label)_live.GetParent().GetChild(0);
        page.AddChild(Text("组合提示", 22));
        _mixed = InteractionKeyHint.Create();
        _mixed.PromptText = "按 [Space] 继续 / [Esc] 跳过"; _mixed.CustomMinimumSize = new Vector2(0, 90);
        page.AddChild(_mixed); _hints.Add(_mixed);
        var note = Text("Key Size 为底板高度，0 跟随字号；Roughness 越小越规整；Glyph Stroke 调整粗细。Glyph Fill Alpha：0 完全镂空，100 半透明黑字，255 不透明黑字。", 18);
        note.AutowrapMode = TextServer.AutowrapMode.WordSmart; page.AddChild(note);
        ApplyPreview();
        GD.Print("[KeyHintPreview] Ready: persistent preview; no binding or save changes.");
    }

    private static Label Text(string text, int size = 20)
    {
        var label = new Label { Text = text, MouseFilter = MouseFilterEnum.Ignore, VerticalAlignment = VerticalAlignment.Center };
        label.AddThemeFontSizeOverride("font_size", size); return label;
    }
    private InteractionKeyHint Sample(HFlowContainer parent, string caption, string key)
    {
        var box = new VBoxContainer(); parent.AddChild(box);
        var title = Text(caption, 18); title.HorizontalAlignment = HorizontalAlignment.Center; box.AddChild(title);
        var hint = InteractionKeyHint.Create();
        hint.KeyOnly = true; hint.PromptText = key; hint.FontSize = FontSize;
        hint.CustomMinimumSize = new Vector2(150, 100);
        box.AddChild(hint); _hints.Add(hint); return hint;
    }
    public override void _Process(double delta) => ApplyPreview();
    private void ApplyPreview()
    {
        if (_custom == null) return;
        Roughness = Mathf.Clamp(Roughness, 0, 3); FontSize = Mathf.Clamp(FontSize, 16, 64);
        GlyphStrokeRatio = Mathf.Clamp(GlyphStrokeRatio, 0, KeyHintGlyph.MaxStrokeRatio);
        KeySize = Mathf.Clamp(KeySize, 0, 256);
        GlyphFillAlpha = Mathf.Clamp(GlyphFillAlpha, 0, 255);
        var current = (Roughness, GlyphStrokeRatio, FontSize, KeySize, GlyphFillAlpha, PreviewKey, LiveActionName, Checkerboard, BackgroundColor);
        if (_last == current) return;
        _last = current;
        _custom.PromptText = string.IsNullOrWhiteSpace(PreviewKey) ? "?" : PreviewKey;
        _live.ActionName = LiveActionName;
        _liveCaption.Text = "当前绑定：" + LiveActionName;
        _roughness.SetValueNoSignal(Roughness); _fontSize.SetValueNoSignal(FontSize);
        _glyphStroke.SetValueNoSignal(GlyphStrokeRatio); _glyphStrokeValue.Text = GlyphStrokeRatio.ToString("0.000");
        _keySize.SetValueNoSignal(KeySize); _keySizeValue.Text = KeySize == 0 ? "Auto" : KeySize.ToString("0");
        _glyphFill.SetValueNoSignal(GlyphFillAlpha); _glyphFillValue.Text = GlyphFillAlpha.ToString();
        _roughnessValue.Text = Roughness.ToString("0.00"); _fontValue.Text = FontSize.ToString();
        if (_keyInput.Text != PreviewKey) _keyInput.Text = PreviewKey;
        _checker.SetPressedNoSignal(Checkerboard);
        foreach (var hint in _hints)
        {
            hint.Roughness = Roughness;
            hint.GlyphStrokeRatio = GlyphStrokeRatio;
            hint.KeySize = KeySize;
            hint.GlyphFillAlpha = GlyphFillAlpha;
            hint.FontSize = hint == _mixed ? Mathf.Clamp(FontSize, 16, 32) : FontSize;
            hint.RefreshBinding();
            hint.CustomMinimumSize = hint == _mixed ? new Vector2(0, 90)
                : new Vector2(Mathf.Max(150, hint.ContentWidth + 12), Mathf.Max(100, hint.ContentHeight));
        }
        QueueRedraw();
    }
    public override void _Draw()
    {
        DrawRect(new Rect2(Vector2.Zero, Size), BackgroundColor);
        if (!Checkerboard) return;
        const int tile = 64;
        for (int y = 0; y < Size.Y; y += tile)
        for (int x = 0; x < Size.X; x += tile)
            if ((x / tile + y / tile) % 2 == 0)
                DrawRect(new Rect2(x, y, tile, tile), new Color(1, 1, 1, .065f));
    }
}
