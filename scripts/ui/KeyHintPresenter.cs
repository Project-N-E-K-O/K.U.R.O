using Godot;
using System;

namespace Kuros.UI;

/// <summary>
/// 旧 Label/Button 的显示适配器。保留 Text、节点类型、位置、显隐、信号和鼠标区域，
/// 将原生文字的绘制交给 InteractionKeyHint；不读取或消费输入。
/// </summary>
public partial class KeyHintPresenter : Control
{
    public bool KeyOnly { get; private set; }
    public string ActionName { get; private set; } = "";
    public InteractionKeyHint Display { get; private set; } = null!;
    private Control _host = null!;
    private Color _fontColor, _outlineColor;
    private Color _initialFontColor;
    private TextServer.AutowrapMode _wrap;
    private Vector2 _minimum;
    private bool _visibilitySubscribed;
    private bool _hidePending;
    private bool _hasShown;
    private Node? _displayParent;
    private int _displayIndex, _displayZIndex;
    private Vector4 _displayAnchors, _displayOffsets;
    private Vector2 _displayScale, _displayPivot;
    private float _displayRotation;
    private bool _displayZAsRelative;
    private int _displayLayoutMode;
    private uint _visibilityVersion;
    private Node2D? _exitVisual;
    private PackedScene? _hintScene;
    private Action? _hideCompleted;
    public void SetActionName(string action) { if(ActionName==action) return; ActionName=action; RefreshNow(); }
    /// <summary>只在本次收起真正完成后通知；重新显示或卸载会取消旧回调。</summary>
    public void HideAndNotify(Action completed)
    {
        _hideCompleted=completed;
        if(!_host.IsVisibleInTree() && !_hidePending) { NotifyHidden(); return; }
        _host.Hide();
    }
    private void NotifyHidden() { var callback=_hideCompleted; _hideCompleted=null; callback?.Invoke(); }

    public override void _EnterTree()
    {
        if (!GodotObject.IsInstanceValid(_host)) return;
        SubscribeVisibility();
        Callable.From(OnVisibilityChanged).CallDeferred();
    }

