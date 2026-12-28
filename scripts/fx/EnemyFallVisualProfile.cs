using Godot;
namespace Kuros.Fx;

/// <summary>敌人坠落替身外观：每个 key（fall_guard1 等）一份骨架与基础变换。
/// 视觉组统一应用骨架与轮廓的偏移和缩放；
/// 旋转/缩放/下沉由父节点 Position 的通用 fall 动画驱动。</summary>
[GlobalClass]
public partial class EnemyFallVisualProfile : Resource
{
    [Export] public string Key { get; set; } = "";
    /// <summary>SpineSkeletonDataResource（C# 无强类型绑定，按 Resource 存储）。</summary>
    [Export] public Resource? SkeletonDataResource { get; set; }
    /// <summary>要循环播放的 Spine 动画名（默认 stun）。</summary>
    [Export] public string SpineAnimationName { get; set; } = "stun";
    /// <summary>视觉组相对于坠落动画节点的位置。</summary>
    [Export] public Vector2 SpinePosition { get; set; } = new(0, 180);
    [Export] public Vector2 SpineScale { get; set; } = new(0.33f, 0.33f);
}
