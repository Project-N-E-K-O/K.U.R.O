using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using Godot;
using Kuros.Managers;

namespace Kuros.UI;

/// <summary>通用显示组件：将按键标记绘制为真实透明的涂鸦徽章，正文仍使用普通文字。</summary>
[Tool, GlobalClass]
public partial class InteractionKeyHint : Control
{
    public const string ScenePath = "res://scenes/ui/components/InteractionKeyHint.tscn";
    private static PackedScene? _defaultScene;

    [ExportGroup("Content")]
    [Export] public string PromptText { get => _promptText; set { _promptText = value; RequestRefresh(); } }
    [Export] public bool KeyOnly { get => _keyOnly; set { _keyOnly = value; RequestRefresh(); } }
    [Export] public string ActionName { get => _actionName; set { _actionName = value; RequestRefresh(); } }
    /// <summary>独立使用时的正文字号；放在 Label/Button 下时跟随父控件。</summary>
    [Export(PropertyHint.Range, "8,160,1")] public int FontSize { get => _fontSize; set { _fontSize = Mathf.Max(8, value); RequestRefresh(); } }

    [ExportGroup("Appearance")]
    /// <summary>按键底板高度。0 跟随正文字号，正数单独指定；长键名自动扩展宽度。</summary>
    [Export(PropertyHint.Range, "0,512,1,or_greater")]
    public float KeySize { get => _keySize; set { _keySize = Mathf.Max(0, value); RequestRefresh(); } }
    /// <summary>可选美术键帽。配置后直接叠放字形，未配置时使用原来的镂空材质。</summary>
    [Export] public StyleBoxTexture? PlateStyle
    {
        get => _plateStyle;
        set { _plateStyle = value; RequestRefresh(); }
    }
    [Export] public Color PlateColor
    {
        get => _plateColor;
        set { _plateColor = value; foreach (var badge in _badges) badge.SetPlateColor(EffectivePlateColor); }
    }
    /// <summary>字形填充颜色；默认黑色，搭配GlyphFillAlpha控制透明度。</summary>
    [Export] public Color GlyphColor
    {
        get => _glyphColor;
        set { if(_glyphColor==value) return; _glyphColor=value; foreach(var badge in _badges) badge.SetGlyphColor(value); }
    }
    [Export(PropertyHint.Range, "0,3,0.1")]
    public float Roughness
    {
        get => _roughness;
        set { _roughness = Mathf.Clamp(value, 0, 3); foreach (var badge in _badges) badge.SetRoughness(_roughness); }
    }
    /// <summary>额外镂空描边 / 字形字号。越大越粗，0 保留字体原始笔画；修改后立即重绘。</summary>
    [Export(PropertyHint.Range, KeyHintGlyph.StrokeRatioRange)]
    public float GlyphStrokeRatio
    {
        get => _glyphStrokeRatio;
        set
        {
            float ratio = Mathf.Clamp(value, 0, KeyHintGlyph.MaxStrokeRatio);
            if (_glyphStrokeRatio == ratio) return;
            _glyphStrokeRatio = ratio;
            foreach (var badge in _badges) badge.SetGlyphStrokeRatio(ratio);
        }
    }
    /// <summary>字形填充的Alpha：0完全镂空，100约39%不透明，255实色；颜色由GlyphColor指定。</summary>
    [Export(PropertyHint.Range, "0,255,1")]
    public int GlyphFillAlpha
    {
        get => _glyphFillAlpha;
        set
        {
            int alpha = Mathf.Clamp(value, 0, 255);
            if (_glyphFillAlpha == alpha) return;
            _glyphFillAlpha = alpha;
            foreach (var badge in _badges) badge.SetGlyphFillAlpha(alpha);
        }
    }
    [ExportGroup("Pop Animation")]
    /// <summary>显隐时的缩放弹出动画（显示：小→峰值→1；隐藏：1→峰值→小后真正隐藏）。</summary>
    [Export] public bool EnablePopAnimation { get; set; } = true;
    /// <summary>显示动画起始缩放（默认 0.3）。</summary>
    [Export(PropertyHint.Range, "0.01,3,0.01")] public float ShowStartScale { get; set; } = 0.3f;
    /// <summary>显示动画峰值缩放（默认 1.3）。</summary>
    [Export(PropertyHint.Range, "0.01,3,0.01")] public float ShowPeakScale { get; set; } = 1.3f;
    /// <summary>显示：起始 → 峰值 的时长 N（秒，默认 0.3）。</summary>
    [Export(PropertyHint.Range, "0,2,0.01")] public float ShowRiseSeconds { get; set; } = 0.3f;
    /// <summary>显示：峰值 → 1 的回弹时长 M（秒，默认 0.2）。</summary>
    [Export(PropertyHint.Range, "0,2,0.01")] public float ShowSettleSeconds { get; set; } = 0.2f;
    /// <summary>隐藏动画峰值缩放（默认 1.3）。</summary>
    [Export(PropertyHint.Range, "0.01,3,0.01")] public float HidePeakScale { get; set; } = 1.3f;
    /// <summary>隐藏：1 → 峰值 的时长（秒，默认 0.08）。</summary>
    [Export(PropertyHint.Range, "0,2,0.01")] public float HideRiseSeconds { get; set; } = 0.08f;
    /// <summary>隐藏动画结束缩放（默认 0.3，随后真正隐藏宿主）。</summary>
    [Export(PropertyHint.Range, "0.01,3,0.01")] public float HideEndScale { get; set; } = 0.3f;
    /// <summary>隐藏：峰值 → 结束缩放 的时长（秒，默认 0.15）。</summary>
    [Export(PropertyHint.Range, "0,2,0.01")] public float HideFallSeconds { get; set; } = 0.15f;

