using System;
using Godot;
using Kuros.Core.Interactions;

namespace Kuros.UI;

/// <summary>独立说明视图，复用Dialogic背景Shader；不订阅Dialogic，不读取世界输入或发奖。</summary>
[GlobalClass]
public partial class InteractionBubble : Control
{
    [Export(PropertyHint.Range,"220,900,10")] public float MaximumWidth { get; set; } = 420;
    [Export(PropertyHint.Range,"12,64,1")] public int FontSize { get; set; } = 22;
    [Export] public Vector2 ScreenOffset { get; set; } = new(0,-80);
    /// <summary>本体跟随速度：越小拖拽拉伸越明显；0立即跟随，默认5接近Dialogic。</summary>
    [Export(PropertyHint.Range,"0,30,.1")] public float FollowSpeed { get; set; } = 5;
    [Export] public Color BubbleColor { get; set; } = Colors.White;
    [Export(PropertyHint.Range,"8,120,1")] public float TailWidth { get; set; } = 48;
    /// <summary>尾巴弯曲系数：0为直线，0.6为原有效果，1为更明显的弯曲。</summary>
    [Export(PropertyHint.Range,"0,1,.01")] public float TailCurvature { get; set; } = .6f;
    [Export(PropertyHint.Range,"0,1,.01")] public float OpenSeconds { get; set; } = .18f;
    [Export(PropertyHint.Range,"0,1,.01")] public float CloseSeconds { get; set; } = .15f;
    public event Action<long>? ConfirmRequested;
    public event Action? Opened;
    public bool IsOpen { get; private set; }
    public Button ConfirmButton { get; private set; } = null!;
    private Control _body = null!;
    private CanvasGroup _surface = null!;
    private ColorRect _background = null!;
    private Line2D _tail = null!;
    private Label _title = null!, _reason = null!;
    private Control _actions = null!;
    private int _titleOutlineSize;
    private int _reasonFontSize;
    private Color _titleOutlineColor;
    private RichTextLabel _description = null!;
    private Tween? _tween;
    private long _version;
    private InteractionBubbleData? _data;
    protected object? ContentIdentity => _data?.Identity;
    private Vector2 _anchor;
    private Vector2 _targetPosition;
    private bool _hasPlacement;
    private WeakReference<Node2D>? _anchorNode;
    private readonly Curve2D _tailCurve = new();
    public bool IsPointerOver => IsVisibleInTree() && _body.GetGlobalRect().HasPoint(GetGlobalMousePosition());

    public override void _Ready()
    {
        MouseFilter = MouseFilterEnum.Ignore;
        _surface=GetNode<CanvasGroup>("Surface");
        _body = GetNode<Control>("Body"); _tail = GetNode<Line2D>("Surface/Tail");
        _background = GetNode<ColorRect>("Surface/Background");
        _background.Material = (Material)_background.Material.Duplicate();
        _title = _body.GetNode<Label>("Rows/Title"); _description = _body.GetNode<RichTextLabel>("Rows/Description");
        _reason = _body.GetNode<Label>("Rows/Reason");
        ConfirmButton = _body.GetNode<Button>("Rows/Actions/Confirm");
        _actions = ConfirmButton.GetParent<Control>();
        _titleOutlineSize = _title.GetThemeConstant("outline_size");
        _titleOutlineColor = _title.GetThemeColor("font_outline_color");
        _reasonFontSize = _reason.GetThemeFontSize("font_size");
        // 键盘/手柄由Presenter按实际交互动作处理；Button仅承担鼠标点击，避免ui_accept旁路。
        ConfirmButton.FocusMode = FocusModeEnum.None;
        ConfirmButton.ActionMode = BaseButton.ActionModeEnum.Press;
        ConfirmButton.Pressed += () => ConfirmRequested?.Invoke(_version);
        _tailCurve.AddPoint(Vector2.Zero);
        _tailCurve.AddPoint(Vector2.Zero);
        Hide();
    }

