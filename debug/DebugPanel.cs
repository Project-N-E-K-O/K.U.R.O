#if DEBUG
using Godot;
using System;
using System.Linq;
using System.Collections.Generic;
using Kuros.Companions;
using Kuros.Environments;
using Kuros.Managers;
using Kuros.Scenes;
using Kuros.Systems.Stage;
using Kuros.Systems.Cutscene;
using Kuros.UI;

public partial class DebugPanel : CanvasLayer
{
    [Export] public P2ProgressionRules DefaultRules { get; set; } = null!;
    [Export] public PackedScene Management { get; set; } = null!;
    [Export] public Godot.Collections.Dictionary<string,string> Bindings { get; set; } = new();
    [ExportGroup("快速通关")]
    [Export] public int QuickHealth { get; set; }
    [Export] public float QuickDamage { get; set; }
    [Export] public float QuickZoom { get; set; }
    [Export] public int QuickStars { get; set; }

    private SamplePlayer? _player;
    private CameraZoneManager? _zones;
    private int? _hp;
    private float? _zoom;
    private float _power = 1;
    private float _moveMultiplier = 1;
    private bool _invincible;
    private double _timer;
    private float? _originalAttack;
    private static bool Live(Node? n) => IsInstanceValid(n) && n!.IsInsideTree() && !n.IsQueuedForDeletion();
    private T? Unique<T>(string group, Func<T,bool>? filter = null) where T:Node
    {
        T? result = null;
        foreach (var n in GetTree().GetNodesInGroup(group))
        {
            if (n is not T t || !Live(t) || t.GetViewport()!=GetViewport() || filter?.Invoke(t)==false) continue;
            if (result != null) return null;
            result = t;
        }
        return result;
    }
    private P2CompanionController? Partner => Unique<P2CompanionController>("companions", c=>c.Player==_player);
    private StageSession? Session => StageSession.Current is { } stage && Live(stage) && stage.ProgressPlayer==_player ? stage : null;

    private void BindWorld()
    {
        var next = Unique<SamplePlayer>("player");
        if (_player != next)
        {
            if (Live(_player)) ReleasePlayer(_player!);
            _player = next;
            _originalAttack = null;
            ApplyPlayer();
        }
        var manager = next == null ? null : Unique<CameraZoneManager>("camera_zone_manager", z=>z.Player==next);
        if (_zones != manager)
        {
            if (Live(_zones)) _zones!.OverrideZoom(null);
            _zones = manager;
            _zones?.OverrideZoom(_zoom);
        }
    }

    private void ReleasePlayer(SamplePlayer p)
    {
        if (_originalAttack is float attack) p.AttackDamage = attack;
        _originalAttack = null;
        p.TestPower = 1;
        p.TestMoveMultiplier = 1;
        p.TestInvincible = false;
        if (p.TestHealthLimit == null) return;
        p.TestHealthLimit = null;
        p.RestoreHealth(Math.Min(p.MaxHealth,p.CurrentHealth));
    }

    private void ApplyPlayer()
    {
        if (_player is not { } p) return;
        p.TestPower = _power;
        p.TestMoveMultiplier = _moveMultiplier;
        p.TestInvincible = _invincible;
        if (_hp is int hp)
        {
            p.TestHealthLimit = hp;
            p.RestoreHealth(hp);
        }
    }

    public override void _Process(double delta)
    {
        _timer -= delta;
        if (_timer>0) return;
        _timer = .15;
        BindWorld();
        if (!_root.Visible) return;
        RefreshAscend();
        var data = SaveManager.Instance?.CurrentGameData;
        var balance = data == null ? "无存档" : $"★ {P2Progress.Read(data).Balance}";
        _status.Text = _player is { } p ? $"HP  {p.CurrentHealth} / {p.MaxHealth}     ATK  {p.AttackDamage:0.##} × {_power:0.##}     {balance}\n移速 ×{_moveMultiplier:0.##}    镜头  {_zones?.TargetCamera?.Zoom.X:0.00}    {_zones?.CurrentZoneName}" : "当前无唯一可用玩家";
    }

    private KillProgressAscendController? AscendInRoom()
    {
        if (_player is not { } player || !Live(player) || !RoomScope2D.TryResolve(player,out var room)) return null;
        var owner = room?.GetParent();
        return Unique<KillProgressAscendController>(KillProgressAscendController.ProgressGroup,
            c=>c.GetWorld2D()==player.GetWorld2D() && c.CurrentPhase!=null &&
                (owner==null || owner==c || owner.IsAncestorOf(c)));
    }

    private enum AscendAction { SetGoal, RestoreGoal, AddOne, Fill }
    private void ChangeAscend(AscendAction action)
    {
        var target = AscendInRoom();
        if (target==null || target!=_ascend || target.CurrentPhase!=_ascendPhase || !target.CanDebugProgress)
        {
            RefreshAscend();
            Info("当前阶段已变化或已到站");
            return;
        }
        switch (action)
        {
            case AscendAction.AddOne: target.AddKill(); break;
            case AscendAction.Fill: target.AddKill(target.CurrentPhase!.TotalKillsForFull-target.KillCount); break;
            default:
                if (!target.DebugSetKillGoal(action==AscendAction.SetGoal ? (int)_killGoal.Value : null))
                { Info("无法调整击杀阈值"); return; }
                _killGoal.Value=target.CurrentPhase!.TotalKillsForFull;
                break;
        }
        RefreshAscend();
        Info(target.HasArrived ? "进度已满，按本段配置等待到站" : "已更新本房当前阶段进度");
    }