    [ExportGroup("Editor Preview")]
    /// <summary>编辑器中动作标记使用的示例键；运行时仍读取玩家真实绑定。</summary>
    [Export] public string PreviewKey { get => _previewKey; set { _previewKey = value; RequestRefresh(); } }

    private string _promptText = "[action:interact]", _actionName = "", _previewKey = "E";
    private bool _keyOnly, _refreshQueued, _repositionQueued;
    private int _fontSize = 32;
    private int _glyphFillAlpha = KeyHintBadge.DefaultGlyphFillAlpha;
    private StyleBoxTexture? _plateStyle;
    private float _keySize, _roughness = 1;
    private Color _plateColor = Colors.White, _statusTint = Colors.White, _glyphColor = Colors.Black;
    private float _glyphStrokeRatio = KeyHintGlyph.DefaultStrokeRatio;
    private string? _sourceText;
    private string _sourceAction = "";
    private bool _sourceKeyOnly;
    private int _sourceFontSize;
    private Control? _editorHost;
    public Color EffectivePlateColor => _statusTint == Colors.White ? PlateColor : _statusTint;
    private int BodyFontSize => _sourceText != null ? _sourceFontSize : FontSize;

    public static InteractionKeyHint Create(PackedScene? template = null)
        => (template ?? (_defaultScene ??= GD.Load<PackedScene>(ScenePath))).Instantiate<InteractionKeyHint>();

    private void RequestRefresh()
    {
        if (_rows == null || !IsInsideTree() || _refreshQueued) return;
        _refreshQueued = true;
        Callable.From(() =>
        {
            if (!_refreshQueued) return;
            _refreshQueued = false;
            if (IsInsideTree()) RefreshBinding();
        }).CallDeferred();
    }

    public void SetStatusTint(Color tint)
    {
        if (_statusTint == tint) return;
        _statusTint = tint;
        foreach (var badge in _badges) badge.SetPlateColor(EffectivePlateColor);
    }

    // ── 显隐弹出动画（KeyHintPresenter 驱动；绕自身中心缩放）────────────────

    public void PlayShowPop()
    {
        if (!EnablePopAnimation || Engine.IsEditorHint() || !IsInsideTree())
        {
            ResetPopScale();
            return;
        }

        KillPopTween();
        PivotOffset = Size * 0.5f;
        Scale = Vector2.One * Mathf.Max(ShowStartScale, 0.01f);
        _popTween = CreateTween();
        _popTween.TweenProperty(this, "scale", Vector2.One * Mathf.Max(ShowPeakScale, 0.01f), Mathf.Max(ShowRiseSeconds, 0.001f))
            .SetTrans(Tween.TransitionType.Back).SetEase(Tween.EaseType.Out);
        _popTween.TweenProperty(this, "scale", Vector2.One, Mathf.Max(ShowSettleSeconds, 0.001f))
            .SetTrans(Tween.TransitionType.Quad).SetEase(Tween.EaseType.Out);
    }

