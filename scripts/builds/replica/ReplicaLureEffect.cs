using Godot;

namespace Kuros.Builds.Replica;

/// <summary>每个投影独立引敌，所有投影共享受击扣电间隔。</summary>
[GlobalClass]
public partial class ReplicaLureEffect : ReplicaCardEffect
{
    [Export(PropertyHint.Range, "1,2000,1,or_greater")] public float Radius { get; set; } = 420;
    [Export(PropertyHint.Range, "0.05,2,0.05")] public float SearchInterval { get; set; } = .2f;
    [Export(PropertyHint.Range, "0,100,1")] public float CostPercent { get; set; } = 4;
    [Export(PropertyHint.Range, "0.05,5,0.05")] public float HitInterval { get; set; } = .5f;
    internal int Capacity => Mathf.Max(0, Mathf.RoundToInt(Value));
}
