using Godot;

namespace Kuros.Builds.Replica;

[GlobalClass]
public partial class ReplicaCalibrationEffect : ReplicaCardEffect
{
    [Export(PropertyHint.Range, "0,100,1")] public float BonusPerScan { get; set; } = 15;
    internal int Limit => Mathf.Max(0, Mathf.RoundToInt(Value));
    internal float Bonus(int scans) => Mathf.Min(scans, Limit) * BonusPerScan * .01f;
}
