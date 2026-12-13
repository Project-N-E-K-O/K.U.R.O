using System.Collections.Generic;
using System.Linq;
using Godot;
using Kuros.Core;
using Kuros.Systems.Challenges;

namespace Kuros.UI;

/// <summary>战斗HUD中的挑战显示组件。样式在场景中编辑，不负责计时、抽取、目标判定或发奖。</summary>
public partial class ChallengeHUD : Control
{
    [Export(PropertyHint.Range, "0.05,1,0.05")] public float RefreshInterval { get; set; } = .1f;
    [Export] public bool ShowElapsedForUntimed { get; set; }
    /// <summary>单独F6运行场景时以示例数值显示CSV文案；正式BattleHUD实例保持false。</summary>
    [Export] public bool PreviewMode { get; set; }
    [Export] public PackedScene? ObjectiveRowScene { get; set; }
    public GameActor? Viewer => IsInstanceValid(_viewer) ? _viewer : null;
    public ChallengeRoomController? Source => IsInstanceValid(_source) ? _source : null;
    private GameActor? _viewer;
    private bool _viewerAssigned;
    private ChallengeRoomController? _source;
    private double _remaining;
    private Label _title = null!, _wave = null!, _time = null!, _status = null!;
    private VBoxContainer _objectives = null!;
    private readonly List<Label> _rows = new();

    public override void _Ready()
    {
        _title = GetNode<Label>("Content/Title");
        _wave = GetNode<Label>("Content/Wave");
        _time = GetNode<Label>("Content/Time");
        _status = GetNode<Label>("Content/Status");
        _objectives = GetNode<VBoxContainer>("Content/Objectives");
        _rows.AddRange(_objectives.GetChildren().OfType<Label>());
        if (Engine.IsEditorHint()) { SetProcess(false); return; }
        if (PreviewMode)
        {
            Present(new(string.Join(ChallengeTexts.Get("join.names"), ChallengeTexts.Get("name.DamageLimit"),
                    ChallengeTexts.Get("name.TimedClear")), ChallengeState.Running, 1, 3, false, 31.5, 60,
                new[] { new ChallengeObjectiveProgress(ChallengeObjectiveKind.DamageLimit,
                    ChallengeTexts.Get("name.DamageLimit"), 1, 3, "") }, ""));
            SetProcess(false); return;
        }
        Hide();
    }

    public void SetViewer(GameActor? actor)
    {
        _viewerAssigned = true; _viewer = actor;
        ClearSource(); _remaining = 0;
    }

    private void ClearSource() { _source = null; Hide(); }

    public override void _Process(double delta)
    {
        if (Engine.IsEditorHint() || PreviewMode) return;
        // 离开、销毁和死亡立即收起；较重的进度读取及候选筛选按刷新间隔执行。
        if (_source != null && (!IsInstanceValid(_source) || Viewer == null || !_source.CanDisplayProgressFor(_viewer!)))
            ClearSource();
        _remaining -= delta;
        if (_remaining > 0) return;
        _remaining = Mathf.Max(.01f, RefreshInterval);
        if (!_viewerAssigned && (Viewer == null || !_viewer!.IsInsideTree()))
            _viewer = GetTree().GetNodesInGroup("player").OfType<GameActor>()
                .FirstOrDefault(p => p.GetViewport() == GetViewport() && !p.IsQueuedForDeletion() && !p.IsDeadOrDying);
        if (Viewer == null || !_viewer!.IsInsideTree() || _viewer.IsQueuedForDeletion()) { ClearSource(); return; }
        if (_source == null)
            _source = GetTree().GetNodesInGroup(ChallengeRoomController.ProgressGroup).OfType<ChallengeRoomController>()
                .Where(c => c.GetViewport() == GetViewport() && c.CanDisplayProgressFor(_viewer))
                .OrderBy(c => c.GlobalPosition.DistanceSquaredTo(_viewer.GlobalPosition)).ThenBy(c => c.GetInstanceId()).FirstOrDefault();
        if (_source?.GetProgressSnapshot() is not { } data) { ClearSource(); return; }
        Present(data);
    }

    private void Present(ChallengeProgressSnapshot data)
    {
        _title.Text = data.Name;
        _wave.Visible = !data.IsExternal;
        _wave.Text = ChallengeTexts.Get("hud.wave", ("current", data.CurrentWave), ("total", data.TotalWaves));
        _time.Visible = data.TimeLimit.HasValue || ShowElapsedForUntimed;
        _time.Text = data.TimeLimit.HasValue
            ? ChallengeTexts.Get("hud.remaining", ("remaining", System.Math.Max(0, data.TimeLimit.Value - data.Elapsed)))
            : ChallengeTexts.Get("hud.elapsed", ("elapsed", data.Elapsed));
        _status.Visible = data.State == ChallengeState.Failed;
        _status.Text = ChallengeTexts.Get("hud.failed");
        _objectives.Visible = data.State != ChallengeState.Failed;
        while (_rows.Count < data.Objectives.Count && ObjectiveRowScene != null)
        {
            var row = ObjectiveRowScene.Instantiate<Label>(); _objectives.AddChild(row); _rows.Add(row);
        }
        for (int i = 0; i < _rows.Count; i++)
        {
            _rows[i].Visible = i < data.Objectives.Count;
            if (i >= data.Objectives.Count) continue;
            var objective = data.Objectives[i];
            _rows[i].Text = ChallengeTexts.Get(string.IsNullOrEmpty(objective.TextKey) ? "progress." + objective.Kind : objective.TextKey,
                ("current", objective.Current), ("target", objective.Target), ("description", objective.Description));
        }
        Show();
    }
}
