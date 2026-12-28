using Godot;

namespace Kuros.Builds.Replica;

[GlobalClass]
public partial class ReplicaGiantEffect : ReplicaCardEffect
{
    internal float Multiplier => Mathf.Max(1, Value);
}
