using Godot;

namespace Kuros.Core;

/// <summary>目标侧的引力牵引能力；与伤害阵营、普通击退和物品拾取权限独立。</summary>
public interface IGravityPullable
{
    bool AllowGravityPull { get; }
    bool CanBeGravityPulled { get; }
    Vector2 GravityPullPosition { get; }

    /// <summary>地面位移与角色速度拉扯请求。静置家具和受损物只接受地面位移，保持静置物理模式。</summary>
    void ApplyGravityPull(Vector2 displacement, Vector2 velocityChange, float velocityDamping, uint obstacleMask);
}
