using System;
using System.Collections.Generic;
using Kuros.Core;
using Kuros.Managers;
using Godot;

namespace Kuros.Systems.Rewards;

public enum BuildServiceKind { GuaranteeRare, GuaranteeEpic, UpgradeRandom, ReplaceOne, ReplaceAll, Reserve, Exclude, TrialEpic }

/// <summary>卡牌服务奖励的资源适配；构筑规则与状态仍只由 BuildSelectionManager 管理。</summary>
[Tool, GlobalClass]
public partial class BuildServiceRewardDefinition : RewardDefinition, IInteractiveReward
{
    [Export] public BuildServiceKind Service { get; set; }
    [Export(PropertyHint.Range, "1,10,1")] public int ChoiceCount { get; set; } = 3;
    /// <summary>仅保留旧资源兼容；来源兜底已移至宝箱条目，商店不执行替代。</summary>
    [ExportGroup("Legacy (Unused)")]
    [Export] public RewardDefinition? Fallback { get; set; }
    public bool RequiresChoice => Service is BuildServiceKind.ReplaceOne or BuildServiceKind.Reserve or BuildServiceKind.Exclude or BuildServiceKind.TrialEpic;
    public override bool IsValid => Enum.IsDefined(Service) && ChoiceCount > 0;
    public override string GetDisplayName() => !string.IsNullOrWhiteSpace(DisplayName) ? DisplayName : Service switch
    {
        BuildServiceKind.GuaranteeRare => "下一次 Rare 保底", BuildServiceKind.GuaranteeEpic => "下一次 Epic 保底",
        BuildServiceKind.UpgradeRandom => "随机卡牌升级", BuildServiceKind.ReplaceOne => "替换一张卡牌",
        BuildServiceKind.ReplaceAll => "替换全部卡牌", BuildServiceKind.Reserve => "预约一张卡牌",
        BuildServiceKind.Exclude => "排除一张卡牌", _ => "Epic 体验卡"
    };
    protected override string GetDefaultDescription() => Service switch
    {
        BuildServiceKind.GuaranteeRare => "下一次升级选牌必定出现一张 Rare 卡牌，不增加升级次数。",
        BuildServiceKind.GuaranteeEpic => "下一次升级选牌必定出现一张 Epic 卡牌，不增加升级次数。",
        BuildServiceKind.UpgradeRandom => "随机一张未满级的已持有卡牌等级 +1；暂无可升级卡牌时不可购买。",
        BuildServiceKind.ReplaceOne => "选择一张已持有卡，替换为同稀有度的其他卡牌，保留可支持的等级。",
        BuildServiceKind.ReplaceAll => "替换全部永久蓝、紫、金卡，保留核心、已提取的协议、卡牌数量和可支持的等级。",
        BuildServiceKind.Reserve => $"从 {ChoiceCount} 张候选中预约一张，在下一次升级选牌的第一格出现。",
        BuildServiceKind.Exclude => $"从 {ChoiceCount} 张候选中选择一张，在本局后续选牌中排除。",
        _ => $"从 {ChoiceCount} 张 Epic 中体验一张，效果持续到离开本层或正式获得该卡。"
    };
    protected override IReadOnlyDictionary<string,string> GetDescriptionValues() => new Dictionary<string,string> { ["ChoiceCount"] = ChoiceCount.ToString() };
    private static BuildSelectionManager? Manager => GodotObject.IsInstanceValid(BuildSelectionManager.Instance) ? BuildSelectionManager.Instance : null;
    public override bool CanGrant(GameActor receiver, out string reason)
    {
        if (!base.CanGrant(receiver, out reason)) return false;
        if (Manager == null) { reason="当前没有构筑管理器"; return false; }
        return Manager.CanUseReward(Service, receiver, out reason);
    }
    public override bool TryGrant(GameActor receiver, out string reason)
    {
        if (!CanGrant(receiver, out reason)) return false;
        if (RequiresChoice) { reason="需要先选择卡牌"; return false; }
        return Manager!.GrantReward(Service, receiver, out reason);
    }
    public bool BeginChoice(GameActor receiver, Action<RewardChoiceResult> completed, out string reason) =>
        Manager!.BeginRewardChoice(Service, ChoiceCount, receiver, completed, out reason);
    public void CancelChoice(GameActor receiver) => Manager?.CancelRewardSelection(receiver);
}
