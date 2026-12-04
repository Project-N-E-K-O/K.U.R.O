using System;
using Kuros.Core;

namespace Kuros.Systems.Rewards;

public readonly record struct RewardGrantResult(bool Success, string Reason = "");
/// <summary>选择确定的发奖操作；购买服务预先收款，确认时校验并执行，不重复扣款。</summary>
public sealed record RewardChoice(Func<RewardGrantResult> Validate, Func<RewardGrantResult> Grant);

public enum RewardChoiceOutcome { Selected, Abandoned, Cancelled }
/// <summary>区分玩家主动放弃与系统中断；只有系统取消或发奖失败才回滚预付款。</summary>
public readonly record struct RewardChoiceResult(RewardChoiceOutcome Outcome, RewardChoice? Choice = null);

public interface IInteractiveReward
{
    bool RequiresChoice { get; }
    bool BeginChoice(GameActor receiver, Action<RewardChoiceResult> completed, out string reason);
    void CancelChoice(GameActor receiver);
}
