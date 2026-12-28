using Godot;

namespace Kuros.Builds.Replica;

[GlobalClass]
public partial class ReplicaLingerEffect : ReplicaCardEffect
{
    internal float Seconds => Mathf.Max(0, Value);
}
