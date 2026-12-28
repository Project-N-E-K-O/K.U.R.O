using Godot;

namespace Kuros.Builds.Replica;

[GlobalClass]
public partial class ReplicaPursuitEffect : ReplicaCardEffect
{
    [Export(PropertyHint.Range, "0,2000,10,or_greater")] public float Radius { get; set; } = 600;
    [Export(PropertyHint.Range, "0,5,0.05")] public float Delay { get; set; } = .5f;
    internal float Cooldown => Mathf.Max(0, Value);
}