    public static KeyHintPresenter? Attach(Control? host, bool keyOnly = false, string actionName = "", PackedScene? hintScene = null)
    {
        if (!GodotObject.IsInstanceValid(host)) return null;
        if (host is not (Label or Button)) return null;
        if (host!.GetNodeOrNull<KeyHintPresenter>("KeyHintPresenter") is { } existing) return existing;
        var presenter = new KeyHintPresenter { Name = "KeyHintPresenter", KeyOnly = keyOnly, ActionName = actionName, _hintScene = hintScene };
        host.AddChild(presenter);
        return presenter;
    }
    public override void _Ready()
    {
        _host = GetParent<Control>();
        MouseFilter = MouseFilterEnum.Ignore;
        _fontColor = _host.GetThemeColor("font_color");
        _initialFontColor = _fontColor;
        _outlineColor = _host.GetThemeColor("font_outline_color");
        _minimum = _host.CustomMinimumSize;
        if (_host is Label label)
        {
            _wrap = label.AutowrapMode;
            // 不可见的旧文字不参与宽度/多行高度扩张。ClipText 也会裁剪子组件，
            // 因此用原生文字的自动换行+单行上限解除布局约束，实际正文仍由组件负责。
            label.ClipText = false;
            label.AutowrapMode = TextServer.AutowrapMode.WordSmart;
            label.MaxLinesVisible = 1;
        }
        if (_host is Button && KeyOnly)
            foreach (string state in new[] { "normal", "hover", "pressed", "disabled" })
                _host.AddThemeStyleboxOverride(state, new StyleBoxEmpty());
        HideNativeText();
        Display = _host.GetNodeOrNull<InteractionKeyHint>("KeyHintDisplay")!;
        if (Display == null)
        {
            Display = InteractionKeyHint.Create(_hintScene);
            Display.Name = "KeyHintDisplay";
            AddChild(Display);
        }
        SubscribeVisibility();
        OnVisibilityChanged();
        RefreshNow();
    }
    public override void _ExitTree()
    {
        if (_visibilitySubscribed && GodotObject.IsInstanceValid(_host)) _host.VisibilityChanged -= OnVisibilityChanged;
        _visibilitySubscribed = false;
        // 收起动画期间 Display 挂在宿主父级下，场景卸载时避免它成为孤儿
        if (_hidePending && GodotObject.IsInstanceValid(Display)) Display.QueueFree();
        if (GodotObject.IsInstanceValid(_exitVisual)) _exitVisual!.QueueFree();
        _exitVisual = null;
        _displayParent = null;
        _hidePending = false;
        _hasShown = false;
        _hideCompleted=null;
    }
    private void SubscribeVisibility()
    {
        if (_visibilitySubscribed) return;
        _host.VisibilityChanged += OnVisibilityChanged; _visibilitySubscribed = true;
    }
    private void HideNativeText()
    {
        foreach (string color in new[] { "font_color", "font_hover_color", "font_pressed_color", "font_disabled_color",
            "font_focus_color", "font_hover_pressed_color", "font_outline_color", "font_shadow_color" })
            _host.AddThemeColorOverride(color, Colors.Transparent);
    }
    private void OnVisibilityChanged()
    {
        if (_host == null || !GodotObject.IsInstanceValid(_host)) return;
        uint version = _visibilityVersion;

        if (_host.IsVisibleInTree())
        {
            _hideCompleted=null;
            ++_visibilityVersion;
            // 显示（含收起动画途中又被要求显示）：取消挂起隐藏，正常播弹出
            _hasShown = true;
            if (_hidePending) CancelPendingHide();
            SetProcess(true);
            if (GodotObject.IsInstanceValid(Display))
            {
                RefreshNow();
                Display.PlayShowPop();
            }
            return;
        }

        // 宿主自身或任意祖先被隐藏都播收起：显示节点临时挂到"隐藏层之上的可见父级"，
        // 否则挂在隐藏子树里同样渲染不出来（业务侧有的是直接隐藏提示 Label，有的是隐藏整个父容器）。
        if (_hasShown && !_hidePending
            && GodotObject.IsInstanceValid(Display) && Display.EnablePopAnimation && IsInsideTree())
        {
            var parent = FindVisibleReparentTarget();
            if (parent == null || (Display.GetParent() != this && Display.GetParent() != _host))
            {
                SetProcess(false);
                NotifyHidden();
                return;
            }

            version = ++_visibilityVersion;
            _hidePending = true;
            SetProcess(false);
            // 显隐通知可能发生在父节点装配/退出期间，树结构修改留到安全的延迟阶段。
            Callable.From(() =>
            {
                if (!IsInstanceValid(this) || !IsInsideTree() || !GodotObject.IsInstanceValid(Display)
                    || !_hidePending || _visibilityVersion != version || !GodotObject.IsInstanceValid(parent)) return;
                parent = FindVisibleReparentTarget();
                if (parent == null) { _hidePending = false; NotifyHidden(); return; }
                DetachDisplayForHide(parent);
                Display.PlayHidePop(() =>
                {
                    if (!IsInstanceValid(this) || !GodotObject.IsInstanceValid(_host)
                        || !_hidePending || _visibilityVersion != version) return;
                    _hidePending = false;
                    _hasShown = false;
                    ReparentDisplayBack();
                    NotifyHidden();
                });
            }).CallDeferred();
            return;
        }

        SetProcess(false);
        if(!_hidePending) NotifyHidden();
    }

    /// <summary>找到能把 Display 挂出去渲染的父级：跳过宿主链上所有隐藏的 CanvasItem，
    /// 取最外层隐藏节点的父级（没有隐藏节点时就是宿主父级）。</summary>
    private Node? FindVisibleReparentTarget()
    {
        Node? topHidden = null;
        for (Node? node = _host; node != null; node = node.GetParent())
        {
            // 保持原来的渲染画布，不把隐藏页面的提示迁移到另一个 Viewport/CanvasLayer。
            if (node is Viewport or CanvasLayer) break;
            if (node is CanvasItem item && !item.Visible)
                topHidden = node;
        }

        var target = topHidden != null ? topHidden.GetParent() : _host.GetParent();
        return target != null && target.IsInsideTree() ? target : null;
    }

