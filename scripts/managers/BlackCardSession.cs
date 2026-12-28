using System;
using System.Collections.Generic;
using Godot;
using Kuros.Systems;

namespace Kuros.Managers;

/// <summary>
/// 黑卡效果显式声明支持反复装卸。OnApply 只挂可撤销的能力，OnRemoved 对称清理。
/// 即时发奖、治疗等一次性效果不得作为黑卡效果。
/// </summary>
public interface IBlackCardEffect { }

/// <summary>由当前交互实例判定同房、距离与交互权限，在打开及提交时复查。</summary>
public interface IBlackCardSource
{
    bool CanUseBlackCards(SamplePlayer player);
}

/// <summary>一个终端与一个玩家的操作凭据。关闭不会消耗本层的领取机会。</summary>
public sealed class BlackCardSession
{
    private readonly BuildSelectionManager _builds;
    internal readonly SamplePlayer Player;
    internal readonly Node Source;
    internal readonly object Floor;
    internal readonly BuildCoreDefinition? Core;

    private readonly IReadOnlyList<BuildEffectDefinition> _options;
    public IReadOnlyList<BuildEffectDefinition> Options => Claimed ? Array.Empty<BuildEffectDefinition>() : _options;
    public bool Claimed { get; internal set; }
    public bool IsCompensation => Core == null;
    public int CompensationAmount => IsCompensation ? _builds.BlackCardCompensation?.MinimumAmount ?? 0 : 0;

    internal BlackCardSession(BuildSelectionManager builds, SamplePlayer player, Node source, object floor,
        BuildCoreDefinition? core, bool claimed, BuildEffectDefinition[] options)
    {
        _builds = builds;
        Player = player;
        Source = source;
        Floor = floor;
        Core = core;
        Claimed = claimed;
        _options = Array.AsReadOnly(options);
    }

    public bool TryClaim(BuildEffectDefinition card, out string reason)
    {
        if (card == null) { reason = "请选择一项协议"; return false; }
        return _builds.ClaimBlackReward(this, card, out reason);
    }

    public bool TryClaimCompensation(out string reason) =>
        _builds.ClaimBlackReward(this, null, out reason);

    /// <summary>按槽位顺序提交整组 ID，原组合在验证失败时保持不变。</summary>
    public bool TrySetLoadout(IReadOnlyList<string> ids, out string reason) =>
        _builds.SetBlackLoadout(this, ids, out reason);

    public void Close() => _builds.CloseBlackSession(this);
}
