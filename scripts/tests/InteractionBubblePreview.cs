using Godot;
using System.Linq;
using Kuros.Core.Interactions;
using Kuros.UI;
using Kuros.Fx;

/// <summary>F6纯显示预览，不创建挑战、库存或奖励，不启动Dialogic。</summary>
public partial class InteractionBubblePreview : Control
{
    private InteractionBubble _bubble=null!;
    private int _clicks;
    private Vector2 _previewAnchor;
    private bool _capturing;
    public override void _EnterTree()
    {
        if(GetNodeOrNull<EnemyStageWarmer>("/root/EnemyStageWarmer") is {} e) e.EnemySceneDirs=new();
        if(GetNodeOrNull<ParticleEffectWarmer>("/root/ParticleEffectWarmer") is {} p) p.ScenesToWarm=new();
    }
    public override void _Ready()
    {
        _bubble=GetNode<InteractionBubble>("Bubble");
        _bubble.Opened+=()=>_bubble.SetConfirmationEnabled(true);
        _bubble.ConfirmRequested+=_=>{_clicks++;Refresh();};
        _previewAnchor=GetViewportRect().Size*new Vector2(.5f,.8f);
        _capturing=OS.GetCmdlineUserArgs().Contains("--capture");
        if(!_capturing)
        {
            var help=new Label{Text="按住鼠标右键移动尾尖，松开观察本体追上；Follow Speed越小，拉伸越明显。",Position=new Vector2(24,24),MouseFilter=MouseFilterEnum.Ignore};
            AddChild(help);
        }
        Refresh();_bubble.LayoutAt(_previewAnchor);_bubble.Open();
        if(_capturing) Capture();
    }
    private async void Capture()
    {
        _bubble.ScreenOffset=new Vector2(160,-80); // 与Dialogic示例一致，观察右上方本体与左下方尾尖的拉伸。
        await ToSignal(GetTree().CreateTimer(.6),SceneTreeTimer.SignalName.Timeout);
        var point=_bubble.ConfirmButton.GetGlobalRect().GetCenter();
        GetViewport().PushInput(new InputEventMouseButton{Position=point,GlobalPosition=point,ButtonIndex=MouseButton.Left,Pressed=true});
        GetViewport().PushInput(new InputEventMouseButton{Position=point,GlobalPosition=point,ButtonIndex=MouseButton.Left,Pressed=false});
        await ToSignal(RenderingServer.Singleton,RenderingServer.SignalName.FramePostDraw);
        DirAccess.MakeDirRecursiveAbsolute(ProjectSettings.GlobalizePath("res://.godot/interaction-bubble-check"));
        var rendered=GetViewport().GetTexture().GetImage();
        rendered.SavePng("res://.godot/interaction-bubble-check/preview.png");
        var rect=_bubble.ConfirmButton.GetGlobalRect();
        bool clearCorners=new[]{rect.Position+new Vector2(3,3),new Vector2(rect.End.X-3,rect.Position.Y+3),
            rect.End-new Vector2(3,3),new Vector2(rect.Position.X+3,rect.End.Y-3)}.All(p=>
            {var c=rendered.GetPixel(Mathf.RoundToInt(p.X),Mathf.RoundToInt(p.Y));return c.R>.85f&&c.G>.85f&&c.B>.85f;});
        _previewAnchor+=new Vector2(-360,0);
        await ToSignal(GetTree().CreateTimer(.06),SceneTreeTimer.SignalName.Timeout);
        await ToSignal(RenderingServer.Singleton,RenderingServer.SignalName.FramePostDraw);
        GetViewport().GetTexture().GetImage().SavePng("res://.godot/interaction-bubble-check/stretched.png");
        await ToSignal(GetTree().CreateTimer(.7),SceneTreeTimer.SignalName.Timeout);
        await ToSignal(RenderingServer.Singleton,RenderingServer.SignalName.FramePostDraw);
        GetViewport().GetTexture().GetImage().SavePng("res://.godot/interaction-bubble-check/settled.png");
        _bubble.CloseSeconds=.6f;_bubble.Close();
        await ToSignal(GetTree().CreateTimer(.2),SceneTreeTimer.SignalName.Timeout);
        await ToSignal(RenderingServer.Singleton,RenderingServer.SignalName.FramePostDraw);
        GetViewport().GetTexture().GetImage().SavePng("res://.godot/interaction-bubble-check/closing.png");
        _bubble.SetContent(new("哎呀，出错了","","",false,
            "无论出现什么问题，有可能是我们的错误，无法重试",ShowAction:false,EmphasizeTitle:true),2);
        _bubble.Open();
        await ToSignal(GetTree().CreateTimer(.6),SceneTreeTimer.SignalName.Timeout);
        await ToSignal(RenderingServer.Singleton,RenderingServer.SignalName.FramePostDraw);
        GetViewport().GetTexture().GetImage().SavePng("res://.godot/interaction-bubble-check/failure.png");
        GD.Print($"[InteractionBubblePreview] rendered clicks={_clicks}, badge corners clear={clearCorners}");GetTree().Quit(_clicks==1&&clearCorners?0:1);
    }
    private void Refresh() => _bubble.SetContent(new("限伤清场 / 家具保护",
        "限伤清场：受到实际伤害不超过3次。\n家具保护：清场时至少保留17件家具。\n\n确认按钮响应次数："+_clicks,"开始",true),1);
    public override void _Process(double delta)
    {
        if(!_capturing && Input.IsMouseButtonPressed(MouseButton.Right)) _previewAnchor=GetGlobalMousePosition();
        _bubble.LayoutAt(_previewAnchor);
    }
    public override void _UnhandledInput(InputEvent e)
    { if(e.IsActionPressed("interact")) {Refresh();_bubble.Open();} }
}
