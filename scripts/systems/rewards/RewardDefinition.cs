using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using Godot;
using Kuros.Core;

namespace Kuros.Systems.Rewards;

/// <summary>可复用的奖励内容。负责自身展示参数和发放，不包含售价、商店库存或房间生成。</summary>
[Tool, GlobalClass]
public abstract partial class RewardDefinition : Resource
{
    [ExportGroup("Identity")]
    [Export] public string RewardId { get; set; } = "";
    /// <summary>留空使用内容默认名称，例如武器 ItemDefinition 的名称。</summary>
    [Export] public string DisplayName { get; set; } = "";
    [ExportGroup("Presentation")]
    [Export] public Texture2D? Icon { get; set; }
    /// <summary>留空使用默认说明；模板中的参数与实际发放共用同一份数据。</summary>
    [Export(PropertyHint.MultilineText)] public string DescriptionTemplate { get; set; } = "";

    public abstract bool IsValid { get; }
    public virtual string GetDisplayName() => string.IsNullOrWhiteSpace(DisplayName) ? RewardId : DisplayName;
    public virtual Texture2D? GetIcon() => Icon;
    protected abstract string GetDefaultDescription();
    protected virtual IReadOnlyDictionary<string, string> GetDescriptionValues() => new Dictionary<string, string>();

    public string GetDescription()
    {
        if (string.IsNullOrWhiteSpace(DescriptionTemplate)) return GetDefaultDescription();
        var values = GetDescriptionValues();
        return Regex.Replace(DescriptionTemplate, @"\{([A-Za-z][A-Za-z0-9_]*)\}", match =>
            values.TryGetValue(match.Groups[1].Value, out string? value) ? value
                : throw new InvalidOperationException($"Reward '{RewardId}' has an unknown description parameter: {match.Value}"));
    }

    /// <summary>抽取时生成独立配置快照；图标/物品资源继续复用，数值与模板冻结在本次商品中。</summary>
    public virtual RewardDefinition? Resolve(RandomNumberGenerator random) => IsValid ? (RewardDefinition)Duplicate() : null;

    public virtual bool CanGrant(GameActor receiver, out string reason)
    {
        if (!IsValid) { reason = "奖励配置无效"; return false; }
        if (!GodotObject.IsInstanceValid(receiver) || !receiver.IsInsideTree() || receiver.IsQueuedForDeletion() || receiver.IsDeadOrDying)
        { reason = "当前无法领取奖励"; return false; }
        reason = "";
        return true;
    }

    public abstract bool TryGrant(GameActor receiver, out string reason);
}
