using Godot;
using Godot.Collections;

namespace Kuros.Controllers;

/// <summary>一波的配置：同时驱动多个生成器。路径相对于所属 WaveSpawnManager。</summary>
[GlobalClass]
public partial class WaveSpawnEntry : Resource
{
    [Export] public string WaveName { get; set; } = "";
    [Export] public Array<NodePath> SpawnerPaths { get; set; } = new();
}
