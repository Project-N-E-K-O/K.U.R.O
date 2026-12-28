using Godot;

namespace Kuros.Audio;

/// <summary>公共交互反馈。只提供声音资源，窗口、接令和到账时机由实际交互对象判断。</summary>
[GlobalClass]
public partial class CooperationAudioProfile : Resource
{
    [ExportGroup("Companion")]
    [Export] public AudioCue? YuiAccept { get; set; }
    [Export] public AudioCue? RewardDeliver { get; set; }

    [ExportGroup("Mechanism")]
    [Export] public AudioCue? LeverPress { get; set; }
    [Export] public AudioCue? LeverRelease { get; set; }
    [Export] public AudioCue? ChestReady { get; set; }
    [Export] public AudioCue? ChestExpire { get; set; }

    [ExportGroup("Chest and rewards")]
    [Export] public AudioCue? ChestOpen { get; set; }
    [Export] public AudioCue? ChestDispense { get; set; }
    [Export] public AudioCue? CoinCredit { get; set; }
    [Export] public AudioCue? RewardGrant { get; set; }
}
