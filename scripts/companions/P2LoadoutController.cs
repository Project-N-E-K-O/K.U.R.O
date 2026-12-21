using Godot;
using Kuros.Managers;
using Kuros.UI;

namespace Kuros.Companions;

/// <summary>独立场景只读取当前装配，不创建出击会话。</summary>
[GlobalClass]
public partial class P2LoadoutController : Node
{
    [Export] public P2SupportExecutor? Executor { get; set; }
    [Export] public P2HomeInteraction? HomeInteraction { get; set; }
    [Export] public P2ProgressionRules? Progression { get; set; }
    [Export] public bool ApplyOnReady { get; set; } = true;
    [Export] public bool RefreshAfterManagement { get; set; } = true;

    private SaveManager? _saves;
    private P2HomePanel? _panel;
    private int? _slot;

    public override void _Ready()
    {
        _saves = SaveManager.Instance;
        if (_saves != null) _saves.CurrentSaveSelected += Refresh;
        _panel = HomeInteraction?.Panel;
        if (_panel != null && RefreshAfterManagement) _panel.SavedAndClosed += Refresh;
        if (ApplyOnReady) Callable.From(Refresh).CallDeferred();
    }

    private void Refresh()
    {
        if (!IsInsideTree() || IsQueuedForDeletion() || _saves == null || _saves.HasActiveRun ||
            !IsInstanceValid(Executor) || !Executor!.IsInsideTree() || Executor.IsQueuedForDeletion()) return;
        if (HomeInteraction != null && (!IsInstanceValid(HomeInteraction) || !HomeInteraction.IsInsideTree())) return;
        var rules = Progression ?? HomeInteraction?.Rules;
        if (rules == null || (HomeInteraction != null && HomeInteraction.Companion != Executor.Actor)) return;
        var data = _saves.CurrentGameData;
        if (data == null && _slot == null) return;
        if (_slot != data?.SlotIndex)
        {
            Executor.ResetStandaloneSession();
            _slot = data?.SlotIndex;
        }
        Executor.ApplyRunLoadout(rules, data == null ? new P2Progress() : P2Progress.Read(data));
    }

    public override void _ExitTree()
    {
        if (_saves != null) _saves.CurrentSaveSelected -= Refresh;
        if (IsInstanceValid(_panel)) _panel!.SavedAndClosed -= Refresh;
    }
}
