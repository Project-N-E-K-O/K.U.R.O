using Godot;
using System;
using System.Linq;

namespace Kuros.Companions;

[GlobalClass]
public partial class P2ProgressionRules : Resource
{
    [Export] public string CurrencyName { get; set; } = "星星";
    [Export] public int[] PermanentSlotThresholds { get; set; } = { 1, 3, 5 };
    [Export] public string[] PresetNames { get; set; } = { "方案一", "方案二", "方案三" };
    [Export] public Godot.Collections.Array<P2SupportSkillDefinition> Skills { get; set; } = new();

    internal int RewardCount(int skills) => PermanentSlotThresholds
        .Where(threshold => threshold > 0 && threshold <= skills).Distinct().Take(3).Count();

    internal P2SupportSkillDefinition? Find(string id)
    {
        if (string.IsNullOrWhiteSpace(id)) return null;
        var matches = Skills.Where(o => o?.Handler != null &&
            string.Equals(o.SkillId, id, StringComparison.OrdinalIgnoreCase)).Take(2).ToArray();
        return matches.Length == 1 && matches[0].SkillId == id ? matches[0] : null;
    }
}
