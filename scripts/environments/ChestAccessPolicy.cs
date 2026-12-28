using Godot;
using Kuros.Core;
using Kuros.Core.Interactions;

namespace Kuros.Environments;

/// <summary>可选的宝箱访问策略。只提供锁定时的交互和外部解锁许可，不抽奖或生成奖励。</summary>
public abstract partial class ChestAccessPolicy : Node
{
    public abstract bool CanActivateLocked(GameActor actor);
    public abstract string GetLockedPrompt(GameActor actor);
    public abstract void ActivateLocked(GameActor actor);
    public virtual bool CanUnlock(GameActor actor) => true;
    /// <summary>允许提前委托的策略返回当前或下一次有效编号。默认禁止代开锁定箱。</summary>
    public virtual long? CompanionWindow => null;
    public virtual bool HasPreview => false;
    public virtual PackedScene? PreviewScene => null;
    public virtual bool CanPreviewFor(GameActor actor) => true;
    /// <summary>是否在靠近聚焦时自动展示锁定说明；普通宝箱保持原交互方式。</summary>
    public virtual bool AutoOpenPreview => false;
    public virtual InteractionBubbleData DescribePreview(GameActor actor) => new("","","",false);
    public virtual bool ConfirmPreview(GameActor actor, InteractionBubbleData expected) => false;
}
