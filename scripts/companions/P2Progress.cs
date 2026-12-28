using Godot;
using System;
using System.Collections.Generic;
using Kuros.Managers;
using Map = Godot.Collections.Dictionary;

namespace Kuros.Companions;

// 每次操作从当前槽位解码独立副本，写盘成功后才替换当前数据。
internal sealed class P2Progress
{
    internal int Balance { get; private set; }
    internal const int SlotCount = 3;
    internal int Slots => SlotCount;
    private const int Version = 2;
    internal bool NeedsMigration { get; private set; }

    internal int PermanentSlots { get; private set; }
    private readonly Dictionary<string,string> _branches = new();
    private readonly Dictionary<string,string> _forms = new();
    private static string BranchKey(string id, string branch) => $"{id.Length}:{id}{branch}";
    private string FormKey(string id) => $"{Selected}/{id}";
    internal bool Owns(string id, string branch) => Unlocked.ContainsKey(id) &&
        (branch == "" || _branches.ContainsKey(BranchKey(id, branch)));
    internal string Form(string id)
    {
        var branch = _forms.GetValueOrDefault(FormKey(id), "");
        return Owns(id, branch) ? branch : "";
    }
    internal bool CanBuy { get; private set; }
    internal int Selected { get; private set; }
    internal readonly Dictionary<string,string> Unlocked = new();
    private readonly Dictionary<string,string> _loadout = new();
    private string Key(int slot) => $"{Selected}/{slot}";
    internal string SkillAt(int slot) => _loadout.GetValueOrDefault(Key(slot), "");

    internal static P2Progress Read(GameSaveData data)
    {
        var raw = data.Companion;
        int version = raw.GetValueOrDefault("version", 0).AsInt32();
        bool legacy = version < Version;
        var result = new P2Progress {
            NeedsMigration = legacy,
            Balance = Math.Max(0, raw.GetValueOrDefault("points", 0).AsInt32()),
            Selected = legacy ? 0 : Math.Max(0, raw.GetValueOrDefault("preset", 0).AsInt32()),
            CanBuy = data.HasCompletedRun
        };
        if (!legacy)
        {
            result.PermanentSlots = Math.Clamp(raw.GetValueOrDefault("permanent_slots", 0).AsInt32(), 0, 3);
            ReadMap("skills", result.Unlocked);
            ReadMap("branches", result._branches);
            ReadMap("forms", result._forms);
            ReadMap("loadout", result._loadout);
            if (version == 2) result.NeedsMigration = result.RetireGuard();
        }
#if DEBUG
        // 调试发星可早于首次出击。读档和住宅交易都要识别，花完后仍可免费切换强化方向。
        if (result.Balance > 0 || result.Unlocked.Count > 0)
            result.EnableTestPurchases();
#endif
        return result;

        void ReadMap(string key, Dictionary<string,string> output)
        {
            if (!raw.TryGetValue(key, out var entry) || entry.VariantType != Variant.Type.Dictionary) return;
            foreach (var pair in entry.AsGodotDictionary())
                output[pair.Key.AsString()] = pair.Value.AsString();
        }
    }

    // v2 曾出售挡伤。仅按历史购买记录退星，所有方案共用一份购买记录。
    private bool RetireGuard()
    {
        const string id = "support_guard";
        const int basePrice = 2, branchPrice = 4;
        bool purchased = Unlocked.Remove(id);
        if (purchased)
        {
            Credit(basePrice);
            if (_branches.ContainsKey(BranchKey(id, "boost"))) Credit(branchPrice);
            if (_branches.ContainsKey(BranchKey(id, "quick"))) Credit(branchPrice);
        }

        bool changed = purchased;
        string prefix = BranchKey(id, "");
        foreach (string key in _branches.Keys)
            if (key.StartsWith(prefix, StringComparison.Ordinal)) changed |= _branches.Remove(key);
        foreach (string key in _forms.Keys)
        {
            int slash = key.IndexOf('/');
            if (slash >= 0 && key.AsSpan(slash + 1).SequenceEqual(id)) changed |= _forms.Remove(key);
        }
        foreach (var (slot, skill) in _loadout)
            if (skill == id) changed |= _loadout.Remove(slot);
        return changed;
    }

    internal Map Encode() => new() {
        ["points"] = Balance, ["version"] = Version, ["permanent_slots"] = PermanentSlots, ["preset"] = Selected,
        ["branches"] = new Godot.Collections.Dictionary<string,string>(_branches),
        ["forms"] = new Godot.Collections.Dictionary<string,string>(_forms),
        ["skills"] = new Godot.Collections.Dictionary<string,string>(Unlocked),
        ["loadout"] = new Godot.Collections.Dictionary<string,string>(_loadout)
    };

#if DEBUG
    internal void EnableTestPurchases() => CanBuy = true;
#endif

    internal void Credit(int amount) => Balance = (int)Math.Min(int.MaxValue, (long)Balance + Math.Max(0, amount));

    private bool Spend(int cost)
    {
        if (!CanBuy || cost < 0 || cost > Balance) return false;
        Balance -= cost;
        return true;
    }

    internal bool Unlock(P2ProgressionRules rules, string id)
    {
        if (Unlocked.ContainsKey(id) || rules.Find(id) is not { } skill || !Spend(skill.UnlockPrice)) return false;
        Unlocked.Add(id, "");
        PermanentSlots = Math.Max(PermanentSlots, rules.RewardCount(Unlocked.Count));
        return true;
    }

    internal bool BuyBranch(P2ProgressionRules rules, string id, string branch)
    {
        if (!Unlocked.ContainsKey(id) || Owns(id, branch) ||
            rules.Find(id)?.FindBranch(branch) is not { } option || !Spend(option.Price)) return false;
        _branches.Add(BranchKey(id, branch), branch);
        _forms[FormKey(id)] = branch;
        return true;
    }

    internal bool SwitchForm(P2ProgressionRules rules, string id, string branch)
    {
        if (!Owns(id, branch) || Form(id) == branch || rules.Find(id) is not { } skill ||
            (branch != "" && skill.FindBranch(branch) == null)) return false;
        _forms[FormKey(id)] = branch;
        return true;
    }

    internal bool Select(P2ProgressionRules rules, int preset)
    {
        if ((uint)preset >= rules.PresetNames.Length || preset == Selected) return false;
        Selected = preset;
        return true;
    }

    internal bool Equip(P2ProgressionRules rules, int slot, string id)
    {
        if ((uint)slot >= Slots || SkillAt(slot) == id) return false;
        if (id == "") return _loadout.Remove(Key(slot));
        if (!Unlocked.ContainsKey(id) || rules.Find(id) == null) return false;
        for (int i = 0; i < Slots; i++)
            if (SkillAt(i) == id) return false;
        _loadout[Key(slot)] = id;
        return true;
    }
}
