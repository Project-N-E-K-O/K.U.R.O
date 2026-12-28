using Godot;
using Kuros.Scenes;
using Kuros.Systems.Puzzles;

namespace Kuros.Environments;

/// <summary>双台接力。入树时一次性应用组合，拉杆超时和玩家折返不改变平台行程。</summary>
[GlobalClass]
public partial class PlatformRelayRoom : GridRoomContent
{
    [Export] public PuzzleDifficultyProfile Profile { get; set; } = null!;
    [Export] public PuzzleTier Tier { get; set; }
    [Export] public int Seed { get; set; }
    [Export] public MultiLeverChestAccess Access { get; set; } = null!;
    [Export] public FallMovingPlatform LeadPlatform { get; set; } = null!;
    [Export] public FallMovingPlatform DelayedPlatform { get; set; } = null!;
    public string[]? ReplayIds { get; set; }
    public PuzzleSelection? Selection { get; private set; }

    public override void _EnterTree()
    {
        if (Selection != null) return;
        if (!IsInstanceValid(Profile) || Profile.Kind != PuzzleKind.PlatformRelay
            || !IsInstanceValid(Access) || Access.GetParent() is not RewardChest chest || !IsAncestorOf(chest)
            || chest.GetNodeOrNull(chest.AccessPolicyPath) != Access || Access.Levers is not { Count: 2 }
            || !IsInstanceValid(Access.Levers[0]) || !IsInstanceValid(Access.Levers[1]))
        {
            Invalid("请绑定双台接力配置、本房宝箱策略及两根拉杆。");
            return;
        }
        bool valid = ReplayIds == null
            ? Profile.TrySelect(Tier, Seed, out var changes, out var diagnostic)
            : Profile.TryForce(ReplayIds, out changes, out diagnostic);
        if (!valid) { Invalid(diagnostic); return; }
        if (diagnostic.Length > 0) GD.PushWarning($"{GetPath()} {diagnostic}");

        float speed = changes.GetValue(PuzzleVariable.PlatformSpeedScale, 1f);
        bool ValidPlatform(FallMovingPlatform platform) => IsInstanceValid(platform) && IsAncestorOf(platform)
            && float.IsFinite(platform.Speed * speed) && platform.Speed > 0 && platform.Phase is >= 0 and <= 1
            && platform.TravelOffset.IsFinite() && !platform.TravelOffset.IsZeroApprox()
            && platform.GetNodeOrNull<FallSupportArea>(platform.SupportPath) is { SupportEnabled: true } support
            && platform.IsAncestorOf(support);
        // 按实际挂载关系校验，策略里的拉杆顺序不决定哪一台错开。
        if (!ValidPlatform(LeadPlatform) || !ValidPlatform(DelayedPlatform) || LeadPlatform == DelayedPlatform
            || LeadPlatform.IsAncestorOf(DelayedPlatform) || DelayedPlatform.IsAncestorOf(LeadPlatform)
            || !(LeadPlatform.IsAncestorOf(Access.Levers[0]) && DelayedPlatform.IsAncestorOf(Access.Levers[1])
                || LeadPlatform.IsAncestorOf(Access.Levers[1]) && DelayedPlatform.IsAncestorOf(Access.Levers[0])))
        {
            Invalid("请分别在本房两座独立、可承托的移动平台上挂一根拉杆。");
            return;
        }

        LeadPlatform.Speed *= speed;
        DelayedPlatform.Speed *= speed;
        if (changes.TryGetValue(PuzzleVariable.PlatformPhaseDelay, out float delay))
            DelayedPlatform.Phase = Mathf.PosMod(DelayedPlatform.Phase - delay, 1f);
        foreach (var lever in Access.Levers)
            lever.ReturnSeconds = changes.GetValue(PuzzleVariable.LeverSeconds, Profile.BaseLeverSeconds);
        Selection = changes;
    }

    private void Invalid(string reason)
    {
        GD.PushError($"{GetPath()} {reason}");
        ProcessMode = ProcessModeEnum.Disabled;
    }
}
