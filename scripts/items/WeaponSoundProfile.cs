using Godot;
using Godot.Collections;
using Kuros.Audio;

namespace Kuros.Items;

/// <summary>投掷效果在进树前接收原武器的配置。飞行中换槽不改变效果的音色。</summary>
public interface IThrowWeaponSoundReceiver
{
    void SetWeaponSound(WeaponSoundProfile? source);
}

/// <summary>单件武器的出手和回收短音。空项沿用公共武器配置。</summary>
[Tool, GlobalClass]
public partial class WeaponSoundProfile : Resource
{
    /// <summary>普通攻击的默认声音，挥空也会播放。</summary>
    [Export] public AudioCue? Attack { get; set; }
    /// <summary>按 Spine 的 hit 段编号配置，索引 0 对应第 1 段。空项或超出范围时沿用 Attack。</summary>
    [Export] public Array<AudioCue> AttackSteps { get; set; } = new();
    /// <summary>成功投出时在出手位置播放。</summary>
    [Export] public AudioCue? Throw { get; set; }
    /// <summary>实际接回时在接触位置播放。</summary>
    [Export] public AudioCue? Return { get; set; }

    internal AudioCue? ResolveAttack(int hitStep)
    {
        if (hitStep > 0 && hitStep <= AttackSteps.Count &&
            AttackSteps[hitStep - 1] is { Stream: not null, Loop: false } step)
            return step;
        return Attack is { Stream: not null, Loop: false } ? Attack : null;
    }
}