    private void DetachDisplayForHide(Node target)
    {
        _displayParent = Display.GetParent();
        _displayIndex = Display.GetIndex();
        _displayLayoutMode = Display.Get("layout_mode").AsInt32();
        _displayAnchors = new Vector4(Display.AnchorLeft, Display.AnchorTop, Display.AnchorRight, Display.AnchorBottom);
        _displayOffsets = new Vector4(Display.OffsetLeft, Display.OffsetTop, Display.OffsetRight, Display.OffsetBottom);
        _displayScale = Display.Scale; _displayRotation = Display.Rotation; _displayPivot = Display.PivotOffset;
        _displayZIndex = Display.ZIndex; _displayZAsRelative = Display.ZAsRelative;
        var global = Display.GetGlobalTransform();
        var size = Display.Size;
        int z = Display.ZIndex;
        for (Node? node = Display.GetParent(); Display.ZAsRelative && node != null; node = node.GetParent())
        {
            if (node is CanvasLayer or Viewport) break;
            if (node is not CanvasItem item) continue;
            z += item.ZIndex;
            if (!item.ZAsRelative) break;
        }
        // 用 Node2D 保留完整变换，避免 Control.Reparent 仅保留位置造成缩放、旋转或锚点跳变。
        // Container 不会重新排版这个 Node2D，也不会挤动周围控件。
        _exitVisual = new Node2D { Name = "KeyHintExit", ZAsRelative = false, ZIndex = Mathf.Clamp(z, -4096, 4096) };
        // 等待收起回调的弹窗可能已经暂停世界，仅让临时的退场动画继续。
        if (_hideCompleted != null) _exitVisual.ProcessMode = ProcessModeEnum.Always;
        target.AddChild(_exitVisual);
        Display.Reparent(_exitVisual, keepGlobalTransform: false);
        Display.SetAnchorsAndOffsetsPreset(LayoutPreset.TopLeft);
        Display.Size = size; Display.Position = Vector2.Zero;
        Display.PivotOffset = _displayPivot; Display.Scale = _displayScale; Display.Rotation = 0;
        Display.ZIndex = 0; Display.ZAsRelative = true;
        _exitVisual.GlobalTransform = global * Display.GetTransform().AffineInverse();
    }

    private void CancelPendingHide()
    {
        _hidePending = false;
        if (!GodotObject.IsInstanceValid(Display)) return;
        Display.ResetPopScale();
        ReparentDisplayBack();
    }

    private void ReparentDisplayBack()
    {
        if (!GodotObject.IsInstanceValid(Display)) return;
        if (GodotObject.IsInstanceValid(_displayParent))
        {
            Display.Reparent(_displayParent!, keepGlobalTransform: false);
            Display.Set("layout_mode", _displayLayoutMode);
            Display.AnchorLeft = _displayAnchors.X; Display.AnchorTop = _displayAnchors.Y;
            Display.AnchorRight = _displayAnchors.Z; Display.AnchorBottom = _displayAnchors.W;
            Display.OffsetLeft = _displayOffsets.X; Display.OffsetTop = _displayOffsets.Y;
            Display.OffsetRight = _displayOffsets.Z; Display.OffsetBottom = _displayOffsets.W;
            Display.Scale = _displayScale; Display.Rotation = _displayRotation; Display.PivotOffset = _displayPivot;
            Display.ZIndex = _displayZIndex; Display.ZAsRelative = _displayZAsRelative;
            _displayParent!.MoveChild(Display, Mathf.Min(_displayIndex, _displayParent.GetChildCount() - 1));
        }
        if (GodotObject.IsInstanceValid(_exitVisual)) _exitVisual!.QueueFree();
        _exitVisual = null;
        _displayParent = null;
    }
    public override void _Process(double delta) => RefreshNow();
    public void RefreshNow()
    {
        if (!GodotObject.IsInstanceValid(Display)) return;
        string text;
        HorizontalAlignment horizontal; VerticalAlignment vertical;
        if (_host is Label label)
        { text = label.Text; horizontal = label.HorizontalAlignment; vertical = label.VerticalAlignment; }
        else if (_host is Button button)
        { text = button.Text; horizontal = button.Alignment; vertical = VerticalAlignment.Center; }
        else return;
        Color current = _host.GetThemeColor("font_color");
        if (current.A > 0) { _fontColor = current; HideNativeText(); }
        Position = Vector2.Zero; Size = _host.Size;
        Display.Modulate = _host is Button { Disabled: true } ? new Color(1, 1, 1, .45f) : Colors.White;
        // 设置中的冲突标红保留；一般键位仍使用统一白底。
        Display.SetStatusTint(KeyOnly && _fontColor != _initialFontColor ? _fontColor : Colors.White);
        Display.SetContent(text, KeyOnly, ActionName, _host.GetThemeFont("font"), _host.GetThemeFontSize("font_size"),
            _fontColor, _outlineColor, _host.GetThemeConstant("outline_size"), horizontal, vertical, _wrap);
        // 容器中的控件需要为徽章留空间；世界提示保留手工摆放的矩形。
        // 世界控件自行扩张会从左上角移动中心点，与编辑器中子组件居中扩张的结果不同。
        if (_host.GetParent() is Container)
        {
            float height = Mathf.Max(_minimum.Y, Display.ContentHeight);
            float width = _wrap == TextServer.AutowrapMode.Off ? Mathf.Max(_minimum.X, Display.ContentWidth) : _minimum.X;
            var minimum = new Vector2(width, height);
            if (_host.CustomMinimumSize != minimum) _host.CustomMinimumSize = minimum;
        }
    }
}
