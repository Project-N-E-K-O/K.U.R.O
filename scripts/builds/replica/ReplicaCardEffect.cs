using Godot;
using Kuros.Core.Effects;

namespace Kuros.Builds.Replica;

/// <summary>层数由效果控制器推进，取代、升级、跨场景恢复都读取同一组卡牌档位。</summary>
public abstract partial class ReplicaCardEffect : ActorEffect
{
    [Export] public float[] TierValues { get; set; } = System.Array.Empty<float>();
    internal float Value => TierValues.Length == 0 ? 0 : TierValues[Mathf.Clamp(CurrentStacks - 1, 0, TierValues.Length - 1)];

    protected override void OnApply() => MaxStacks = Mathf.Max(1, TierValues.Length);
}
