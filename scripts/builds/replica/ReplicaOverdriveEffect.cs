using Godot;

namespace Kuros.Builds.Replica;

[GlobalClass]
public partial class ReplicaOverdriveEffect : ReplicaCardEffect
{
    [Export] public float[] ActionSpeedValues { get; set; } = System.Array.Empty<float>();
    [Export(PropertyHint.Range, "0,200,1")] public float ExtraDrainPercent { get; set; } = 40;
    internal float ActionRate => ActionSpeedValues.Length == 0 ? 1f
        : 1f + Mathf.Max(0, ActionSpeedValues[Mathf.Clamp(CurrentStacks - 1, 0, ActionSpeedValues.Length - 1)]) * .01f;
    internal float CooldownRate => 1 - Mathf.Clamp(Value, 0, 100) * .01f;
    internal float DrainRate => 1 + Mathf.Max(0, ExtraDrainPercent) * .01f;
}