    private SampleEnemy[] RoomEnemies(SamplePlayer player)
    {
        if (!Live(player) || player.IsDeadOrDying || !RoomScope2D.TryResolve(player, out var room)) return Array.Empty<SampleEnemy>();
        // 先拍快照，死亡事件同步生成的新一波不属于本次操作。
        return GetTree().GetNodesInGroup("enemies").OfType<SampleEnemy>()
            .Where(e=>Live(e) && !e.IsDeadOrDying && e.GetWorld2D()==player.GetWorld2D()
                && RoomScope2D.TryResolve(e,out var scope) && scope==room).ToArray();
    }

    internal int Sweep(SamplePlayer player, bool quarter)
    {
        var targets = RoomEnemies(player).Where(e=>quarter ? e.AllowsDebugQuarter : e.AllowsDebugSweep).ToArray();
        int count=0;
        foreach (var enemy in targets)
        {
            if (!Live(player) || !Live(enemy) || enemy.IsDeadOrDying) continue;
            if (quarter)
            {
                if (enemy.TestQuarterHit(player)) count++;
            }
            else
            {
                enemy.DefeatForRoomCompletion(true,true);
                if (enemy.IsDeadOrDying || enemy.IsDead) count++;
            }
        }
        return count;
    }

    internal bool Stars(int amount, bool minimum=false)
    {
        var saves = SaveManager.Instance;
        return saves?.CurrentGameData is { } data && saves.DebugEditCompanion(data,p=>{
            p.Credit(minimum ? Math.Max(0,amount-p.Balance) : amount);
            return true;
        });
    }

    private void Manage()
    {
        if (SaveManager.Instance?.CurrentGameData == null || P2HomePanel.IsOpenFor(this)) { Info("需要可用的当前存档"); return; }
        var partner = Partner;
        var executor = Session is { } stage ? stage.CompanionSkills :
            partner?.FindChildren("*","",true,false).OfType<P2CommandController>().FirstOrDefault(c=>c.Companion==partner)?.Skills;
        var rules = Session?.Progression ?? partner?.Home?.Rules ?? DefaultRules;
        if (!Live(executor) || rules == null) { Info("未找到当前玩家的同伴技能组件"); return; }
        var panel = Management.Instantiate<P2HomePanel>();
        panel.TestMode = true;
        panel.PanelTitle = "Yui  /  调试装配";
        executor!.AddChild(panel);
        panel.SavedAndClosed += () => {
            if (Live(executor) && !executor.IsQueuedForDeletion() && SaveManager.Instance?.CurrentGameData is { } data)
                executor.ApplyRunLoadout(rules,P2Progress.Read(data));
        };
        panel.VisibilityChanged += () => { if (!panel.Visible) panel.QueueFree(); };
        panel.Open(rules);
        if (!panel.Visible) panel.QueueFree();
        else _root.Hide();
    }

    private void Execute(string command)
    {
        if (command=="panel")
        {
            _root.Visible = !_root.Visible;
            if (_root.Visible) { BindWorld(); PopulateChoices(); RefreshAscend(); }
            return;
        }
        BindWorld();
        if (_player is not { } p || p.IsDeadOrDying || GetTree().Paused ||
            GetTree().GetNodesInGroup("cutscene_manager").OfType<CutsceneManager>().Any(c=>c.IsPlaying))
        { Info("当前状态不可操作"); return; }
        switch (command)
        {
            case "clear": case "quarter":
                Info($"本房生效  {Sweep(p,command=="quarter")}  个目标"); return;
            case "quick":
                _hp=QuickHealth; _power=QuickDamage; _invincible=false; _zoom=QuickZoom;
                ApplyPlayer(); _zones?.OverrideZoom(_zoom);
                Info(Stars(QuickStars,true) ? $"快速通关已开启 · 星星至少 {QuickStars}" : "快速通关已开启 · 星星未保存");
                return;
            case "reset":
                _moveMultiplier=1;
                _moveInput.Value=1;
                _hp=null; _power=1; _invincible=false; _zoom=null;
                ReleasePlayer(p); _zones?.OverrideZoom(null); Info("已恢复临时参数，保留存档收益"); return;
            case "build":
                if (BuildSelectionManager.Instance?.DebugPick(p)==true) { _root.Hide(); return; }
                break;
            case "cycle": case "stage": case "hidden":
                if (Session?.DebugStage(command=="hidden")==true) { Info("已提交楼层操作"); return; }
                break;
            case "hint":
                if (Partner?.Dialogue is { } dialogue) { dialogue.Speak(P2DialogueEvent.Combat); return; }
                break;
            case "drops":
                _scanner.DumpAllDropItems(); Info("掉落物已输出到日志"); return;
            case "skills": Manage(); return;
        }
        Info("当前场景没有可用目标或操作被拒绝");
    }
    private readonly DropItemDebugger _scanner = new();
}
#endif
