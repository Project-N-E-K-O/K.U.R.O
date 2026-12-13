using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Kuros.Systems.Challenges;

namespace Kuros.Systems.Stage;
public enum ChallengeKind { Combat, Puzzle }

/// <summary>先按子类型权重选组，具体场景数量不改变组概率；不加载或实例化房间。</summary>
public static class ChallengeRoomSelection
{
    public static bool IsEnabled(RoomDefinition definition, StageConfig config) => Weight(definition.ChallengeKind,config) > 0;
    public static ChallengeKind? PickKind(IEnumerable<RoomDefinition> definitions, StageConfig config, RandomNumberGenerator random)
    {
        var kinds = definitions.Select(d=>d.ChallengeKind).Distinct().Where(kind => Weight(kind,config) > 0).ToArray();
        if (kinds.Length == 0) return null;
        double roll = random.Randf() * kinds.Sum(kind=>Weight(kind,config));
        foreach (var kind in kinds) { roll -= Weight(kind,config); if (roll < 0) return kind; }
        return kinds[^1];
    }
    private static double Weight(ChallengeKind kind, StageConfig config)
    {
        float value = kind == ChallengeKind.Combat ? config.CombatChallengeWeight : config.PuzzleChallengeWeight;
        return float.IsFinite(value) && value > 0 ? value : 0;
    }
    public static IReadOnlyList<string> OrderLinear(IEnumerable<RoomDefinition> candidates, StageConfig config, RandomNumberGenerator random)
    {
        var all = candidates.ToArray();
        var preferred = PickKind(all,config,random);
        if (preferred == null) return Array.Empty<string>();
        return all.Where(d=>Weight(d.ChallengeKind,config)>0).OrderBy(d=>d.ChallengeKind==preferred?0:1)
            .ThenBy(_=>random.Randi()).Select(d=>d.ScenePath).ToArray();
    }
    /// <summary>上层在入树前传入本地玩法上下文；不由房间反查会话或目录。</summary>
    public static void ConfigureContext(Node room, ChallengeSettings? settings)
    {
        if (settings == null) return;
        if (room is ChallengeRoomController challenge) challenge.ConfigureSettings(settings);
        foreach (Node child in room.GetChildren()) ConfigureContext(child,settings);
    }
}
