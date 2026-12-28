using Godot;

namespace Kuros.Builds.Replica;

[GlobalClass]
public partial class ReplicaMultiEffect : ReplicaCardEffect
{
    [Export(PropertyHint.Range, "0,2,0.01")] public float FollowDelay { get; set; } = .15f;
    internal float Rate => Mathf.Max(0, 1 + Value / 100f);
}
