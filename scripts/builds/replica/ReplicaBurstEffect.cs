using Godot;

namespace Kuros.Builds.Replica;

[GlobalClass]
public partial class ReplicaBurstEffect : ReplicaCardEffect
{
    [Export(PropertyHint.Range, "0.1,30,0.1")] public float FadeSeconds { get; set; } = 4;
    internal float Bonus(float age) => FadeSeconds > 0 ? Mathf.Max(0, Value) * .01f * Mathf.Clamp(1 - age / FadeSeconds, 0, 1) : 0;
}
