#if DEBUG
using Godot;
using System;
using System.Collections.Generic;
using System.Linq;
using Kuros.Managers;
using Kuros.Companions;
using Kuros.Environments;
using Kuros.Systems.AI;
using Kuros.Systems.Cutscene;

public partial class DebugPanel
{
    private readonly PanelContainer _root = new();
    private readonly VBoxContainer _body = new();
    private SpinBox _moveInput = null!;
    private KillProgressAscendController? _ascend;
    private KillProgressPhase? _ascendPhase;
    private readonly Label _ascendStatus = new() { ClipText=true };
    private SpinBox _killGoal = null!;
    private HBoxContainer _ascendActions = null!;
    private readonly Label _status = new() { ClipText=true, CustomMinimumSize=new(0,54) };
    private readonly Label _message = new() { Text="星星、技能、战绩直接写入当前存档", ClipText=true };
    private readonly OptionButton _cards = new() { ClipText=true };
    private readonly OptionButton _floors = new() { ClipText=true };
    private readonly Dictionary<string,Button> _keys = new();
    private readonly ConfigFile _config = new();
    private const string ConfigPath="user://debug_keys.cfg";
    private string? _capture;
    private const string Prefix="kuro_debug_";
    private void Info(string value) => _message.Text=value;

    public override void _Ready()
    {
        AddChild(_scanner);
        AddChild(_root);
        _root.Hide();
        _root.SetAnchorsPreset(Control.LayoutPreset.RightWide);
        _root.OffsetLeft=-466; _root.OffsetRight=-12; _root.OffsetTop=12; _root.OffsetBottom=-12;
        var surface = new StyleBoxFlat { BgColor=new Color("121b2dfa"), BorderColor=new Color("3a5368") };
        surface.SetCornerRadiusAll(14); surface.SetBorderWidthAll(2);
        foreach (var side in Enum.GetValues<Side>()) surface.SetContentMargin(side,16);
        _root.AddThemeStyleboxOverride("panel",surface);
        var column = new VBoxContainer();
        _root.AddChild(column);
        var title = new HBoxContainer();
        column.AddChild(title);
        var heading = new Label {Text="KURO   /   运行调试", SizeFlagsHorizontal=Control.SizeFlags.ExpandFill};
        heading.AddThemeFontSizeOverride("font_size",23);
        title.AddChild(heading);
        ButtonFor(title,"关闭",()=>Execute("panel")).SizeFlagsHorizontal=Control.SizeFlags.ShrinkEnd;
        column.AddChild(_status);
        _message.Modulate=new Color("ffcf84");
        column.AddChild(_message);
        var scroll=new ScrollContainer { HorizontalScrollMode=ScrollContainer.ScrollMode.Disabled, SizeFlagsVertical=Control.SizeFlags.ExpandFill };
        column.AddChild(scroll);
        scroll.AddChild(_body);
        _body.SizeFlagsHorizontal=Control.SizeFlags.ExpandFill;
        _body.AddThemeConstantOverride("separation",7);
        Band("01    快速验证");
        Pair("快速通关","quick","恢复临时参数","reset");
        Pair("清本房普通怪","clear","精英 / Boss  −25%","quarter");
        _body.AddChild(_ascendStatus);
        _killGoal=Number("到站击杀阈值",0,500,1,0,_=>ChangeAscend(AscendAction.SetGoal));
        _ascendActions=Row();
        ButtonFor(_ascendActions,"进度 +1",()=>WithPlayer(_=>ChangeAscend(AscendAction.AddOne)));
        ButtonFor(_ascendActions,"补满进度",()=>WithPlayer(_=>ChangeAscend(AscendAction.Fill)));
        ButtonFor(_ascendActions,"恢复阈值",()=>WithPlayer(_=>ChangeAscend(AscendAction.RestoreGoal)));
        RefreshAscend();
        Band("02    玩家与镜头");
        Number("当前生命",1,999999,1,120,v=>_player!.RestoreHealth((int)v));
        Number("生命上限并回满",1,999999,1,QuickHealth,v=>{ _hp=(int)v; ApplyPlayer(); });
        Number("当前攻击力",0,999999,1,10,v=>{
            _originalAttack ??= _player!.AttackDamage;
            _player!.AttackDamage=(float)v;
        });
        Number("玩家伤害倍率",.01,10000,.01,QuickDamage,v=>_player!.TestPower=_power=(float)v);
        _moveInput=Number("玩家移速倍率",.1,10,.05,_moveMultiplier,v=>_player!.TestMoveMultiplier=_moveMultiplier=(float)v);
        Number("固定缩放",.01,5,.01,QuickZoom,v=>{ _zoom=(float)v; _zones?.OverrideZoom(_zoom); });
        var row=Row();
        ButtonFor(row,"区域默认缩放",()=>{_zoom=null;_zones?.OverrideZoom(null);});
        ButtonFor(row,"切换无敌",()=>WithPlayer(p=>{p.TestInvincible=_invincible=!_invincible; Info(_invincible?"无敌开启":"无敌关闭");}));
        ButtonFor(row,"回满",()=>WithPlayer(p=>p.RestoreHealth(p.MaxHealth)));
        Band("03    Yui   /   当前存档");
        row=Row();
        foreach (var n in new[]{1,10,50})
            ButtonFor(row,$"★ +{n}",()=>WithPlayer(p=>Info(Stars(n)?"星星已保存":"未保存，请检查当前存档")));
        ButtonFor(row,"技能管理",()=>Execute("skills"));
        Band("04    构筑与楼层");
        Pair("触发选卡","build","激活隐藏楼层","hidden");
        Pick(_cards,"获得构筑", i=>WithPlayer(p=>Info(BuildSelectionManager.Instance?.DebugPick(p,i)==true?"已应用构筑":"构筑不可用")));
        Pick(_floors,"前往楼层",i=>WithPlayer(p=>Info(Session?.DebugStage(false,i)==true?"已请求切换":"当前无法切换")));
        Pair("循环切层","stage","扫描掉落","drops");
        row=Row();
        ButtonFor(row,"金币 +100",()=>WithPlayer(p=>p.AddGold(100)));
        ButtonFor(row,"经验 +100",()=>WithPlayer(p=>p.AddScore(100)));
        ButtonFor(row,"Yui 台词",()=>Execute("hint"));
        Band("05    诊断视图");
        row=Row();
        ButtonFor(row,"本房敌人状态",()=>WithPlayer(p=>{
            var enemies=RoomEnemies(p);
            bool show=enemies.Any(e=>!e.EnableStateDebugOverlay);
            foreach (var enemy in enemies) enemy.ShowTestState(show);
            Info($"已更新 {enemies.Length} 个目标");
        }));
        ButtonFor(row,"附近生成控制台",()=>WithPlayer(p=>{
            var console=Unique<Kuros.Environments.EnemySpawnConsole>("debug_spawn_console", c=>
                c.GetWorld2D()==p.GetWorld2D() && Kuros.Scenes.RoomScope2D.TryResolve(p,out var room) &&
                Kuros.Scenes.RoomScope2D.TryResolve(c,out var scope) && room==scope);
            if (console?.DebugOpen(p)==true) _root.Hide();
            else Info("请靠近本房可交互的生成控制台");
        }));
        row=Row();
        ButtonFor(row,"同伴状态",()=>Toggle<P2DebugPanel>());
        ButtonFor(row,"AI 输入",()=>Toggle<GameStateDebugPanel>());
        ButtonFor(row,"AI 输出",()=>Toggle<AiOutputDebugPanel>());
        Band("06    快捷键   /   点击键名改绑");
        _config.Load(ConfigPath);
        var names=new Dictionary<string,string>{
            ["panel"]="调试栏",["clear"]="清本房普通怪",["quarter"]="精英和 Boss 扣血",["build"]="构筑选卡",
            ["stage"]="循环切层",["cycle"]="循环切层备用",["hidden"]="开放隐藏层",["hint"]="Yui 台词",["drops"]="扫描掉落"
        };
        foreach (var (id,label) in names)
        {
            row=Row();
            row.AddChild(new Label {Text=label,CustomMinimumSize=new(175,0)});
            _keys[id]=ButtonFor(row,"",()=>{_capture=id; Info("按下新键 · 取消键退出录入");});
            ButtonFor(row,"解绑",()=>Bind(id,Key.None,true));
            var value=Bindings.GetValueOrDefault(id,"");
            var key=long.TryParse(value,out long number)?(Key)number:OS.FindKeycodeFromString(value);
            Bind(id,(Key)_config.GetValue("keys",id,(long)key).AsInt64(),false);
        }
        GetTree().SceneChanged += SceneChanged;
    }

