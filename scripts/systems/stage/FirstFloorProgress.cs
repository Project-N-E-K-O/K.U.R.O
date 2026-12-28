using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Kuros.Controllers;
using Kuros.Environments;
using Kuros.Scenes;
using Kuros.Systems.Challenges;

namespace Kuros.Systems.Stage;

// 只订阅本次装配的房间。房型决定哪些完成信号有效，挑战失败后清场不计进度。
internal sealed class FirstFloorProgress : IDisposable
{
    private readonly List<Action> _disconnect = new();

    internal FirstFloorProgress(RunSession run, Node2D player, IEnumerable<(Node Root, RoomType Type)> rooms)
    {
        foreach (var (root, type) in rooms)
        {
            void Complete()
            {
                if (!GodotObject.IsInstanceValid(player) || !player.IsInsideTree() ||
                    !GodotObject.IsInstanceValid(root) || !root.IsInsideTree() || root.IsQueuedForDeletion() ||
                    !RoomScope2D.TryResolve(player, out var scope) || scope == null) return;
                var owner = scope.GetParent();
                if (root == owner || owner.IsAncestorOf(root)) run.CompleteFirstRoom();
            }
            if (type.Normalize() == RoomType.Combat)
            {
                var remaining = Descendants(root).OfType<WaveSpawnManager>().ToHashSet();
                foreach (var waves in remaining)
                    Watch(waves, WaveSpawnManager.SignalName.AllWavesCleared, () => {
                        if (remaining.Remove(waves) && remaining.Count == 0) Complete();
                    });
            }
            else if (type == RoomType.Challenge)
            {
                foreach (var node in Descendants(root))
                    switch (node)
                    {
                        case ChallengeRoomController challenge:
                            Watch(challenge, ChallengeRoomController.SignalName.ChallengeSucceeded, Complete);
                            break;
                        case RoomCompletionController goal:
                            Watch(goal, RoomCompletionController.SignalName.Completed, Complete);
                            break;
                        case ChestAccessPolicy gate when gate is TimedChestAccess or MultiLeverChestAccess
                            && gate.GetParent() is RewardChest chest && chest.AccessPolicy == gate:
                            Watch(chest, RewardChest.SignalName.Opened, Complete);
                            break;
                    }
            }
        }
    }

    private static IEnumerable<Node> Descendants(Node root)
    {
        yield return root;
        foreach (Node child in root.GetChildren())
            foreach (var node in Descendants(child)) yield return node;
    }

    private void Watch(Node node, StringName signal, Action action)
    {
        var callback = Callable.From(action);
        node.Connect(signal, callback);
        _disconnect.Add(() => {
            if (GodotObject.IsInstanceValid(node) && node.IsConnected(signal, callback))
                node.Disconnect(signal, callback);
        });
    }

    public void Dispose()
    {
        foreach (var disconnect in _disconnect) disconnect();
        _disconnect.Clear();
    }
}
