using System;
using Godot;
using System.Collections.Generic;
using System.Linq;

namespace Kuros.Systems.Stage;

public static class RoomRoutePlanner
{
    public static List<RoomType>? Plan(StageConfig config, Dictionary<string, RoomType> rooms,
        RandomNumberGenerator rng, IReadOnlyDictionary<RoomType, int>? misses)
    {
        var capacity = rooms.Values.GroupBy(type => type).ToDictionary(group => group.Key, group => group.Count());
        var rules = ReadRules(config);
        if (rules == null) return Fail(config);
        var minimum = rules.ToDictionary(pair => pair.Key, pair => pair.Value.MinCount);
        int guaranteeSlots = config.MiddleRoomCount - minimum.Values.Sum();
        // 同时到期时优先处理缺席更久的类型，容量不足的保底保留到下一层。
        foreach (var rule in rules.Values.OrderByDescending(rule => misses?.GetValueOrDefault(rule.RoomType) ?? 0)
                     .ThenBy(rule => rule.RoomType))
            if (rule.GuaranteeAfter > 0 && rule.MaxCount != 0 && capacity.ContainsKey(rule.RoomType)
                && misses != null && misses.TryGetValue(rule.RoomType, out int count)
                && count >= rule.GuaranteeAfter && minimum[rule.RoomType] == 0 && guaranteeSlots > 0)
            {
                minimum[rule.RoomType] = 1;
                guaranteeSlots--;
            }
        if (minimum.Any(pair => pair.Value > capacity.GetValueOrDefault(pair.Key))
            || minimum.Values.Sum() > config.MiddleRoomCount) return Fail(config);

        return FindRoute(config, rules, minimum, config.MiddleRoomCount, _ => capacity, rng) ?? Fail(config);
    }

    // 每个房间实例占一个槽，前 mainRouteCount 个是有顺序的主路中间房，其余为支路。
    internal static List<RoomType>? PlanGrid(StageConfig config,
        IReadOnlyList<IReadOnlyDictionary<RoomType, int>> slotCandidates, int mainRouteCount, RandomNumberGenerator rng)
    {
        if (mainRouteCount < 0 || mainRouteCount > slotCandidates.Count) return null;
        var rules = ReadRules(config);
        if (rules == null) return null;
        var minimum = rules.ToDictionary(pair => pair.Key, pair => pair.Value.MinCount);
        var remainingCompatibleSlots = new Dictionary<RoomType, int[]>();
        foreach (var (type, count) in minimum)
        {
            if (count == 0) continue;
            var suffixCounts = new int[slotCandidates.Count + 1];
            for (int i = slotCandidates.Count - 1; i >= 0; i--)
                suffixCounts[i] = suffixCounts[i + 1] + (slotCandidates[i].GetValueOrDefault(type) > 0 ? 1 : 0);
            remainingCompatibleSlots.Add(type, suffixCounts);
        }

        return FindRoute(config, rules, minimum, slotCandidates.Count, slot => slotCandidates[slot], rng,
            mainRouteCount, remainingCompatibleSlots);
    }

    private static Dictionary<RoomType, RoomTypeRule>? ReadRules(StageConfig config)
    {
        var rules = new Dictionary<RoomType, RoomTypeRule>();
        foreach (var rule in config.MiddleRoomRules)
        {
            // 已取消的战斗分级拥有各自的配额，不能套到统一战斗池。
            if (rule != null && rule.RoomType != rule.RoomType.Normalize()) continue;
            if (rule == null || !rules.TryAdd(rule.RoomType, rule) || rule.MinCount < 0
                || rule.MaxCount < -1 || !float.IsFinite(rule.Weight) || rule.Weight < 0
                || !rule.RoomType.IsRandomMiddle()
                || (rule.MaxCount >= 0 && rule.MinCount > rule.MaxCount))
                return null;
        }
        return rules;
    }

    private static List<RoomType>? FindRoute(StageConfig config, IReadOnlyDictionary<RoomType, RoomTypeRule> rules,
        IReadOnlyDictionary<RoomType, int> minimum, int slotCount,
        Func<int, IReadOnlyDictionary<RoomType, int>> candidatesAt, RandomNumberGenerator rng,
        int? gridMainRouteCount = null, IReadOnlyDictionary<RoomType, int[]>? remainingCompatibleSlots = null)
    {
        bool isGrid = gridMainRouteCount.HasValue;
        int mainRouteCount = gridMainRouteCount ?? slotCount;
        var result = new List<RoomType>();
        var counts = new Dictionary<RoomType, int>();
        int budget = 20000;
        bool Fill()
        {
            if (--budget <= 0) return false;
            int position = result.Count;
            int remaining = slotCount - position;
            int neededSlots = 0;
            foreach (var (type, min) in minimum)
            {
                int needed = Math.Max(0, min - counts.GetValueOrDefault(type));
                if (remainingCompatibleSlots?.TryGetValue(type, out var compatible) == true && needed > compatible[position])
                    return false;
                neededSlots += needed;
            }
            if (neededSlots > remaining) return false;
            if (remaining == 0) return true;
            bool onMainRoute = position < mainRouteCount;
            int limit = onMainRoute ? config.MaxConsecutiveRoomType : 0;
            var options = new List<(RoomType Type, double Rank)>();
            foreach (var (type, available) in candidatesAt(position))
            {
                int count = counts.GetValueOrDefault(type);
                rules.TryGetValue(type, out var rule);
                int max = rule?.MaxCount ?? -1;
                int remainingScenes = isGrid ? available : available - count;
                if (remainingScenes <= 0 || (max >= 0 && count >= max)) continue;
                // 网格沿用主路按场景数、支路按类型等权的基准。仅设置数量限制不改变抽取权重。
                double weight = isGrid
                    ? (onMainRoute ? available : 1d) * (rule?.Weight ?? 1f)
                    : rule?.Weight ?? (rules.Count == 0 ? remainingScenes : 1f);
                bool needed = count < minimum.GetValueOrDefault(type);
                if (weight <= 0 && !needed) continue;
                if (limit > 0 && result.Count >= limit && result.Skip(result.Count - limit).All(item => item == type))
                    continue;
                double rank = -Math.Log(Math.Max(0.000001, rng.Randf())) / Math.Max(weight, 0.000001f);
                options.Add((type, rank));
            }
            foreach (var option in options.OrderBy(item => item.Rank))
            {
                result.Add(option.Type);
                counts[option.Type] = counts.GetValueOrDefault(option.Type) + 1;
                if (Fill()) return true;
                counts[option.Type]--;
                result.RemoveAt(result.Count - 1);
            }
            return false;
        }
        return Fill() ? result : null;
    }

    private static List<RoomType>? Fail(StageConfig config)
    {
        GD.PushWarning($"[RoomRoutePlanner] {config.StageId} 的房间数量、候选容量、保底或连续类型限制无法满足。");
        return null;
    }
}