    private void SceneChanged()
    {
        _capture=null;
        BindWorld();
        if (_root.Visible) PopulateChoices();
    }

    public override void _ExitTree()
    {
        GetTree().SceneChanged -= SceneChanged;
        if (Live(_player)) ReleasePlayer(_player!);
        if (Live(_zones)) _zones!.OverrideZoom(null);
        foreach (var id in _keys.Keys) InputMap.EraseAction(Prefix+id);
    }

    private void RefreshAscend()
    {
        var target=AscendInRoom();
        var phase=target?.CurrentPhase;
        if (target!=_ascend || phase!=_ascendPhase)
        {
            _ascend=target;
            _ascendPhase=phase;
            _killGoal.Value=phase?.TotalKillsForFull ?? 0;
        }
        _ascendStatus.Visible=target!=null;
        _killGoal.GetParent<Control>().Visible=_ascendActions.Visible=target?.CanDebugProgress==true;
        if (target==null || phase==null) return;
        var state=target.AllPhasesDone ? "已结束" : target.HasArrived ? "已满" : $"{target.Progress:P0}";
        _ascendStatus.Text=$"升降平台  第 {target.CurrentPhaseIndex+1}/{target.PhaseCount} 段    击杀 {target.KillCount}/{phase.TotalKillsForFull}    {state}";
    }

