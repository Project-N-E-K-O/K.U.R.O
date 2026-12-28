using Godot;

namespace Kuros.Builds.Replica;

[GlobalClass]
public partial class ReplicaRangeEffect : ReplicaCardEffect
{
    internal float Bonus => Mathf.Max(0, Value / 100f);
}
