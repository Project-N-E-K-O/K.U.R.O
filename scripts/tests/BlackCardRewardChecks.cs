#if DEBUG
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using Kuros.Managers;
using Kuros.Systems;
using Kuros.Systems.Rewards;

public partial class BlackCardProbe
{
    private async Task CheckOrdinaryRewards(BuildSelectionManager build, SamplePlayer player)
    {
        // 直接检查窗口所用的抽取结果和提交回调，抽取量超过全池，避免按概率碰到黑卡才报错。
        T Invoke<T>(string method, params object?[] args) => (T)typeof(BuildSelectionManager)
            .GetMethod(method, BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(build, args)!;
        RewardChoice Choice(BuildServiceKind kind, BuildEffectDefinition card) =>
            Invoke<RewardChoice>("CreateRewardChoice", kind, card, player);
        static bool Ordinary(BuildEffectDefinition card) =>
            card.Rarity is BuildRarity.Common or BuildRarity.Rare or BuildRarity.Epic;
        BuildEffectDefinition[] HeldOrdinary() => build.PickedEffectIds.Keys
            .Select(id => build.FindEffectById(id)!).Where(Ordinary).ToArray();
        var history = build.PickHistory.Where(record => build.FindEffectById(record.EffectId)?.Rarity == BuildRarity.Black)
            .Select(record => (record.EffectId, record.BlackSlot, record.Active, record.Stacks));

        var black = build.BlackCardPool.Where(card => build.ActiveStacksOf(card.EffectId) > 0).ToArray();
        var initialHistory = history.ToArray();
        var spare = build.FindEffectById(initialHistory.First(record => !record.Active).EffectId)!;
        var effects = player.EffectController!;
        var original = black.ToDictionary(card => card.EffectId, card => effects.GetEffect(card.EffectId));
        void CheckBlackUnchanged(string operation)
        {
            Check(original.All(pair => pair.Value != null && effects.GetEffect(pair.Key) == pair.Value
                && build.ActiveStacksOf(pair.Key) == 1 && build.PickedEffectIds[pair.Key] == 1)
                && history.SequenceEqual(initialHistory) && effects.GetEffect(spare.EffectId) == null,
                operation + " preserves black effects, slots, ranks and reserve cards");
        }

        Check(!build.IsSelectionActive && black.Length == 2 && build.PickedEffectIds.Count == 2
            && black.All(card => card.Rarity == BuildRarity.Black && !card.IsOrdinary && card.MaxStacks > 1),
            "only two black cards are held, both below their configured stack limits");
        Check(!build.HasUpgradeableCard && !build.CanUseReward(BuildServiceKind.UpgradeRandom, player, out _)
            && !build.GrantReward(BuildServiceKind.UpgradeRandom, player, out _)
            && !build.CanUseReward(BuildServiceKind.ReplaceOne, player, out _)
            && !build.CanUseReward(BuildServiceKind.ReplaceAll, player, out _)
            && !build.GrantReward(BuildServiceKind.ReplaceAll, player, out _),
            "black cards alone cannot unlock upgrades or replacements");

        var common = build.FindEffectById("BuildMachine_A_001")!;
        var excluded = build.FindEffectById("BuildMachine_A_004")!;
        // 模拟 Inspector 误接普通池。保留有效的构筑类别和权重，使单靠类别/权重过滤无法通过。
        var misplaced = (BuildEffectDefinition)spare.Duplicate();
        misplaced.EffectId += "_WrongPool";
        misplaced.BuildClass = common.BuildClass;
        misplaced.Weight = 100;
        build.EffectPool.Add(misplaced);
        try
        {
            int count = build.EffectPool.Count + 1;
            var all = Invoke<List<BuildEffectDefinition>>("RandomCards", count, null);
            Check(all.Contains(common) && all.Contains(excluded) && all.All(Ordinary),
                "ordinary rewards exclude even a high-weight matching black card in the wrong pool");
            Check(!build.DebugPick(player, build.EffectPool.IndexOf(misplaced))
                && build.ActiveStacksOf(misplaced.EffectId) == 0, "direct ordinary selection refuses a misplaced black card");
            foreach (var service in new[] { BuildServiceKind.Reserve, BuildServiceKind.Exclude, BuildServiceKind.TrialEpic })
            {
                var invalid = Choice(service, misplaced);
                Check(!invalid.Validate().Success && !invalid.Grant().Success, service + " rejects a black choice on commit");
            }
            Check(build.PendingReservations == 0 && build.ExcludedCards.Count == 0 && build.TrialCards.Count == 0,
                "invalid choices leave service state untouched");
            Check(Choice(BuildServiceKind.Reserve, common).Grant().Success
                && Choice(BuildServiceKind.Exclude, excluded).Grant().Success
                && build.GrantReward(BuildServiceKind.GuaranteeRare, player, out _)
                && build.GrantReward(BuildServiceKind.GuaranteeEpic, player, out _),
                "ordinary reservation, exclusion and both guarantees still work");
            var first = Invoke<List<BuildEffectDefinition>>("BeginUpgradeOptions", 3);
            Check(first.Count == 3 && first[0] == common && first[1].Rarity == BuildRarity.Rare
                && first.All(Ordinary) && !first.Contains(excluded) && build.PendingReservations == 0
                && build.PendingGuarantees == 1, "upgrade keeps the reserved and rare slots");
            var refreshed = Invoke<List<BuildEffectDefinition>>("UpgradeOptions", count, first.Select(c => c.EffectId).ToList());
            Check(refreshed.Count == all.Count - 1 && refreshed[0] == common && refreshed[1] == first[1]
                && refreshed.All(Ordinary) && !refreshed.Contains(excluded) && build.PendingGuarantees == 1,
                "exhaustive refresh keeps both slots, never fills with black or excluded cards");
            var next = Invoke<List<BuildEffectDefinition>>("BeginUpgradeOptions", count);
            Check(next.Count == refreshed.Count && next[0].Rarity == BuildRarity.Epic && next.All(Ordinary)
                && build.PendingGuarantees == 0, "next upgrade consumes only the epic guarantee");
        }
        finally
        {
            build.EffectPool.Remove(misplaced);
        }

        var trials = Invoke<List<BuildEffectDefinition>>("TrialCandidates");
        Check(trials.Count > 0 && trials.All(card => card.Rarity == BuildRarity.Epic)
            && Choice(BuildServiceKind.TrialEpic, trials[0]).Grant().Success
            && build.TrialCards.Contains(trials[0].EffectId), "epic trial installs an ordinary epic");
        build.ExpireTrialRewards();
        await Frames(2);
        Check(build.TrialCards.Count == 0 && effects.GetEffect(trials[0].EffectId) == null, "trial expires");
        CheckBlackUnchanged("trial expiration");

        Check(build.DebugPick(player, build.EffectPool.IndexOf(common)) && build.HasUpgradeableCard
            && build.GrantReward(BuildServiceKind.UpgradeRandom, player, out _)
            && build.ActiveStacksOf(common.EffectId) == 2, "random upgrade advances the only ordinary card");
        var targets = Invoke<List<BuildEffectDefinition>>("ReplacementTargets");
        var invalidReplace = Choice(BuildServiceKind.ReplaceOne, black[0]);
        Check(targets.Count == 1 && targets[0] == common && !invalidReplace.Validate().Success
            && !invalidReplace.Grant().Success, "single replacement cannot select or remove a black card");
        Check(Choice(BuildServiceKind.ReplaceOne, common).Grant().Success && build.ActiveStacksOf(common.EffectId) == 0
            && HeldOrdinary().Single().Rarity == BuildRarity.Common, "single replacement preserves ordinary rarity");
        CheckBlackUnchanged("ordinary upgrade and single replacement");

        var rare = build.FindEffectById("BuildMachine_A_006")!;
        Check(build.DebugPick(player, build.EffectPool.IndexOf(rare)), "add a second ordinary rarity");
        var before = HeldOrdinary();
        Check(before.Length == 2 && build.CanUseReward(BuildServiceKind.ReplaceAll, player, out _)
            && build.GrantReward(BuildServiceKind.ReplaceAll, player, out _), "mixed inventory allows full replacement");
        await Frames(2);
        var after = HeldOrdinary();
        Check(before.All(card => build.ActiveStacksOf(card.EffectId) == 0 && effects.GetEffect(card.EffectId) == null)
            && after.Length == 2 && after.Any(card => card.Rarity == BuildRarity.Common)
            && after.Any(card => card.Rarity == BuildRarity.Rare) && build.PickedEffectIds.Count == 4,
            "full replacement changes only ordinary cards and preserves their rarities");
        CheckBlackUnchanged("full replacement");
    }
}
#endif
