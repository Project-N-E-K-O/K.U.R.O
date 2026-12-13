using System.Collections.Generic;
using Godot;
using Kuros.Core;

namespace Kuros.Fx;

/// <summary>记录敌人世界攻击物的来源。实例退场后仍可按来源ID清理遗留弹幕，不扫描整个场景树。</summary>
public static class EnemyAttackLifetime
{
    private const string Group = "enemy_attack_artifacts";
    private static readonly StringName OwnerId = "enemy_attack_owner_id";
    private static readonly StringName Cancelled = "enemy_attack_cancelled";

    public static void Track(Node effect, GameActor? attacker)
    {
        if (attacker is SampleEnemy && GodotObject.IsInstanceValid(attacker))
            Register(effect, attacker.GetInstanceId());
    }

    public static void Inherit(Node effect, Node source)
    {
        for (Node? node = source; node != null; node = node.GetParent())
            if (node.HasMeta(OwnerId)) { Register(effect, node.GetMeta(OwnerId).AsUInt64()); return; }
    }

    private static void Register(Node effect, ulong ownerId)
    {
        effect.SetMeta(OwnerId, ownerId);
        effect.AddToGroup(Group);
    }

    public static bool IsCancelled(Node effect)
    {
        for (Node? node = effect; node != null; node = node.GetParent())
            if (node.HasMeta(Cancelled)) return true;
        return false;
    }

    public static void Clear(SceneTree tree, IReadOnlyCollection<ulong> ownerIds)
    {
        var ids = new HashSet<ulong>(ownerIds);
        var artifacts = new List<Node>();
        foreach (Node node in tree.GetNodesInGroup(Group))
            if (node.HasMeta(OwnerId) && ids.Contains(node.GetMeta(OwnerId).AsUInt64()))
            {
                // 先标记所有节点，避免销毁父子节点时触发炸弹的退场爆炸或延迟衍生效果。
                node.SetMeta(Cancelled, true);
                node.ProcessMode = Node.ProcessModeEnum.Disabled;
                if (node is CanvasItem visual) visual.Hide();
                artifacts.Add(node);
            }
        foreach (var node in artifacts)
            if (GodotObject.IsInstanceValid(node) && !node.IsQueuedForDeletion()) node.QueueFree();
    }
}
