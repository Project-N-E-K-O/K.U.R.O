using Godot;

namespace Kuros.Builds.Replica;

[GlobalClass]
public partial class ReplicaReinforcementEffect : ReplicaCardEffect
{
    internal float Rate => 1 + Mathf.Max(0, Value) * .01f;
}
