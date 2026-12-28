using Godot;

namespace Kuros.Builds.Replica;

/// <summary>以实际生成场景匹配型号。重命名、重新挂载和同型号的多次生成不影响选取。</summary>
[GlobalClass]
public partial class ReplicaCatalog : Resource
{
    [Export] public Godot.Collections.Array<ReplicaModel> Models { get; set; } = new();

    public ReplicaModel? Find(SampleEnemy enemy)
    {
        if (!IsInstanceValid(enemy) || enemy.IsQueuedForDeletion() || !enemy.SupportsCombatProfile
            || enemy.CombatProfile != null || string.IsNullOrEmpty(enemy.SceneFilePath)) return null;

        string path = enemy.SceneFilePath;
        foreach (var model in Models)
            if (IsInstanceValid(model) && model.Scannable && IsInstanceValid(model.EnemyScene) && model.EnemyScene.ResourcePath == path)
                return model;
        return null;
    }
}
