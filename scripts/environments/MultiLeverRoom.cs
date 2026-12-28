using Godot;
using Kuros.Scenes;
using Kuros.Systems.Puzzles;

namespace Kuros.Environments;

public sealed record MultiLeverSelection(PuzzleTier Tier, string[] Ids, bool ExtraLever, bool ExtraLever2, float LeverSeconds);

/// <summary>一间房只选一次改动。在子节点绑定交互和进场信号之前完成装配。</summary>
[GlobalClass]
public partial class MultiLeverRoom : GridRoomContent
{
    [Export] public PuzzleDifficultyProfile Profile { get; set; } = null!;
    [Export] public PuzzleTier Tier { get; set; }
    [Export] public int Seed { get; set; }
    [Export] public RoomScope2D Scope { get; set; } = null!;
    [Export] public ReboundLever LeftLever { get; set; } = null!;
    [Export] public ReboundLever RightLever { get; set; } = null!;
    [Export] public ReboundLever ExtraLever { get; set; } = null!;
    [Export] public LeverLink2D ExtraLink { get; set; } = null!;
    [Export] public ReboundLever ExtraLever2 { get; set; } = null!;
    [Export] public LeverLink2D ExtraLink2 { get; set; } = null!;
    [Export] public RewardChest Chest { get; set; } = null!;
    [Export] public MultiLeverChestAccess Access { get; set; } = null!;

    // null 按档位抽取，空数组重放基础布局。
    public string[]? ReplayIds { get; set; }
    public MultiLeverSelection Selection { get; private set; } = null!;

    private bool Owns(Node node) => IsInstanceValid(node) && IsAncestorOf(node);

    private bool IsExtra(ReboundLever lever) => Owns(lever) && lever != LeftLever && lever != RightLever;

    private bool Matches(LeverLink2D link, ReboundLever lever) =>
        Owns(link) && link.Lever == lever && link.Chest == Chest;

    public override void _EnterTree()
    {
        if (Selection != null) return;
        if (!IsInstanceValid(Profile) || Profile.Kind != PuzzleKind.MultiLever)
        {
            GD.PushError($"{GetPath()} 需要多拉杆房难度配置。");
            ProcessMode = ProcessModeEnum.Disabled;
            return;
        }
        if (!Owns(Scope) || !Owns(Chest) || !Owns(Access)
            || Chest.GetNodeOrNull(Chest.AccessPolicyPath) != Access || Access.GetParent() != Chest
            || !Owns(LeftLever) || !Owns(RightLever) || LeftLever == RightLever)
        {
            GD.PushError($"{GetPath()} 的多杆机关引用不完整或跨房。");
            ProcessMode = ProcessModeEnum.Disabled;
            return;
        }
        bool valid = ReplayIds == null
            ? Profile.TrySelect(Tier, Seed, out var changes, out string diagnostic)
            : Profile.TryForce(ReplayIds, out changes, out diagnostic);
        if (!valid)
        {
            GD.PushError($"{GetPath()} {diagnostic}");
            ProcessMode = ProcessModeEnum.Disabled;
            return;
        }
        if (diagnostic.Length > 0) GD.PushWarning($"{GetPath()} {diagnostic}");
        var selection = new MultiLeverSelection(changes.Tier, changes.Ids,
            changes.Has(PuzzleVariable.ExtraLever), changes.Has(PuzzleVariable.ExtraLever2),
            changes.GetValue(PuzzleVariable.LeverSeconds, Profile.BaseLeverSeconds));
        // 两个开关独立。所选杆不能借用另一槽位，也不能在引用失效时降级成更少的开箱条件。
        if ((selection.ExtraLever && (!IsExtra(ExtraLever) || !Matches(ExtraLink, ExtraLever)))
            || (selection.ExtraLever2 && (!IsExtra(ExtraLever2) || !Matches(ExtraLink2, ExtraLever2)))
            || ((selection.ExtraLever || selection.ExtraLever2) && (ExtraLever == ExtraLever2 || ExtraLink == ExtraLink2)))
        {
            GD.PushError($"{GetPath()} 所选额外拉杆或连线缺失、重复或未绑定本房机关。");
            ProcessMode = ProcessModeEnum.Disabled;
            return;
        }
        Selection = selection;
        Access.Scope = Scope;
        Access.Levers = new() { LeftLever, RightLever };
        ConfigureExtra(ExtraLever, ExtraLink, selection.ExtraLever);
        ConfigureExtra(ExtraLever2, ExtraLink2, selection.ExtraLever2);
        foreach (var lever in Access.Levers) lever.ReturnSeconds = selection.LeverSeconds;
    }

    private void ConfigureExtra(ReboundLever lever, LeverLink2D link, bool enabled)
    {
        if (!IsExtra(lever)) return;
        if (enabled) Access.Levers.Add(lever);
        var mode = enabled ? ProcessModeEnum.Inherit : ProcessModeEnum.Disabled;
        lever.Visible = lever.IsEnabled = enabled;
        lever.ProcessMode = mode;
        if (!enabled && lever.CompanionHandle is { } handle && lever.IsAncestorOf(handle))
            handle.Enabled = false;
        if (Matches(link, lever))
        {
            link.Visible = enabled;
            link.ProcessMode = mode;
        }
    }
}