    private void WithPlayer(Action<SamplePlayer> action)
    {
        BindWorld();
        if (_player is not { } p || p.IsDeadOrDying || GetTree().Paused ||
            GetTree().GetNodesInGroup("cutscene_manager").OfType<CutsceneManager>().Any(c=>c.IsPlaying))
        { Info("当前状态不可操作"); return; }
        action(p);
    }

    private void Toggle<T>() where T:CanvasLayer
    {
        var view=Partner?.FindChildren("*","",true,false).OfType<T>().FirstOrDefault();
        if (view!=null) view.Visible=!view.Visible;
        else Info("缺少对应诊断组件");
    }

    private void Bind(string id,Key key,bool save)
    {
        var name=Prefix+id;
        if (!InputMap.HasAction(name)) InputMap.AddAction(name);
        var evt=new InputEventKey{Keycode=key};
        if (save && key!=Key.None && _keys.Keys.Any(k=>k!=id && InputMap.EventIsAction(evt,Prefix+k,true)))
        { Info("该键已被其他调试操作使用"); return; }
        InputMap.ActionEraseEvents(name);
        if (key!=Key.None) InputMap.ActionAddEvent(name,evt);
        _keys[id].Text=key==Key.None?"未绑定":OS.GetKeycodeString(key);
        if (!save) return;
        _config.SetValue("keys",id,(long)key);
        Info(_config.Save(ConfigPath)==Error.Ok?"键位已保存":"本次有效，键位保存失败");
    }

    public override void _Input(InputEvent e)
    {
        if (e is not InputEventKey key || !key.Pressed || key.Echo) return;
        if (_capture is string id)
        {
            _capture=null;
            GetViewport().SetInputAsHandled();
            if (key.IsActionPressed("ui_cancel")) Info("已取消");
            else Bind(id,key.Keycode,true);
            return;
        }
        if (GetViewport().GuiGetFocusOwner() is LineEdit or TextEdit) return;
        // 单独按下 Alt 等修饰键时，Godot 也会为事件设置对应的修饰标记。
        if (key.Keycode is Key.Alt or Key.Ctrl or Key.Meta or Key.Shift)
            key = new InputEventKey {Keycode=key.Keycode,Pressed=true};
        foreach (var action in _keys.Keys)
        {
            if (!key.IsActionPressed(Prefix+action,false,true)) continue;
            if (action!="panel" && (GetTree().Paused || !Live(_player))) return;
            GetViewport().SetInputAsHandled();
            Execute(action);
            return;
        }
    }

    private void PopulateChoices()
    {
        _cards.Clear(); _floors.Clear();
        if (BuildSelectionManager.Instance is { } b)
            for (int i=0;i<b.EffectPool.Count;i++)
                if (b.EffectPool[i] is { IsOrdinary: true } effect) _cards.AddItem(effect.DisplayName+" · "+effect.EffectId,i);
        if (Session is { } s)
            for (int i=0;i<s.AllConfigs.Count;i++)
                if (s.AllConfigs[i] is { } stage) _floors.AddItem(stage.StageId+" · "+stage.DisplayName,i);
    }
    private void Pick(OptionButton list,string title,Action<int> apply)
    {
        var row=Row();
        row.AddChild(list);
        list.CustomMinimumSize=new(235,0);
        list.FitToLongestItem=false;
        list.SizeFlagsHorizontal=Control.SizeFlags.ExpandFill;
        ButtonFor(row,title,()=>{if(list.Selected>=0)apply(list.GetSelectedId());});
    }
    private void Band(string title)
    {
        var label=new Label{ Text=title,Modulate=new Color("7ee1cb"),CustomMinimumSize=new(0,36) };
        label.AddThemeFontSizeOverride("font_size",18);
        _body.AddChild(label);
    }
    private HBoxContainer Row()
    {
        var row=new HBoxContainer();
        _body.AddChild(row);
        return row;
    }
    private static Button ButtonFor(Control row,string text,Action action)
    {
        var button=new Button { Text=text,SizeFlagsHorizontal=Control.SizeFlags.ExpandFill,CustomMinimumSize=new(0,36),FocusMode=Control.FocusModeEnum.None };
        button.Pressed+=action;
        row.AddChild(button);
        return button;
    }
    private void Pair(string left,string first,string right,string second)
    {
        var row=Row();
        ButtonFor(row,left,()=>Execute(first));
        ButtonFor(row,right,()=>Execute(second));
    }
    private SpinBox Number(string title,double min,double max,double step,double value,Action<double> apply)
    {
        var row=Row();
        row.AddChild(new Label { Text=title,CustomMinimumSize=new(159,0) });
        var box=new SpinBox { MinValue=min,MaxValue=max,Step=step,Value=value,CustomMinimumSize=new(138,0) };
        row.AddChild(box);
        ButtonFor(row,"应用",()=>{box.Apply();box.GetLineEdit().ReleaseFocus();WithPlayer(p=>apply(box.Value));});
        return box;
    }
}
#endif
