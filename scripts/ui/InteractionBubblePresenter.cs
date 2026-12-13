using System;
using System.Collections.Generic;
using Godot;
using Kuros.Core;
using Kuros.Core.Interactions;
using Kuros.Managers;

namespace Kuros.UI;

/// <summary>每个视口一个世界说明会话。只管理所有者/版本、显示和确认分发，不执行业务。</summary>
public partial class InteractionBubblePresenter : Control
{
    public const string ScenePath="res://scenes/ui/components/InteractionBubblePresenter.tscn";
    private static readonly Dictionary<ulong,InteractionBubblePresenter> Instances=new();
    private static ulong _cancelFrame=ulong.MaxValue;
    private static ulong _acceptFrame=ulong.MaxValue;
    public static bool OwnsAccept(Node context) => _acceptFrame==Engine.GetProcessFrames() || For(context)?.Source!=null;
    public IWorldInteractionSource? PinnedSource => _source is {AutoOpenBubble:false} ? _source : null;
    public IWorldInteractionSource? Source => _source;
    public InteractionBubble View => _view;
    public long SessionVersion => _version;
    private InteractionBubble _view=null!;
    private IWorldInteractionSource? _source, _dismissedSource;
    private object? _dismissedIdentity;
    private GameActor? _actor;
    private InteractionBubbleData? _content;
    private long _version;
    private bool _opening, _armed, _submitting;
    private float _refresh;
    private PackedScene? _template;
    private static bool Pressed(GameActor actor,string action) => actor is SamplePlayer player
        ? player.IsActionJustPressedArbitrated(action) : Input.IsActionJustPressed(action);
    public static InteractionBubblePresenter? For(Node context)
        => Instances.TryGetValue(context.GetViewport().GetInstanceId(),out var p) && WorldInteractionFocus.Valid(p) ? p : null;
    public static InteractionBubblePresenter? Ensure(Node context)
        => For(context) ?? UIManager.Instance?.GetInteractionBubble(context.GetViewport());
    public bool OwnsAction(string action) => _source!=null && _source.ActionName==action;
    public bool Owns(IWorldInteractionSource source) => ReferenceEquals(_source,source);
    public static bool IsPointerOverAny
    {
        get { foreach(var p in Instances.Values) if(WorldInteractionFocus.Valid(p) && p._view.IsPointerOver) return true; return false; }
    }
    public override void _Ready()
    {
        MouseFilter=MouseFilterEnum.Ignore; ProcessMode=ProcessModeEnum.Always; ProcessPriority=100;
        Instances[GetViewport().GetInstanceId()]=this;
        _view=GetNode<InteractionBubble>("View"); BindView();
    }
    private void BindView()
    {
        _view.ConfirmRequested+=version=>TryConfirm(version);
    }
    private bool ValidSession() => _source!=null && WorldInteractionFocus.Valid(_source.InteractionNode)
        && WorldInteractionFocus.Valid(_actor) && !WorldInteractionFocus.Suspended(this) && IsVisibleInTree()
        && _source.IsInteractionAvailable(_actor!) && _source.HasInteractionBubble(_actor!)
        && ReferenceEquals(WorldInteractionFocus.Resolve(_actor!),_source);