    /// <summary>播隐藏收起动画；结束时回调（动画关闭/编辑器环境下立即回调）。</summary>
    public void PlayHidePop(System.Action? onFinished = null)
    {
        if (!EnablePopAnimation || Engine.IsEditorHint() || !IsInsideTree())
        {
            ResetPopScale();
            onFinished?.Invoke();
            return;
        }

        KillPopTween();
        PivotOffset = Size * 0.5f;
        _popTween = CreateTween();
        _popTween.TweenProperty(this, "scale", Vector2.One * Mathf.Max(HidePeakScale, 0.01f), Mathf.Max(HideRiseSeconds, 0.001f))
            .SetTrans(Tween.TransitionType.Back).SetEase(Tween.EaseType.Out);
        _popTween.TweenProperty(this, "scale", Vector2.One * Mathf.Max(HideEndScale, 0.01f), Mathf.Max(HideFallSeconds, 0.001f))
            .SetTrans(Tween.TransitionType.Quad).SetEase(Tween.EaseType.In);
        _popTween.TweenCallback(Callable.From(() =>
        {
            _popTween = null;
            Scale = Vector2.One;
            onFinished?.Invoke();
        }));
    }

    public void ResetPopScale()
    {
        KillPopTween();
        Scale = Vector2.One;
    }

    private void KillPopTween()
    {
        if (_popTween != null && GodotObject.IsInstanceValid(_popTween)) _popTween.Kill();
        _popTween = null;
    }
    public int RebuildCount { get; private set; }
    public IReadOnlyList<KeyHintBadge> Badges => _badges;
    private readonly List<KeyHintBadge> _badges = new();
    private static readonly Regex Markers = new(@"\[([^\]\r\n]{1,64})\]", RegexOptions.Compiled);
    private VBoxContainer _rows = null!;
    private Font _bodyFont = null!;
    private Color _bodyColor = Colors.White, _outlineColor = Colors.Black;
    private int _outlineSize;
    private HorizontalAlignment _alignment = HorizontalAlignment.Center;
    private VerticalAlignment _vertical = VerticalAlignment.Center;
    private TextServer.AutowrapMode _wrap;
    private string? _lastText;
    private float _contentWidth;
    private Vector2 _minimumSize;
    private GameSettingsManager? _settings;
    private bool _bindingsSubscribed;
    private Tween? _popTween;

    public override void _EnterTree()
    {
        if (_rows == null) return;
        SubscribeBindings();
        Callable.From(RefreshBinding).CallDeferred();
    }

