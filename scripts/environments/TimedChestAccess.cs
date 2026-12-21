using Godot;
using Kuros.Core;
using Kuros.Core.Interactions;

namespace Kuros.Environments;

/// <summary>仅在开箱请求受理时消耗机关。掉落失败由已解锁宝箱自身处理重试。</summary>
[GlobalClass]
public partial class TimedChestAccess : ChestAccessPolicy
{
    [Export] public ReboundLever? Lever { get; set; }
    private RewardChest _chest = null!;
    private bool Available => WorldInteractionFocus.Valid(Lever) && Lever!.IsEnabled && Lever.CanProcess();
    public override long? CompanionWindow => Available ? Lever!.Cycle + (Lever.WindowOpen ? 0 : 1) : null;

    public override void _Ready()
    {
        _chest = GetParent<RewardChest>();
        _chest.OpeningStarted += OnOpening;
    }
    private void OnOpening(GameActor actor)
    {
        if (WorldInteractionFocus.Valid(Lever)) Lever!.Retire();
    }
    public override bool CanUnlock(GameActor actor) => Available && Lever!.WindowOpen;
    public override bool CanActivateLocked(GameActor actor) => CanUnlock(actor);
    public override string GetLockedPrompt(GameActor actor) => CanUnlock(actor) ? "[{KEY}]" : "";
    public override void ActivateLocked(GameActor actor) => _chest.TryUnlockAndOpen(actor);
}