    public void SetContent(InteractionBubbleData data, long version, string? action = null)
    {
        _version = version;
        if (_data != data)
        {
            _data = data; _title.Text = data.Title; _description.Text = data.Description;
            _description.Visible = data.Description.Length > 0;
            _reason.Text = data.Reason; _reason.Visible = data.Reason.Length > 0;
            // 只读短提示优先保持单行；正常交互的锁定原因仍使用场景字号及自动换行。
            int reasonSize = _reasonFontSize;
            if(!data.ShowAction && data.Reason.Length > 0)
            {
                float textWidth = _reason.GetThemeFont("font").GetStringSize(data.Reason,fontSize:_reasonFontSize).X;
                reasonSize = Math.Max(12,(int)Math.Floor(_reasonFontSize*Mathf.Min(1,(MaximumWidth-40)/Mathf.Max(1,textWidth))));
            }
            _reason.AddThemeFontSizeOverride("font_size",reasonSize);
            _actions.Visible = data.ShowAction;
            _title.AddThemeFontSizeOverride("font_size",FontSize+(data.EmphasizeTitle ? 8 : 3));
            _title.AddThemeConstantOverride("outline_size",data.EmphasizeTitle ? Math.Max(1,_titleOutlineSize) : _titleOutlineSize);
            _title.AddThemeColorOverride("font_outline_color",data.EmphasizeTitle ? _title.GetThemeColor("font_color") : _titleOutlineColor);
            _description.AddThemeFontSizeOverride("normal_font_size",FontSize);
        }
        bool keyButton=ConfirmButton is InteractionKeyButton;
        if(ConfirmButton is InteractionKeyButton key && action!=null) key.ActionName=action;
        string buttonText=keyButton ? "" : data.ActionText;
        if(ConfirmButton.Text!=buttonText) ConfirmButton.Text=buttonText;
        ConfirmButton.AccessibilityName=data.ActionText;
        SetConfirmationEnabled(data.CanConfirm && IsOpen);
        LayoutAt(_anchor);
    }
    public void SetConfirmationEnabled(bool enabled) => ConfirmButton.Disabled = !enabled || _data?.ShowAction==false;
    public virtual void Open()
    {
        _tween?.Kill(); IsOpen = false; Show();
        _body.PivotOffset = _body.Size*.5f; SetBodyScale(Vector2.One*.3f);
        _body.Modulate = Colors.White;
        _surface.SelfModulate=Colors.White;
        Modulate=Colors.White;
        _tween = CreateTween();
        _tween.TweenMethod(Callable.From<Vector2>(SetBodyScale),_body.Scale,Vector2.One,Math.Max(.001,OpenSeconds)).SetTrans(Tween.TransitionType.Back).SetEase(Tween.EaseType.Out);
        _tween.TweenCallback(Callable.From(()=>{ IsOpen=true; Opened?.Invoke(); }));
    }
    // 确认会话已结束。子视图可让结果停留一段时间，仍由原退出动画统一处理中断。
    protected virtual double BeginClosing() => 0;
    public void Close(bool immediate=false)
    {
        double hold = IsOpen ? Math.Max(0, BeginClosing()) : 0;
        _tween?.Kill(); IsOpen=false; SetConfirmationEnabled(false);
        if (immediate || !IsVisibleInTree()) { FinishClosing(); return; }
        _tween=CreateTween().SetParallel();
        if (hold > 0)
        {
            _tween.TweenInterval(hold);
            _tween.Chain();
        }
        _tween.TweenMethod(Callable.From<Vector2>(SetBodyScale),_body.Scale,Vector2.One*.3f,Math.Max(.001,CloseSeconds));
        _tween.TweenProperty(_surface,"self_modulate:a",0f,Math.Max(.001,CloseSeconds));
        _tween.TweenProperty(_body,"modulate:a",0f,Math.Max(.001,CloseSeconds));
        _tween.Chain().TweenCallback(Callable.From(FinishClosing));
    }
    /// <summary>只保留视觉锚点的弱引用；业务会话关闭后，退出动画仍可跟随相机。</summary>
    public void FollowAnchor(Node2D anchor)
    {
        if(_anchorNode!=null && _anchorNode.TryGetTarget(out var current) && ReferenceEquals(current,anchor)) return;
        _hasPlacement=false; // 新来源先就位，不把旧商品/房间的气泡拖向新来源。
        _anchorNode=new WeakReference<Node2D>(anchor);
        LayoutAt(anchor.GetGlobalTransformWithCanvas().Origin);
    }
    public override void _Process(double delta)
    {
        if(!IsVisibleInTree()) return;
        if(_anchorNode!=null && _anchorNode.TryGetTarget(out var anchor) && GodotObject.IsInstanceValid(anchor)
            && anchor.IsInsideTree() && !anchor.IsQueuedForDeletion()) LayoutAt(anchor.GetGlobalTransformWithCanvas().Origin);
        float weight=FollowSpeed<=0 ? 1 : 1-Mathf.Exp(-FollowSpeed*(float)delta);
        _body.Position=ClampPosition(_body.Position.Lerp(_targetPosition,weight));
        UpdateSurface(); // 退出动画也继续追踪；来源销毁时沿最后有效位置收起。
    }
    private void SetBodyScale(Vector2 scale)
    {
        _body.Scale=scale;
        UpdateSurface(); // Tween在_Process之后推进；同一次缩放中更新，避免尾巴晚一帧。
    }
    private void FinishClosing() { Hide(); _anchorNode=null; _hasPlacement=false; }
    public void LayoutAt(Vector2 anchor)
    {
        _anchor=anchor;
        var rows=_body.GetNode<VBoxContainer>("Rows");
        rows.Size=new Vector2(MaximumWidth-40,0);
        var size=new Vector2(MaximumWidth,Mathf.Max(100,rows.GetCombinedMinimumSize().Y+40));
        _body.Size=size; _background.Size=size;
        var desired=anchor+ScreenOffset-new Vector2(size.X*.5f,size.Y);
        _targetPosition=ClampPosition(desired);
        if(!_hasPlacement || !IsVisibleInTree() || FollowSpeed<=0)
        { _body.Position=_targetPosition; _hasPlacement=true; }
        else _body.Position=ClampPosition(_body.Position);
        _body.PivotOffset=size*.5f;
        ((ShaderMaterial)_background.Material).SetShaderParameter("box_size",size);
        _background.Color=BubbleColor; _tail.DefaultColor=BubbleColor;
        UpdateSurface();
    }
    private Vector2 ClampPosition(Vector2 position)
    {
        var bounds=GetViewportRect().Size;
        return new Vector2(Mathf.Clamp(position.X,12,Mathf.Max(12,bounds.X-_body.Size.X-12)),
            Mathf.Clamp(position.Y,12,Mathf.Max(12,bounds.Y-_body.Size.Y-12)));
    }
    private void UpdateSurface()
    {
        // 仅纸面与尾巴合成，文字/按键在外层绘制，避免嵌套CanvasGroup吞掉字形遮罩。
        var transform=_surface.GetGlobalTransformWithCanvas().AffineInverse()*_body.GetGlobalTransformWithCanvas();
        _background.Position=transform.Origin;
        _background.PivotOffset=Vector2.Zero;
        _background.Rotation=transform.Rotation;
        _background.Scale=transform.Scale;
        UpdateTail();
    }
    private void UpdateTail()
    {
        var toTail=_tail.GetGlobalTransformWithCanvas().AffineInverse();
        var bodyTransform=_body.GetGlobalTransformWithCanvas();
        var center=_body.Size*.5f;
        var localTarget=bodyTransform.AffineInverse()*_anchor;
        var direction=localTarget-center;
        var half=new Vector2(Mathf.Max(1,center.X-20),Mathf.Max(1,center.Y-20));
        float ratioX=Mathf.Abs(direction.X)/half.X,ratioY=Mathf.Abs(direction.Y)/half.Y;
        // 根部沿朝向目标的一侧滑动，保持在背景内部；拉伸时不再固定在底边正中。
        var root=center+direction/Mathf.Max(1,Mathf.Max(ratioX,ratioY));
        float maxRatio=Mathf.Max(.0001f,Mathf.Max(ratioX,ratioY));
        // 接近角落时连续混合两个方向，避免从底边切换侧边时曲线突然翻转。
        var normal=new Vector2(Mathf.Sign(direction.X)*Mathf.Pow(ratioX/maxRatio,4),
            Mathf.Sign(direction.Y)*Mathf.Pow(ratioY/maxRatio,4)).Normalized();
        var start=toTail*bodyTransform*root;
        var end=toTail*_anchor;
        var outward=(toTail*bodyTransform).BasisXform(normal).Normalized();
        _tailCurve.SetPointPosition(0,start);
        _tailCurve.SetPointOut(0,outward*start.DistanceTo(end)*Mathf.Clamp(TailCurvature,0,1));
        _tailCurve.SetPointPosition(1,end);
        _tail.Points=_tailCurve.Tessellate();
        _tail.Visible=!new Rect2(Vector2.Zero,_body.Size).HasPoint(localTarget);
        _tail.Width=TailWidth*Mathf.Min(Mathf.Abs(_body.Scale.X),Mathf.Abs(_body.Scale.Y));
    }
    public override void _ExitTree() { _tween?.Kill(); _anchorNode=null; }
}
