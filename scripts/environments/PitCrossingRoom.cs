using Godot;
using Kuros.Scenes;
using Kuros.Systems.Puzzles;
using System.Collections.Generic;
using System.Linq;

namespace Kuros.Environments;

/// <summary>限时过坑只在首次进场时装配。房间内的停留、重试与折返不重置平台。</summary>
[GlobalClass]
public partial class PitCrossingRoom : GridRoomContent
{
    [Export] public PuzzleDifficultyProfile Profile { get; set; } = null!;
    [Export] public PuzzleTier Tier { get; set; }
    [Export] public int Seed { get; set; }
    [Export] public TimedChestAccess Access { get; set; } = null!;
    [Export] public Godot.Collections.Array<FallMovingPlatform> CorePlatforms { get; set; } = new();
    /// <summary>撤台组合在入树前移除这一组平台及其承托和导航面。轨道仍归房间所有。</summary>
    [Export] public Godot.Collections.Array<FallMovingPlatform> RemovablePlatforms { get; set; } = new();
    /// <summary>撤台时相邻保留平台的基础延迟，占完整往返周期的比例。与错开词条相加。</summary>
    [Export(PropertyHint.Range, "0,0.5,0.01")] public float ReducedPhaseDelay { get; set; }
    public float ActivePhaseDelay { get; private set; }

    public ReboundLever Lever => Access.Lever!;
    public string[]? ReplayIds { get; set; }
    public PuzzleSelection? Selection { get; private set; }
    public int ActivePlatformCount => CorePlatforms.Count + RemovablePlatforms.Count;
    private readonly List<(Node Parent, FallMovingPlatform Platform)> _reserved = new();

    public override void _EnterTree()
    {
        if (Selection != null) return;
        if (!IsInstanceValid(Profile) || Profile.Kind != PuzzleKind.PitCrossing
            || !IsInstanceValid(Access) || Access.GetParent() is not RewardChest chest || !IsAncestorOf(chest)
            || chest.GetNodeOrNull(chest.AccessPolicyPath) != Access || !IsInstanceValid(Lever) || !IsAncestorOf(Lever))
        {
            Invalid("请绑定限时过坑配置、本房限时宝箱策略和拉杆。");
            return;
        }
        bool valid = ReplayIds == null
            ? Profile.TrySelect(Tier, Seed, out var changes, out var diagnostic)
            : Profile.TryForce(ReplayIds, out changes, out diagnostic);
        if (!valid) { Invalid(diagnostic); return; }
        if (diagnostic.Length > 0) GD.PushWarning($"{GetPath()} {diagnostic}");

        bool reduced = changes.Has(PuzzleVariable.RemovePlatforms);
        float delay = changes.GetValue(PuzzleVariable.PlatformPhaseDelay, 0f);
        if (reduced)
        {
            delay += ReducedPhaseDelay;
            if (!float.IsFinite(delay) || ReducedPhaseDelay < 0 || delay > .5f)
            {
                Invalid("撤台基础延迟与平台错开之和不能超过半个往返周期。");
                return;
            }
        }
        float speed = changes.GetValue(PuzzleVariable.PlatformSpeedScale, 1f);
        if (CorePlatforms.Count == 0 || (reduced && RemovablePlatforms.Count == 0))
        {
            Invalid("所选组合缺少对应的平台。");
            return;
        }
        var seen = new HashSet<FallMovingPlatform>();
        foreach (var platform in CorePlatforms.Concat(RemovablePlatforms))
        {
            if (!IsInstanceValid(platform) || !IsAncestorOf(platform) || !seen.Add(platform)
                || !float.IsFinite(platform.Speed * speed) || platform.Speed <= 0
                || !float.IsFinite(platform.Phase) || platform.Phase is < 0 or > 1
                || platform.GetNodeOrNull<FallSupportArea>(platform.SupportPath) is not { SupportEnabled: true } support
                || !platform.IsAncestorOf(support))
            {
                Invalid("请检查平台归属、重复引用、速度、相位与承托区。");
                return;
            }
        }

        foreach (var platform in CorePlatforms.Concat(RemovablePlatforms))
        {
            platform.Phase = 0;
            platform.Speed *= speed;
        }
        if (reduced)
        {
            // 暂时移出场景树，连同承托区和导航面一起保留到开箱。
            foreach (var platform in RemovablePlatforms)
            {
                var parent = platform.GetParent();
                _reserved.Add((parent, platform));
                parent.RemoveChild(platform);
            }
            RemovablePlatforms.Clear();
        }
        ActivePhaseDelay = delay;
        if (delay > 0)
        {
            // 撤台后按房间局部纵坐标排列，每相邻两台错开一个配置步长。
            int row = 0;
            foreach (var platform in CorePlatforms.Concat(RemovablePlatforms)
                         .OrderBy(p => p.GetRelativeTransformToParent(this).Origin.Y))
                platform.Phase = Mathf.PosMod(-row++ * delay, 1f);
        }
        Lever.ReturnSeconds = Profile.BaseLeverSeconds;
        Selection = changes;
        chest.Opened += PrepareReturn;
    }

    private void PrepareReturn()
    {
        foreach (var platform in CorePlatforms.Concat(RemovablePlatforms))
            if (IsInstanceValid(platform) && IsAncestorOf(platform)) platform.ParkAtMidpoint();
        foreach (var (parent, platform) in _reserved)
        {
            if (!IsInstanceValid(parent) || (parent != this && !IsAncestorOf(parent)))
            {
                platform.Free();
                continue;
            }
            platform.ParkAtMidpoint();
            parent.AddChild(platform);
            RemovablePlatforms.Add(platform);
        }
        _reserved.Clear();
    }

    public override void _Notification(int what)
    {
        base._Notification(what);
        if (what != NotificationPredelete) return;
        foreach (var (_, platform) in _reserved)
            if (IsInstanceValid(platform)) platform.Free();
        _reserved.Clear();
    }

    private void Invalid(string reason)
    {
        GD.PushError($"{GetPath()} {reason}");
        ProcessMode = ProcessModeEnum.Disabled;
    }
}
