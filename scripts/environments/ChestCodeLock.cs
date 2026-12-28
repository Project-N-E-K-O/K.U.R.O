using Godot;
using Kuros.Core;
using Kuros.Core.Interactions;
using Kuros.Scenes;
using Kuros.UI;
using System.Linq;

namespace Kuros.Environments;

/// <summary>动态谜题自行判定所属箱及答案。输入过程中不缓存谜题的正确密码。</summary>
public interface IChestCodeSource
{
    bool IsReadyFor(ChestCodeLock target);
    bool Matches(int[] digits);
}

/// <summary>输入窗口只属于当前玩家和当前箱子。答对一次只授权一次开箱请求。</summary>
[GlobalClass]
public partial class ChestCodeLock : ChestAccessPolicy
{
    public const int DigitCount = 4;
    // 每个锁独占输入进度。共享气泡切换目标时只更换绑定，不能串用上个锁的数字。
    internal sealed class DialEntry
    {
        internal readonly int[] Digits = new int[DigitCount];
        internal int Selected;
    }
    private readonly DialEntry _entry = new();
    /// <summary>普通箱填四位数字，可含前导零。动态谜题绑定 Source 后只使用谜题答案。</summary>
    [Export] public string FixedCode { get; set; } = "";
    [Export] public PackedScene PanelScene { get; set; } = null!;
    public IChestCodeSource? Source { get; set; }
    private RewardChest _chest = null!;
    private GameActor? _approved;
    internal ChestCodePanel? Panel => IsInsideTree() && InteractionBubblePresenter.For(this) is { } presenter
        && presenter.Owns(_chest) ? presenter.View as ChestCodePanel : null;
    public bool EnteringCode => Panel != null;

    public override void _EnterTree() => _chest = GetParentOrNull<RewardChest>()!;

    private bool HasCode => Source == null
        ? FixedCode is { Length: DigitCount } && FixedCode.All(char.IsAsciiDigit)
        : Source is Node node && WorldInteractionFocus.Valid(node) && Source.IsReadyFor(this);

    private bool Matches(int[] digits) => Source?.Matches(digits) ?? (FixedCode == string.Concat(digits));

    private bool StillPresent(GameActor actor) => WorldInteractionFocus.Valid(this)
        && WorldInteractionFocus.Valid(_chest) && _chest.AccessPolicy == this
        && _chest.IsVisibleInTree() && _chest.IsEnabled && !_chest.IsUnlocked && !_chest.IsOpening
        && WorldInteractionFocus.Valid(actor)
        && actor is SamplePlayer { IsDeadOrDying: false, IsDowned: false, IsFalling: false, InCompanionFlight: false }
        && actor.IsVisibleInTree() && actor.GetWorld2D() == _chest.GetWorld2D()
        && RoomScope2D.TryResolveMember(_chest, out var room)
        && RoomScope2D.TryResolveMember(actor, out var current) && current == room;

    public override bool HasPreview => IsInstanceValid(PanelScene) && HasCode;
    public override bool AutoOpenPreview => true;
    public override bool CanPreviewFor(GameActor actor) => StillPresent(actor);
    public override PackedScene PreviewScene => PanelScene;
    public override bool CanActivateLocked(GameActor actor) => HasPreview && StillPresent(actor)
        && !WorldInteractionFocus.Suspended(actor) && !WorldInteractionFocus.Reserved(actor)
        && _chest.IsInteractionAvailable(actor);
    public override bool CanUnlock(GameActor actor) => _approved == actor && CanActivateLocked(actor);
    public override string GetLockedPrompt(GameActor actor) => CanActivateLocked(actor) ? "[{KEY}]" : "";

    public override void ActivateLocked(GameActor actor)
    {
        if (CanActivateLocked(actor)) InteractionBubblePresenter.Ensure(this)?.Open(_chest, actor);
    }

    public override InteractionBubbleData DescribePreview(GameActor actor) =>
        new("", "", "确认", CanActivateLocked(actor), Identity: _entry);

    public override bool ConfirmPreview(GameActor actor, InteractionBubbleData expected)
    {
        if (expected.Identity != _entry || Panel is not { IsOpen: true } panel
            || !CanActivateLocked(actor) || WorldInteractionFocus.Resolve(actor) != _chest) return false;
        if (!Matches((int[])_entry.Digits.Clone()))
        {
            panel.Dials.Reject();
            return false;
        }
        _approved = actor;
        try
        {
            if (!_chest.TryUnlockAndOpen(actor)) return false;
            panel.Dials.Accept();
            return true;
        }
        finally { _approved = null; }
    }
}
