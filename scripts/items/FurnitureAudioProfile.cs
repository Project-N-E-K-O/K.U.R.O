using Godot;
using Kuros.Audio;

namespace Kuros.Items;

internal enum FurnitureSound { Pickup, Throw, Land, Impact, Break }

/// <summary>同材质的家具共用一份资源。按有效重量调音高，保留各 Cue 自身的随机音高和并发规则。</summary>
[Tool, GlobalClass]
public partial class FurnitureAudioProfile : Resource
{
    [Export] public AudioCue? Pickup { get; set; }
    /// <summary>主动投出的瞬时声。放置、受击脱手和散落不触发。</summary>
    [Export] public AudioCue? Throw { get; set; }
    /// <summary>抛物线飞行中的地面跟随声。Cue 需开启 Loop、FollowSource 和 Spatial。</summary>
    [Export] public AudioCue? Travel { get; set; }
    [Export] public AudioCue? Land { get; set; }
    [Export] public AudioCue? Impact { get; set; }
    [Export] public AudioCue? Break { get; set; }
    /// <summary>可选的独有破坏声，与主破裂声叠加。例如街机断电音。</summary>
    [Export] public AudioCue? BreakAccent { get; set; }

    [ExportGroup("Tier pitch multipliers")]
    [Export(PropertyHint.Range, "0.25,3,0.01")] public float SmallPitch { get; set; } = 1f;
    [Export(PropertyHint.Range, "0.25,3,0.01")] public float MediumPitch { get; set; } = 1f;
    [Export(PropertyHint.Range, "0.25,3,0.01")] public float LargePitch { get; set; } = 1f;

    private float PitchFor(ThrowableTier tier) => tier switch
    {
        ThrowableTier.Small => SmallPitch,
        ThrowableTier.Medium => MediumPitch,
        ThrowableTier.Large => LargePitch,
        _ => 1f
    };

    internal AudioPlayback? StartTravel(ThrowableTier tier, Node2D projection) =>
        Travel is { Loop: true, FollowSource: true, Spatial: true } cue
            ? AudioManager.Instance?.PlayAt(cue, projection, pitchMultiplier: PitchFor(tier))
            : null;

    internal void Play(FurnitureSound sound, ThrowableTier tier, World2D world, Vector2 point)
    {
        if (AudioManager.Instance is not { } audio) return;
        var cue = sound switch
        {
            FurnitureSound.Pickup => Pickup,
            FurnitureSound.Throw => Throw,
            FurnitureSound.Land => Land,
            FurnitureSound.Impact => Impact,
            FurnitureSound.Break => Break,
            _ => null
        };
        float pitch = PitchFor(tier);
        if (cue != null) audio.PlayOneShotAt(cue, world, point, pitch);
        if (sound == FurnitureSound.Break && BreakAccent != null && BreakAccent != cue)
            audio.PlayOneShotAt(BreakAccent, world, point, pitch);
    }
}
