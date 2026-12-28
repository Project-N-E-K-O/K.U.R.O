using Godot;

namespace Kuros.Builds.Replica;

[GlobalClass]
public partial class ReplicaOptimizeEffect : ReplicaCardEffect
{
    [Export(PropertyHint.Range, "0,100,1")] public float SavingPerScan { get; set; } = 2;
    internal float Rate(float savings) => 1 - Mathf.Clamp(savings, 0, Mathf.Clamp(Value, 0, 100)) * .01f;
}
