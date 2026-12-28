using Godot;
using System;
using System.Collections.Generic;
using System.Linq;

namespace Kuros.Systems.Puzzles;

public enum PuzzleTier { Simple, Normal, Hard }

/// <summary>单次结果只保存值，重放使用有序 ID，不持有或修改共享改动资源。</summary>
public sealed class PuzzleSelection
{
    private readonly Dictionary<PuzzleVariable, float> _values;
    public PuzzleTier Tier { get; }
    public string[] Ids { get; }

    internal PuzzleSelection(params PuzzleModifier[] changes)
    {
        Tier = (PuzzleTier)changes.Length;
        Ids = changes.Select(change => change.Id).ToArray();
        _values = changes.ToDictionary(change => change.Variable, change => change.Value);
    }

    public bool Has(PuzzleVariable variable) => _values.ContainsKey(variable);
    public bool TryGetValue(PuzzleVariable variable, out float value) => _values.TryGetValue(variable, out value);
    public float GetValue(PuzzleVariable variable, float fallback) => _values.GetValueOrDefault(variable, fallback);
}

[Tool, GlobalClass]
public partial class PuzzleDifficultyProfile : Resource
{
    [Export] public PuzzleKind Kind { get; set; } = PuzzleKind.MultiLever;
    /// <summary>使用拉杆的房型共用的基础回弹时长。</summary>
    [Export(PropertyHint.Range, "0.1,60,0.1,or_greater")] public float BaseLeverSeconds { get; set; } = 5;
    [Export] public Godot.Collections.Array<PuzzleModifier> Modifiers { get; set; } = new();

    /// <summary>抽档前可查询，空结果表示连基础配置都无效。抽取和强制重放使用同一份筛选逻辑。</summary>
    public PuzzleTier[] AvailableTiers(out string diagnostic) =>
        Options(out diagnostic).Select(s => s.Tier).Distinct().ToArray();

    public bool TryForce(string[] ids, out PuzzleSelection selection, out string diagnostic)
    {
        var options = Options(out diagnostic);
        if (ids != null && ids.Length <= 2)
        {
            var key = ids.Order(StringComparer.Ordinal).ToArray();
            foreach (var option in options)
                if (option.Ids.SequenceEqual(key)) { selection = option; return true; }
        }
        selection = null!;
        diagnostic += $"无效的解谜改动组合 [{string.Join("+", ids ?? [])}]。";
        return false;
    }

    public bool TrySelect(PuzzleTier tier, int seed, out PuzzleSelection selection, out string diagnostic)
    {
        var options = Options(out diagnostic);
        var choices = options.Where(o => o.Tier == tier).ToArray();
        if (choices.Length == 0)
        {
            selection = null!;
            diagnostic += $"无法生成解谜档位 {tier}。";
            return false;
        }
        using var rng = new RandomNumberGenerator { Seed = unchecked((ulong)seed) };
        if (tier == PuzzleTier.Hard)
        {
            // 与普通档使用相同的首抽。首项没有搭档时，只从可配对的合法单项中重选一次。
            var singles = options.Where(o => o.Tier == PuzzleTier.Normal).Select(o => o.Ids[0]).ToArray();
            var first = singles[rng.RandiRange(0, singles.Length - 1)];
            bool HasPartner(string id) => choices.Any(o => o.Ids.Contains(id));
            if (!HasPartner(first))
            {
                var eligible = singles.Where(HasPartner).ToArray();
                first = eligible[rng.RandiRange(0, eligible.Length - 1)];
            }
            choices = choices.Where(o => o.Ids.Contains(first)).ToArray();
        }
        selection = choices[rng.RandiRange(0, choices.Length - 1)];
        return true;
    }

    private List<PuzzleSelection> Options(out string diagnostic)
    {
        if (!Enum.IsDefined(Kind))
        {
            diagnostic = $"未知的解谜类型 [{Kind}]，没有可用解谜档位。";
            return [];
        }
        if (Kind is PuzzleKind.MultiLever or PuzzleKind.PitCrossing or PuzzleKind.PlatformRelay && (!float.IsFinite(BaseLeverSeconds) || BaseLeverSeconds < .1f))
        {
            diagnostic = "基础回弹时长无效，没有可用解谜档位。";
            return [];
        }
        var issues = new List<string>();
        var valid = new SortedDictionary<string, PuzzleModifier>(StringComparer.Ordinal);
        var ambiguous = new HashSet<string>();
        foreach (var change in Modifiers ?? new())
        {
            if (!IsInstanceValid(change) || !change.IsValid(this))
            {
                issues.Add($"跳过 {Kind} 的无效解谜改动 [{(IsInstanceValid(change) ? change.Id : "空资源")}]。");
                continue;
            }
            if (ambiguous.Contains(change.Id)) continue;
            if (valid.TryAdd(change.Id, change) || change.Equivalent(valid[change.Id])) continue;
            valid.Remove(change.Id);
            ambiguous.Add(change.Id);
            issues.Add($"改动 [{change.Id}] 存在不同定义，已排除。");
        }
        // 只考察无序对 i < j。依赖另一项的改动可以成为第二项，互相依赖则无法从普通升到困难。
        var changes = valid.Values.ToArray();
        var results = new List<PuzzleSelection> { new() };
        foreach (var change in changes)
        {
            if (change.Requires.Length == 0) results.Add(new(change));
            else if (!changes.Any(change.CanPair))
                issues.Add($"改动 [{change.Id}] 无法满足依赖 [{string.Join("+", change.Requires)}]。");
        }
        for (int i = 0; i < changes.Length; i++)
            for (int j = i + 1; j < changes.Length; j++)
                if (changes[i].CanPair(changes[j])) results.Add(new(changes[i], changes[j]));
        if (results.All(o => o.Tier != PuzzleTier.Normal)) issues.Add("无合法单项，普通档不可用。");
        if (results.All(o => o.Tier != PuzzleTier.Hard)) issues.Add("无兼容双项，困难档不可用。");
        diagnostic = string.Concat(issues);
        return results;
    }
}
