using Godot;

namespace Kuros.Controllers;

/// <summary>
/// EnemySpawnManager 的生成变体：敌人场景 + 入树前的根/子节点属性覆盖。
/// EnemySpawnManager.EnemyVariants 非空时优先于旧的 EnemyScene/EnemyScenes 配置。
/// </summary>
[GlobalClass]
public partial class EnemySpawnVariant : Resource
{
    [Export] public PackedScene? Scene { get; set; }
    [Export] public Godot.Collections.Array<EnemyPropertyOverride> Overrides { get; set; } = new();
}
