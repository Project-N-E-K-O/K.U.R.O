#if DEBUG
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using Kuros.Builds.BuildCore;
using Kuros.Core.Effects;
using Kuros.Managers;
using Kuros.Systems;
using Kuros.Systems.Rewards;

public partial class BlackCardTestSource : Node, IBlackCardSource
{
    public bool Allowed = true;
    public bool CanUseBlackCards(SamplePlayer player) => Allowed;
}

public partial class BlackCardProbe : Node
{
    private static int _checks;
    private static void Check(bool flag, string message)
    {
        if (!flag) throw new InvalidOperationException(message);
        _checks++;
    }

    private async Task Frames(int count)
    {
        for (int i = 0; i < count; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
    }

    // 仅在独立测试进程的内存中创建三组六张。复用真实的可卸载修改器来观测效果生命周期。
    internal static void AddTestCards(BuildSelectionManager build)
    {
        var modifier = GD.Load<PackedScene>("res://scenes/tests/BlackCardTestEffect.tscn");
        foreach (var core in build.CorePool)
        foreach (var donor in build.CorePool.Where(d => d != core))
        foreach (var source in build.EffectPool.Where(c => c.BuildClass == donor.BuildClass && c.IsOrdinary).Take(3))
            build.BlackCardPool.Add(new BuildEffectDefinition
            {
                EffectId = $"Probe_{core.BuildClass}_{source.EffectId}",
                DisplayName = source.DisplayName,
                Rarity = BuildRarity.Black,
                BuildClass = core.BuildClass,
                BlackSourceCardId = source.EffectId,
                MaxStacks = 3,
                EffectEntries = new() { new() { Scene = modifier, PropertyOverrides = new() { ["TierValues"] = new float[] { 10, 20, 30 } } } }
            });
    }

    private SamplePlayer SpawnPlayer()
    {
        var player = GD.Load<PackedScene>("res://scenes/actors/characters/main_character.tscn").Instantiate<SamplePlayer>();
        AddChild(player);
        return player;
    }

    private static BlackCardSession Open(BuildSelectionManager builds, SamplePlayer player, Node source)
    {
        if (!builds.TryOpenBlackCards(player, source, out var session, out var reason) || session == null)
            throw new InvalidOperationException(reason);
        return session;
    }

    public override async void _Ready()
    {
        await Frames(2);
        var builds = BuildSelectionManager.Instance;
        var original = builds.BlackCardPool;
        var floors = new Node[] { this, new(), new(), new() };
        int exit = 1;
        try
        {
            builds.ResetForNewRun();
            builds.BlackCardPool = new();
            foreach (var floor in floors.Skip(1)) GetTree().Root.AddChild(floor);
            var player = SpawnPlayer();
            var source = new BlackCardTestSource();
            AddChild(source);
            await Frames(3);
            Check((int)BuildRarity.Core == 3 && (int)BuildRarity.Black == 4, "出击记录品质兼容");
            Check(!builds.TryOpenBlackCards(player, this, out _, out _), "普通节点没有领取权限");
            var cash = Open(builds, player, source);
            int gold = player.GetGold();
            Check(cash.IsCompensation && cash.Options.Count == 0 && cash.CompensationAmount == 10, "空手仅提供固定补偿");
            Check(cash.TryClaimCompensation(out _) && !cash.TryClaimCompensation(out _)
                && player.GetGold() == gold + 10, "补偿只发一次");
            cash.Close();
            var machine = builds.CorePool.Single(c => c.BuildClass == "Machine");
            Check(builds.EquipCore(player, machine), "装配机械核心");
            var after = Open(builds, player, source);
            Check(after.Claimed && after.Options.Count == 0, "领补偿后装核不能重复领取");
            after.Close();
            builds.ResetBuildState();
            Check(builds.EquipCore(player, machine) && !builds.TryOpenBlackCards(player, source, out _, out _)
                && !builds.IsSelectionActive && player.GetGold() == gold + 10, "空池不能误发补偿或占用选择");
            AddTestCards(builds);
            Check(builds.BlackCardPool.Count == 18, "三核各六张测试卡");
            CheckBadDefinitions(builds, player, source);
            var open = Open(builds, player, source);
            source.Allowed = false;
            Check(!open.TryClaim(open.Options[0], out _), "提交时复查终端权限");
            await Frames(2);
            Check(!builds.IsSelectionActive, "终端权限失效解除占用");
            source.Allowed = true;
            var again = Open(builds, player, source);
            Check(again.Options.SequenceEqual(open.Options) && !open.TryClaim(again.Options[0], out _), "重开不重抽且拒绝旧操作");
            source.QueueFree();
            await Frames(3);
            Check(!builds.IsSelectionActive && !again.TryClaim(again.Options[0], out _), "终端卸载取消会话");
            source = new BlackCardTestSource { Name = "AnotherTerminal" };
            AddChild(source);
            foreach (string host in new[] { "Replica", "Throw", "Machine" })
            {
                builds.ResetBuildState();
                GetTree().CurrentScene = this;
                Check(builds.EquipCore(player, builds.CorePool.Single(c => c.BuildClass == host)), "装配 " + host);
                await CheckFourFloors(builds, player, source, floors, host);
                GD.Print($"[BlackCard] {host} four floors passed");
            }

            var slots = builds.EquippedBlackCards.Select(card => card.EffectId).ToArray();
            var replica = builds.CorePool.Single(c => c.BuildClass == "Replica");
            Check(builds.EquipCore(player, replica) && builds.EquippedBlackCards.Count == 0
                && slots.All(id => player.EffectController.GetEffect(id) == null), "换核卸下旧宿主效果");
            Check(builds.EquipCore(player, machine) && builds.EquippedBlackCards.Select(c => c.EffectId).SequenceEqual(slots),
                "换回核心恢复原槽位");
            var inFlight = Open(builds, player, source);
            player.QueueFree();
            await Frames(3);
            Check(!builds.IsSelectionActive && !inFlight.TrySetLoadout(slots, out _), "玩家卸载解除选择占用");
            player = SpawnPlayer();
            await Frames(4);
            builds.RestoreBuildState(player);
            var instances = slots.Select(id => player.EffectController.GetEffect(id)).ToArray();
            builds.RestoreBuildState(player);
            Check(instances.All(effect => effect != null && effect.CurrentStacks == 1)
                && slots.Select(id => player.EffectController.GetEffect(id)).SequenceEqual(instances)
                && builds.CollectedBlackCards.Count == 4, "重建玩家只恢复生效黑卡一次");
            Check(Mathf.IsEqualApprox(player.EffectController.GetEffect<MachineCoreEffect>()!.MaxHeat, 120f),
                "两张测试黑卡实际提升 20% 容量");
            var data = new RunRecord("probe", 1, 1, RunOutcome.Cleared, 0, builds.PickHistory
                .Select(r => RunCard.FromEffect(builds.FindEffectById(r.EffectId)!, r.Stacks, r.Active)).ToArray(), Array.Empty<RunItem>());
            var decoded = RunRecord.Decode(data.Encode())!;
            Check(decoded.Cards.Count == 4 && decoded.Cards.All(c => c.Rarity == BuildRarity.Black)
                && decoded.Cards.Count(c => c.Active) == 2, "出击记录读写保留四张黑卡与生效状态");
            await CheckOrdinaryRewards(builds, player);
            var reset = Open(builds, player, source);
            builds.ResetForNewRun();
            Check(!builds.IsSelectionActive && !reset.TrySetLoadout(slots, out _) && builds.CollectedBlackCards.Count == 0
                && slots.All(id => player.EffectController.GetEffect(id) == null), "新局清空领取、会话和生效实例");
            await Frames(2);
            var fresh = Open(builds, player, source);
            Check(!fresh.Claimed && fresh.IsCompensation, "新局可重新领取");
            fresh.Close();
            exit = 0;
        }
        catch (Exception e) { GD.PushError("[BlackCard] FAIL " + e); }
        finally
        {
            GetTree().CurrentScene = this;
            builds.ResetForNewRun();
            builds.BlackCardPool = original;
            foreach (var floor in floors.Skip(1)) floor.QueueFree();
            foreach (var node in GetChildren()) node.QueueFree();
            await Frames(4);
            if (exit == 0) GD.Print($"[BlackCard] COMPLETE {_checks} checks");
            GetTree().Quit(exit);
        }
    }

    private static void CheckBadDefinitions(BuildSelectionManager builds, SamplePlayer player, Node source)
    {
        var pool = builds.BlackCardPool;
        var good = pool.First(c => c.BuildClass == "Machine");
        var bad = (BuildEffectDefinition)good.Duplicate();
        builds.BlackCardPool = new() { good, bad };
        try
        {
            Check(!builds.TryOpenBlackCards(player, source, out _, out _), "重复 ID 不得凑数");
            bad.EffectId += "_Invalid";
            foreach (string id in new[] { "missing", builds.EffectPool.First(c => c.BuildClass == "Normal").EffectId,
                "BuildMachine_A_002", good.EffectId })
            {
                bad.BlackSourceCardId = id;
                Check(!builds.TryOpenBlackCards(player, source, out _, out _), "拒绝非法来源 " + id);
            }
        }
        finally { builds.BlackCardPool = pool; }
    }

    private async Task CheckFourFloors(BuildSelectionManager builds, SamplePlayer player, BlackCardTestSource source,
        Node[] floors, string host)
    {
        string Donor(BuildEffectDefinition c) => builds.FindEffectById(c.BlackSourceCardId)!.BuildClass;
        string preferred = builds.CorePool.First(c => c.BuildClass != host).BuildClass;
        var owned = new List<string>();
        builds.AddConsumableReward(BuildConsumableKind.FreeRerolls, 2);
        builds.AddConsumableReward(BuildConsumableKind.ExtraOptions, 1);
        for (int i = 0; i < floors.Length; i++)
        {
            GetTree().CurrentScene = floors[i];
            await Frames(2);
            var offer = Open(builds, player, source);
            Check(builds.IsSelectionActive && !builds.TryOpenBlackCards(player, source, out _, out _)
                && !builds.CanUseReward(BuildServiceKind.Reserve, player, out _), "选择时互斥");
            Check(offer.Options.Count == 2 && offer.Options.Select(c => c.EffectId).Distinct().Count() == 2
                && offer.Options.All(c => c.BuildClass == host && c.Rarity == BuildRarity.Black && !owned.Contains(c.EffectId)),
                "只见本核两张未收集的黑卡");
            bool exhausted = i == 3 && host != "Throw";
            Check(offer.Options.Select(Donor).Distinct().Count() == (exhausted ? 1 : 2), "双来源与同源补足");
            var choice = offer.Options.FirstOrDefault(c => (Donor(c) == preferred) == (host != "Throw" || i % 2 == 0))
                ?? offer.Options[0];
            var outside = builds.BlackCardPool.First(c => c.BuildClass == host && !offer.Options.Contains(c));
            Check(!offer.TryClaim(outside, out _) && !offer.TryClaimCompensation(out _), "拒绝非候选及错误奖励");
            if (i == 0 || i == 2)
            {
                var savedEntries = choice.EffectEntries;
                var instant = new Kuros.Effects.GrantCoinsEffect();
                var scene = new PackedScene();
                var packed = scene.Pack(instant);
                instant.Free();
                Check(packed == Error.Ok, "创建错误配置的即时奖励");
                var gold = player.GetGold();
                choice.EffectEntries = new() { new() { Scene = scene } };
                try
                {
                    Check(!offer.TryClaim(choice, out _) && !offer.Claimed && player.GetGold() == gold,
                        $"第 {i + 1} 次领取拒绝即时奖励，不加钱也不消耗机会，金币变化 {player.GetGold() - gold}");
                }
                finally { choice.EffectEntries = savedEntries; }
            }
            Check(offer.TryClaim(choice, out var error) && offer.Options.Count == 0 && !offer.TryClaim(choice, out _),
                "每层只成功一次 " + error);
            owned.Add(choice.EffectId);
            Check(builds.CollectedBlackCards.Select(c => c.EffectId).SequenceEqual(owned)
                && builds.EquippedBlackCards.Select(c => c.EffectId).SequenceEqual(owned.Take(2))
                && owned.All(id => (player.EffectController.GetEffect(id) != null) == owned.Take(2).Contains(id)),
                "前两张自动装配，后续只收集");
            offer.Close();
        }
        var config = Open(builds, player, source);
        Check(config.Claimed && config.Options.Count == 0, "已领奖可配置");
        Check(builds.ConsumableFreeRerolls == 2 && builds.PendingExtraOptionRewards == 1,
            "黑卡不消耗升级刷新和额外候选");
        var opposite = (BuildEffectDefinition)builds.FindEffectById("BuildMachine_A_003")!.Duplicate(true);
        opposite.EffectEntries[0].Scene = builds.EquippedBlackCards[0].EffectEntries[0].Scene;
        Check(opposite.Direction < 0 && builds.EquippedBlackCards[0].Direction > 0 && builds.GetPickContext(opposite) == null,
            "共用场景的反向普通卡不会取代黑卡");
        // AddEffect 在初始化前先挂入场景树，此时 GetEffect 只能找到之前已生效的卡。
        int peak = 0;
        void ObserveInstall(Node node)
        {
            if (node is ActorEffect effect && owned.Contains(effect.EffectId))
                peak = Math.Max(peak, 1 + owned.Count(id => player.EffectController.GetEffect(id) != null));
        }
        player.EffectController.ChildEnteredTree += ObserveInstall;
        Check(!config.TrySetLoadout(owned, out _) && !config.TrySetLoadout(new[] { owned[0], owned[0] }, out _)
            && !config.TrySetLoadout(new[] { owned[0], "unknown" }, out _), "拒绝超额、重复和未持有卡");
        var missing = builds.FindEffectById(owned[3])!;
        var saved = missing.EffectEntries;
        missing.EffectEntries = new();
        try
        {
            Check(!config.TrySetLoadout(owned.Skip(2).ToArray(), out _)
                && builds.EquippedBlackCards.Select(c => c.EffectId).SequenceEqual(owned.Take(2))
                && player.EffectController.GetEffect(owned[2]) == null, "缺少配置时不改变原组合");
            missing.EffectEntries = new() { new() { Scene = saved[0].Scene, PropertyOverrides = new() { ["RejectOnApply"] = true } } };
            Check(!config.TrySetLoadout(owned.Skip(2).ToArray(), out _)
                && builds.EquippedBlackCards.Select(c => c.EffectId).SequenceEqual(owned.Take(2))
                && owned.All(id => (player.EffectController.GetEffect(id) != null) == owned.Take(2).Contains(id)),
                "第二个新效果无法保留时清除第一个并恢复原组合");
        }
        finally { missing.EffectEntries = saved; }
        Check(config.TrySetLoadout(owned.Skip(2).ToArray(), out _), "一次更换两个槽位");
        for (int a = 0; a < owned.Count; a++)
        for (int b = a + 1; b < owned.Count; b++)
        {
            var pair = new[] { owned[a], owned[b] };
            Check(config.TrySetLoadout(pair, out _) && builds.EquippedBlackCards.Select(c => c.EffectId).SequenceEqual(pair)
                && owned.All(id => (player.EffectController.GetEffect(id) != null) == pair.Contains(id)), "四张的六组配置");
            var same = player.EffectController.GetEffect(pair[0]);
            Check(config.TrySetLoadout(pair, out _) && player.EffectController.GetEffect(pair[0]) == same
                && same!.CurrentStacks == 1 && builds.PickHistory.Count == 4, "重复应用不刷新或创建新记录");
        }
        player.EffectController.ChildEnteredTree -= ObserveInstall;
        Check(peak == 2, $"切换过程中最多两张黑卡生效，实测峰值 {peak}");
        config.Close();
        await Frames(2);
    }
}
#endif
