using Godot;

namespace Kuros.Builds.Replica;

[GlobalClass]
public partial class ReplicaPincerEffect : ReplicaCardEffect
{
    [Export(PropertyHint.Range, "0,60,0.05")] public float Cooldown { get; set; } = 4;
    internal float Seconds => Mathf.Max(0, Value);
}
