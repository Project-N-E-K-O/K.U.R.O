using Godot;

namespace Kuros.Fx;

/// <summary>一档破坏表现；数量和范围直接读取配置，不从贴图面积推算。</summary>
[GlobalClass]
public partial class DestroySmokeTierProfile : Resource
{
    [Export(PropertyHint.Range, "0,32,1")] public int DebrisCount { get; set; } = 5;
    /// <summary>碎片集中从中心附近出发；单位为像素，不再铺满家具范围。</summary>
    [Export] public Vector2 DebrisLaunchArea { get; set; } = new(12, 8);
    /// <summary>向上扇形发射的初速度区间，单位为世界像素/秒。</summary>
    [Export] public Vector2 DebrisSpeedRange { get; set; } = new(520, 760);
    /// <summary>相对竖直向上的最大偏角；小于90保证初始运动向上。</summary>
    [Export(PropertyHint.Range, "0,85,1")] public float DebrisSpreadAngle { get; set; } = 65;
    [Export(PropertyHint.Range, "100,4000,50")] public float DebrisGravity { get; set; } = 1550;
    [Export(PropertyHint.Range, "0.1,3,0.05")] public float DebrisLifetime { get; set; } = 1.2f;
    [Export(PropertyHint.Range, "0,16,1")] public int SmokeCount { get; set; } = 4;
    [Export] public Vector2 SmokeSpread { get; set; } = new(240, 150);
    /// <summary>烟团从中心向外飘散的速度，区别于烟团贴图大小。</summary>
    [Export] public Vector2 SmokeSpeedRange { get; set; } = new(110, 200);
    [Export(PropertyHint.Range, "0.1,3,0.05")] public float SmokeLifetime { get; set; } = .6f;
    /// <summary>出烟持续时间；0同时爆发，不延迟第一团烟雾。</summary>
    [Export(PropertyHint.Range, "0,0.5,0.01")] public float SmokeSpawnDuration { get; set; } = .05f;
    [Export] public Vector2 SmokeSizeRange { get; set; } = new(110, 180);
    [Export(PropertyHint.Range, "0,16,1")] public int SparkCount { get; set; } = 5;
    [Export] public Vector2 SparkSpread { get; set; } = new(120, 80);
    /// <summary>世界空间的径向速度；节点缩放只保留作视觉配置，不放大发射速度。</summary>
    [Export] public Vector2 SparkSpeedRange { get; set; } = new(200, 300);
    [Export(PropertyHint.Range, "0.05,2,0.01")] public float SparkLifetime { get; set; } = .4f;
    [Export(PropertyHint.Range, "0,600,5")] public float FlashSize { get; set; } = 220;
}