    public override void _Ready()
    {
        MouseFilter = MouseFilterEnum.Ignore;
        TextureFilter = TextureFilterEnum.Linear;
        _bodyFont = GetThemeFont("font", "Label");
        _rows = new VBoxContainer { Name = "Rows", MouseFilter = MouseFilterEnum.Ignore };
        _rows.AddThemeConstantOverride("separation", 2);
        AddChild(_rows);
        // Container 的最小尺寸通知可能早于 HFlowContainer 完成本轮排版。
        // 此时同步读取会把 60px 按键当成 0 高度，导致重新显示后下移半个按键。
        _rows.MinimumSizeChanged += QueueReposition;
        _rows.SortChildren += QueueReposition;
        Resized += QueueReposition;
        SubscribeBindings();
        RefreshBinding();
        SetProcess(Engine.IsEditorHint());
        if (Engine.IsEditorHint()) UpdateEditorSource();
        else if (GetParent() is Label or Button)
            Callable.From(() =>
            {
                // 子节点 Ready 时父节点仍在装配，延迟创建适配器；业务控制器已经接入则直接复用。
                if (IsInsideTree() && GetParent() is Control host && host.GetNodeOrNull<KeyHintPresenter>("KeyHintPresenter") == null)
                    KeyHintPresenter.Attach(host, KeyOnly, ActionName);
            }).CallDeferred();
    }
    public override void _ExitTree()
    {
        ResetPopScale();
        if (_bindingsSubscribed && GodotObject.IsInstanceValid(_settings)) _settings!.InputBindingsChanged -= RefreshBinding;
        _bindingsSubscribed = false;
        if (Engine.IsEditorHint() && GodotObject.IsInstanceValid(_editorHost))
            RenderingServer.CanvasItemSetSelfModulate(_editorHost!.GetCanvasItem(), _editorHost.SelfModulate);
        _editorHost = null;
    }
    private void SubscribeBindings()
    {
        if (Engine.IsEditorHint()) return;
        if (_bindingsSubscribed) return;
        _settings = GameSettingsManager.Instance;
        if (GodotObject.IsInstanceValid(_settings))
        { _settings!.InputBindingsChanged += RefreshBinding; _bindingsSubscribed = true; }
    }
    public void SetContent(string text, bool onlyKey, string action, Font font, int fontSize,
        Color color, Color outline, int outlineSize, HorizontalAlignment alignment,
        VerticalAlignment vertical, TextServer.AutowrapMode wrap)
    {
        bool changed = _lastText != text || _sourceKeyOnly != onlyKey || _sourceAction != action || _bodyFont != font
            || _sourceFontSize != fontSize || _bodyColor != color || _outlineColor != outline || _outlineSize != outlineSize
            || _alignment != alignment || _vertical != vertical || _wrap != wrap;
        // 来源内容独立于导出配置，绑定 Label 不会覆盖实例保存的样式或编辑器预览参数。
        _sourceText = text; _sourceKeyOnly = onlyKey; _sourceAction = action; _bodyFont = font; _sourceFontSize = fontSize;
        _bodyColor = color; _outlineColor = outline; _outlineSize = outlineSize;
        _alignment = alignment; _vertical = vertical; _wrap = wrap;
        if (changed) RefreshBinding();
    }
    public void RefreshBinding()
    {
        if (_rows == null) return;
        _refreshQueued = false;
        string prompt = _sourceText ?? PromptText;
        bool onlyKey = _sourceText != null ? _sourceKeyOnly : KeyOnly;
        string action = _sourceText != null ? _sourceAction : ActionName;
        _lastText = prompt;
        foreach (Node child in _rows.GetChildren()) { _rows.RemoveChild(child); child.QueueFree(); }
        _badges.Clear(); _contentWidth = 0; RebuildCount++;
        if (prompt.Length == 0) { Reposition(); return; }
        if (onlyKey)
        {
            string key = action.Length > 0 ? ResolveAction(action) : prompt.Trim().Trim('[', ']');
            AddLine(new[] { (key, true) });
        }
        else
        {
            foreach (string line in prompt.Split('\n'))
            {
                var parts = new List<(string Text, bool Key)>(); int offset = 0;
                foreach (Match match in Markers.Matches(line))
                {
                    string key = match.Groups[1].Value;
                    if (key.StartsWith("action:", StringComparison.Ordinal)) key = ResolveAction(key[7..]);
                    else if (key == "{KEY}") key = ResolveAction(action.Length > 0 ? action : "interact");
                    else if (!IsKey(key)) continue;
                    if (key == "?" && action.Length > 0) key = ResolveAction(action);
                    if (match.Index > offset) parts.Add((line[offset..match.Index], false));
                    parts.Add((key, true)); offset = match.Index + match.Length;
                }
                if (offset < line.Length || parts.Count == 0) parts.Add((line[offset..], false));
                AddLine(parts);
            }
        }
        Reposition();
    }
    private static bool IsKey(string value)
    {
        if (KeyHintBadge.GetMouseButton(value) != 0 || value is "?" or "Esc" or "Space" or "Enter") return true;
        if (value.StartsWith("鼠标键", StringComparison.Ordinal) && int.TryParse(value[3..], out int mouse) && mouse > 0) return true;
        return OS.FindKeycodeFromString(value) != Key.None
            || value.Contains('+') && System.Linq.Enumerable.All(value.Split('+'), IsKey);
    }
    private string ResolveAction(string action)
    {
        if (Engine.IsEditorHint()) return string.IsNullOrWhiteSpace(PreviewKey) ? "E" : PreviewKey;
        if (string.IsNullOrWhiteSpace(action) || !InputMap.HasAction(action)) return "?";
        if (GameSettingsManager.Instance is { } settings && settings.GetActionKeyDisplayName(action) is { } display && display != "?") return display;
        if (InputMap.HasAction(action))
            foreach (var input in InputMap.ActionGetEvents(action))
                if (input is InputEventKey key) return OS.GetKeycodeString(key.PhysicalKeycode != Key.None ? key.PhysicalKeycode : key.Keycode);
                else if (input is InputEventMouseButton mouse) return mouse.ButtonIndex switch
                { MouseButton.Left => "鼠标左键", MouseButton.Right => "鼠标右键", MouseButton.Middle => "鼠标中键", _ => mouse.AsText() };
        return "?";
    }
    private Label Body(string text)
    {
        var label = new Label { Text = text, MouseFilter = MouseFilterEnum.Ignore, VerticalAlignment = VerticalAlignment.Center };
        label.AddThemeFontOverride("font", _bodyFont);
        label.AddThemeFontSizeOverride("font_size", BodyFontSize);
        label.AddThemeColorOverride("font_color", _bodyColor);
        label.AddThemeColorOverride("font_outline_color", _outlineColor);
        label.AddThemeColorOverride("font_shadow_color", Colors.Transparent);
        label.AddThemeConstantOverride("outline_size", _outlineSize);
        return label;
    }
    private void AddLine(IEnumerable<(string Text, bool Key)> parts)
    {
        var list = new List<(string Text, bool Key)>(parts);
        if (!list.Exists(p => p.Key))
        {
            var text = Body(string.Concat(list.ConvertAll(p => p.Text)));
            _contentWidth = Mathf.Max(_contentWidth, _bodyFont.GetStringSize(text.Text, HorizontalAlignment.Left, -1, BodyFontSize).X + _outlineSize * 2);
            text.HorizontalAlignment = _alignment; text.AutowrapMode = _wrap;
            _rows.AddChild(text); return;
        }
        var flow = new HFlowContainer { MouseFilter = MouseFilterEnum.Ignore, Alignment = _alignment == HorizontalAlignment.Center
            ? FlowContainer.AlignmentMode.Center : _alignment == HorizontalAlignment.Right ? FlowContainer.AlignmentMode.End : FlowContainer.AlignmentMode.Begin };
        flow.AddThemeConstantOverride("h_separation", Mathf.Max(2, BodyFontSize / 6));
        flow.AddThemeConstantOverride("v_separation", 2);
        _rows.AddChild(flow);
        float width = 0; int count = 0;
        foreach (var part in list)
            if (part.Key)
            {
                var badge = new KeyHintBadge();
                badge.Configure(part.Text, BodyFontSize, EffectivePlateColor, Roughness,
                    GlyphStrokeRatio, KeySize, GlyphFillAlpha, GlyphColor, PlateStyle);
                flow.AddChild(badge); _badges.Add(badge); width += badge.CustomMinimumSize.X; count++;
            }
            else if (part.Text.Length > 0)
            { flow.AddChild(Body(part.Text)); width += _bodyFont.GetStringSize(part.Text, HorizontalAlignment.Left, -1, BodyFontSize).X; count++; }
        _contentWidth = Mathf.Max(_contentWidth, width + Mathf.Max(0, count - 1) * Mathf.Max(2, BodyFontSize / 6));
    }
    private void QueueReposition()
    {
        if (_repositionQueued || !IsInsideTree()) return;
        _repositionQueued = true;
        Callable.From(() =>
        {
            _repositionQueued = false;
            if (GodotObject.IsInstanceValid(this) && IsInsideTree() && !IsQueuedForDeletion()) Reposition();
        }).CallDeferred();
    }
    private void Reposition()
    {
        if (_rows == null) return;
        _rows.Size = new Vector2(Mathf.Max(Size.X, 1), 0);
        float height = _rows.GetCombinedMinimumSize().Y;
        _rows.Position = new Vector2(0, _vertical == VerticalAlignment.Center ? Mathf.Max(0, (Size.Y - height) * .5f)
            : _vertical == VerticalAlignment.Bottom ? Mathf.Max(0, Size.Y - height) : 0);
        var minimum = new Vector2(_wrap == TextServer.AutowrapMode.Off ? _contentWidth : 0, height);
        if (_minimumSize != minimum) { _minimumSize = minimum; UpdateMinimumSize(); }
        PivotOffset = Size * 0.5f; // 弹出动画绕中心缩放
    }
    public override Vector2 _GetMinimumSize() => _minimumSize;
    public float ContentHeight => _rows?.GetCombinedMinimumSize().Y ?? 0;
    public float ContentWidth => _contentWidth;

    public override void _Process(double delta) => UpdateEditorSource();
    private void UpdateEditorSource()
    {
        if (!Engine.IsEditorHint() || GetParent() is not Control host) return;
        string text; HorizontalAlignment horizontal; VerticalAlignment vertical; TextServer.AutowrapMode wrap;
        if (host is Label label)
        { text = label.Text; horizontal = label.HorizontalAlignment; vertical = label.VerticalAlignment; wrap = label.AutowrapMode; }
        else if (host is Button button)
        { text = button.Text; horizontal = button.Alignment; vertical = VerticalAlignment.Center; wrap = TextServer.AutowrapMode.Off; }
        else return;
        _editorHost = host;
        // 只隐藏父控件在渲染服务器中的原文字，不修改会写入场景的 Text/主题/显隐属性。
        RenderingServer.CanvasItemSetSelfModulate(host.GetCanvasItem(), Colors.Transparent);
        SetContent(string.IsNullOrEmpty(text) ? PromptText : text, KeyOnly, ActionName, host.GetThemeFont("font"),
            host.GetThemeFontSize("font_size"), host.GetThemeColor("font_color"), host.GetThemeColor("font_outline_color"),
            host.GetThemeConstant("outline_size"), horizontal, vertical, wrap);
    }
}