    public bool Open(IWorldInteractionSource source, GameActor actor)
    {
        if(!WorldInteractionFocus.Valid(source.InteractionNode) || !source.IsInteractionAvailable(actor)
            || !source.HasInteractionBubble(actor) || WorldInteractionFocus.Suspended(this)
            || !ReferenceEquals(WorldInteractionFocus.Resolve(actor),source)) return false;
        if(Owns(source) && _actor==actor) return true;
        Close();
        if(_template!=source.BubbleScene)
        {
            _template=source.BubbleScene;
            RemoveChild(_view); _view.QueueFree();
            _view=(_template ?? GD.Load<PackedScene>("res://scenes/ui/components/InteractionBubble.tscn")).Instantiate<InteractionBubble>();
            _view.Name="View"; AddChild(_view); BindView();
        }
        _source=source; _actor=actor; _opening=true; _armed=false; _submitting=false; _refresh=0;
        _content=source.DescribeBubble(actor);
        long version=++_version;
        WorldInteractionFocus.Consume(source.ActionName);
        source.RetractWorldHint(()=>
        {
            if(!WorldInteractionFocus.Valid(this) || version!=_version || !ValidSession()) return;
            _view.SetContent(_content!,version,source.ActionName); _view.FollowAnchor(source.BubbleAnchor); _view.Open(); _opening=false;
        });
        return true;
    }
    public void Close(bool immediate=false)
    {
        ++_version; _source=null; _actor=null; _content=null; _opening=false; _armed=false; _submitting=false;
        if(GodotObject.IsInstanceValid(_view)) _view.Close(immediate);
    }
    public void Dismiss()
    {
        if(_source==null) return;
        _dismissedSource=_source; _dismissedIdentity=_content?.Identity;
        WorldInteractionFocus.Consume(_source.ActionName); Close();
    }
    public static bool TryDismissFor(Node context)
    {
        if(_cancelFrame==Engine.GetProcessFrames()) return true;
        var p=For(context);
        if(p?._source==null || WorldInteractionFocus.Suspended(context)) return false;
        p.Dismiss(); _cancelFrame=Engine.GetProcessFrames(); return true;
    }
    public override void _Input(InputEvent e)
    {
        if(e is InputEventKey {Echo:true}) return;
        if(e.IsActionPressed("ui_cancel") && TryDismissFor(this)) GetViewport().SetInputAsHandled();
        else if(e.IsActionPressed("ui_accept") && _source!=null)
        {
            // 仅阻止战斗菜单误用同帧确认；世界气泡只由来源ActionName或鼠标确认。
            // 不消费ui_accept，让与其重叠的冲刺等玩法动作继续接收输入。
            _acceptFrame=Engine.GetProcessFrames();
        }
    }
    public bool TryConfirm(long version)
    {
        if(version!=_version || !_armed || _opening || !_view.IsOpen || _submitting || !ValidSession() || _content==null || !_content.ShowAction) return false;
        var source=_source!; var actor=_actor!;
        if(WorldInteractionFocus.IsConsumed(source.ActionName)) return false;
        WorldInteractionFocus.Consume(source.ActionName);
        var latest=source.DescribeBubble(actor);
        if(!latest.CanConfirm) { _content=latest; _view.SetContent(latest,_version,source.ActionName); return false; }
        // 预览之后业务要求变化时，先刷新让玩家看见，不用旧内容确认新要求。
        if(latest.Identity!=_content.Identity || latest.Description!=_content.Description)
        { _armed=false; _content=latest; ++_version; _view.SetContent(latest,_version,source.ActionName); return false; }
        _submitting=true; _view.SetConfirmationEnabled(false);
        bool accepted;
        try { accepted=source.ConfirmBubble(actor,_content); }
        catch(Exception error) { GD.PushWarning($"[InteractionBubble] {error.Message}"); accepted=false; }
        _submitting=false;
        if(accepted || !ValidSession()) { Close(); return accepted; }
        _content=source.DescribeBubble(actor); _view.SetContent(_content,_version,source.ActionName);
        return false;
    }
    public override void _Process(double delta)
    {
        if(_source!=null)
        {
            if(!ValidSession()) { Close(); return; }
            var actor=_actor!; var source=_source;
            if(!_armed && !Input.IsActionPressed(source.ActionName)
                && !Pressed(actor,source.ActionName)) _armed=true;
            _refresh-=(float)delta;
            if(_refresh<=0 && !_opening)
            {
                _refresh=.2f; var next=source.DescribeBubble(actor);
                if(next.Identity!=_content?.Identity) { ++_version; _armed=false; }
                _content=next; _view.SetContent(_content,_version,source.ActionName);
            }
            var anchor=source.BubbleAnchor;
            if(WorldInteractionFocus.Valid(anchor)) _view.FollowAnchor(anchor);
            if(!_opening) _view.SetConfirmationEnabled(_armed && _view.IsOpen && _content?.CanConfirm==true && !_submitting);
            if(_armed && Pressed(actor,source.ActionName)) TryConfirm(_version);
            return;
        }
        if(WorldInteractionFocus.Suspended(this) || !IsVisibleInTree()) return;
        GameActor? player=null;
        foreach(var node in GetTree().GetNodesInGroup(WorldInteractionFocus.Group))
            if(node.GetViewport()==GetViewport() && node is IWorldInteractionSource s && s.FindInteractionPlayer() is {} p) { player=p; break; }
        var focus=player==null?null:WorldInteractionFocus.Resolve(player);
        if(focus==null) { _dismissedSource=null; _dismissedIdentity=null; return; }
        if(!ReferenceEquals(focus,_dismissedSource)) { _dismissedSource=null; _dismissedIdentity=null; }
        if(!focus.AutoOpenBubble || !focus.HasInteractionBubble(player!)) return;
        var identity=focus.DescribeBubble(player!).Identity;
        bool suppressed=ReferenceEquals(focus,_dismissedSource) && identity==_dismissedIdentity;
        if(!suppressed || Pressed(player!,focus.ActionName)) Open(focus,player!);
    }
    public override void _ExitTree()
    {
        if(Instances.TryGetValue(GetViewport().GetInstanceId(),out var p) && p==this) Instances.Remove(GetViewport().GetInstanceId());
        Close(true);
    }
}
