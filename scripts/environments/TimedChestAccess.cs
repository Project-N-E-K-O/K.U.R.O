using Godot;
using Kuros.Audio;
using Kuros.Core;
using Kuros.Core.Interactions;
using Kuros.Scenes;

namespace Kuros.Environments;

/// <summary>仅在开箱请求受理时消耗机关。掉落失败由已解锁宝箱自身处理重试。</summary>
[GlobalClass]
public partial class TimedChestAccess : ChestAccessPolicy
{
    private ReboundLever? _lever;
    [Export] public ReboundLever? Lever
    {
        get => _lever;
        set
        {
            if (_lever == value) return;
            if (_lever != null) _lever.WindowFeedback -= OnWindowFeedback;
            _lever = value;
            if (_chest != null && _lever != null) _lever.WindowFeedback += OnWindowFeedback;
        }
    }
    private RewardChest? _chest;
    private bool Available(out RoomScope2D? room)
    {
        room = null;
        return WorldInteractionFocus.Valid(Lever) && Lever!.IsEnabled && Lever.CanProcess()
            && WorldInteractionFocus.Valid(_chest) && _chest!.GetWorld2D() == Lever.GetWorld2D()
            && RoomScope2D.TryResolveMember(_chest, out room)
            && RoomScope2D.TryResolveMember(Lever, out var member) && member == room;
    }
    public override long? CompanionWindow => Available(out _) ? Lever!.Cycle + (Lever.WindowOpen ? 0 : 1) : null;

    internal RewardChest? IndicatorTarget()
    {
        if (!Available(out var room) || _chest!.AccessPolicy != this || !_chest.IsEnabled
            || !_chest.CanProcess() || !_chest.IsVisibleInTree() || _chest.IsUnlocked || _chest.IsOpening || _chest.IsOpened)
            return null;
        foreach (var node in GetTree().GetNodesInGroup("player"))
            if (node is GameActor player && player.GetViewport() == GetViewport()
                && player.GetWorld2D() == _chest.GetWorld2D()
                && RoomScope2D.TryResolveMember(player, out var current) && current == room)
                return _chest;
        return null;
    }

    public override void _EnterTree()
    {
        _chest = GetParent() as RewardChest;
        if (_chest == null) return;
        _chest.OpeningStarted += OnOpening;
        if (_lever != null) _lever.WindowFeedback += OnWindowFeedback;
    }
    public override void _ExitTree()
    {
        if (_lever != null) _lever.WindowFeedback -= OnWindowFeedback;
        if (IsInstanceValid(_chest)) _chest!.OpeningStarted -= OnOpening;
        _chest = null;
    }

    private void OnWindowFeedback(bool opened)
    {
        // 只为实际采用此策略的锁定宝箱提示，已解锁或正在开箱时窗口不再决定访问权。
        if (!Available(out _) || _chest!.AccessPolicy != this
            || !_chest.IsEnabled || !_chest.CanProcess() || _chest.IsUnlocked || _chest.IsOpening || _chest.IsOpened
            || AudioManager.Instance is not { } audio || audio.Cooperation is not { } sounds) return;
        var cue = opened ? sounds.ChestReady : sounds.ChestExpire;
        if (cue != null) audio.PlayAt(cue, _chest);
    }
    private void OnOpening(GameActor actor)
    {
        if (WorldInteractionFocus.Valid(Lever)) Lever!.Retire();
    }
    public override bool CanUnlock(GameActor actor) => Available(out var room) && Lever!.WindowOpen
        && WorldInteractionFocus.Valid(actor) && !actor.IsDeadOrDying && !actor.IsDowned && !GetTree().Paused
        && actor.GetWorld2D() == _chest!.GetWorld2D()
        && RoomScope2D.TryResolveMember(actor, out var current) && current == room;
    public override bool CanActivateLocked(GameActor actor) => CanUnlock(actor);
    public override string GetLockedPrompt(GameActor actor) => CanUnlock(actor) ? "[{KEY}]" : "";
    public override void ActivateLocked(GameActor actor) => _chest?.TryUnlockAndOpen(actor);
}
