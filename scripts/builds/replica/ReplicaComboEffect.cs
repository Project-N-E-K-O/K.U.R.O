using Godot;

namespace Kuros.Builds.Replica;

[GlobalClass]
public partial class ReplicaComboEffect : ReplicaCardEffect
{
    [Export(PropertyHint.Range, "0,60,0.05")] public float Seconds { get; set; } = 1.5f;
    internal float Rate => Mathf.Clamp(1 - Value / 100f, 0, 1);
}
