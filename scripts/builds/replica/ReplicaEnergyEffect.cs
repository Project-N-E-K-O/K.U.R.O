using Godot;

namespace Kuros.Builds.Replica;

/// <summary>节能与快充共用同一场景，档位正负决定取代方向。</summary>
[GlobalClass]
public partial class ReplicaEnergyEffect : ReplicaCardEffect
{
    internal float Rate => Mathf.Max(0.01f, 1 + Value / 100f);
}
