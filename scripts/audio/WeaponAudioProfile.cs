using Godot;
using Godot.Collections;
using Kuros.Items;

namespace Kuros.Audio;

/// <summary>按武器定义选择出手音。命中和反制由战斗结果单独触发。</summary>
[GlobalClass]
public partial class WeaponAudioProfile : Resource
{
    /// <summary>徒手和未配置挥动音的武器使用此音效。</summary>
    [Export] public AudioCue? Unarmed { get; set; }
    [Export] public AudioCue? Throw { get; set; }
    /// <summary>实际接住返回的武器时播放。普通冷却归零不触发。</summary>
    [Export] public AudioCue? Return { get; set; }

    /// <summary>按武器标签匹配挥动音。多项命中时使用列表中第一项。</summary>
    [Export] public Dictionary<string, AudioCue> SwingByTag { get; set; } = new();
    /// <summary>用物品资源的 ItemId 覆盖该件武器的挥动或投掷音。</summary>
    [Export] public Dictionary<string, AudioCue> ItemOverrides { get; set; } = new();

    public AudioCue? ResolveSwing(ItemDefinition? weapon, int hitStep = 1)
    {
        // 手持投掷物时若走了普通攻击回退，不能误播投掷音。
        if (weapon == null || weapon.IsThrowable) return Unarmed;
        if (weapon.WeaponAudio?.ResolveAttack(hitStep) is { } step) return step;
        if (OverrideFor(weapon) is { } specific) return specific;
        foreach (var pair in SwingByTag)
            if (pair.Value?.Stream != null && weapon.HasTag(pair.Key)) return pair.Value;
        return Unarmed;
    }

    public AudioCue? ResolveThrow(ItemDefinition weapon)
    {
        if (!weapon.IsThrowWeapon) return null;
        return AtPoint(weapon.WeaponAudio?.Throw) ?? AtPoint(OverrideFor(weapon)) ?? Throw;
    }

    public AudioCue? ResolveReturn(WeaponSoundProfile? source) => AtPoint(source?.Return) ?? Return;

    // 投掷、回收使用事发位置，不依赖之后仍然存在的声源。
    private static AudioCue? AtPoint(AudioCue? cue) =>
        cue is { Stream: not null, Loop: false, FollowSource: false } ? cue : null;

    private AudioCue? OverrideFor(ItemDefinition weapon) =>
        ItemOverrides.TryGetValue(weapon.ItemId, out var cue) && cue?.Stream != null ? cue : null;
}
