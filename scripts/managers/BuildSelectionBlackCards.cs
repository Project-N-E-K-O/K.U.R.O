using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Kuros.Core.Effects;
using Kuros.Systems;

namespace Kuros.Managers;

public partial class BuildSelectionManager
{
    public const int BlackSlotCount = 2;
    private sealed class BlackFloor
    {
        public bool Claimed;
        public readonly Dictionary<string, BuildEffectDefinition[]> Offers = new();
    }

    // 与体验卡共用楼层身份。离层只关闭会话，折返仍保留已领标记和未领候选。
    private readonly Dictionary<object, BlackFloor> _blackFloors = new();
    private readonly Random _blackRandom = new();
    private BlackCardSession? _blackSession;
    private bool _changingBlackCards;

    public IReadOnlyList<BuildEffectDefinition> CollectedBlackCards => BlackRecords()
        .Select(record => FindEffectById(record.EffectId)!).ToArray();

    public IReadOnlyList<BuildEffectDefinition> EquippedBlackCards => BlackRecords()
        .Where(record => record.Active).OrderBy(record => record.BlackSlot)
        .Select(record => FindEffectById(record.EffectId)!).ToArray();

    private IEnumerable<BuildPickRecord> BlackRecords() =>
        _pickRecords.Where(record => FindEffectById(record.EffectId)?.Rarity == BuildRarity.Black);

    private bool CanUseBlackSource(SamplePlayer player, Node source)
    {
        if (!IsInsideTree() || !IsInstanceValid(player) || player != _boundPlayer || !player.IsInsideTree()
            || player.IsQueuedForDeletion() || player.IsDeadOrDying || player.EffectController == null
            || !IsInstanceValid(source) || !source.IsInsideTree() || source.IsQueuedForDeletion()
            || source.GetTree() != GetTree() || source is not IBlackCardSource terminal) return false;

        // 核心资源或运行实例异常时不能改发空手补偿。
        if (_coreSelected && (SelectedCore is not { } core || !IsInstanceValid(_coreInstance)
            || player.EffectController.GetEffect(core.CoreId) != _coreInstance)) return false;
        return terminal.CanUseBlackCards(player);
    }

    private bool IsCurrentBlackSession(BlackCardSession session) =>
        _blackSession == session && ReferenceEquals(RewardFloorIdentity, session.Floor)
        && session.Core == SelectedCore && CanUseBlackSource(session.Player, session.Source);

    /// <summary>在玩家主动打开领取/配置页时调用。使用期间与普通选牌互斥。</summary>
    public bool TryOpenBlackCards(SamplePlayer player, Node source, out BlackCardSession? session, out string reason)
    {
        session = null;
        reason = "当前无法移植协议";
        if (_isSelectionActive || _changingCore || _changingBlackCards || !CanUseBlackSource(player, source)
            || RewardFloorIdentity is not { } floor) return false;

        if (!_blackFloors.TryGetValue(floor, out var state)) state = new BlackFloor();
        var options = Array.Empty<BuildEffectDefinition>();
        var core = SelectedCore;
        if (!state.Claimed && core != null)
        {
            state.Offers.TryGetValue(core.BuildClass, out var previous);
            options = DrawBlackCards(core.BuildClass, previous);
            if (options.Length != 2) { reason = "暂无可移植协议"; return false; }
            state.Offers[core.BuildClass] = options;
        }
        else if (!state.Claimed && (BlackCardCompensation is not { IsValid: true } coins ||
            coins.MinimumAmount != coins.MaximumAmount))
        {
            reason = "未配置固定金币补偿";
            return false;
        }

        _blackFloors[floor] = state;
        session = new BlackCardSession(this, player, source, floor, core, state.Claimed, options);
        _blackSession = session;
        source.TreeExiting += session.Close;
        player.TreeExiting += session.Close;
        SetSelectionActive(true);
        reason = "";
        return true;
    }

    internal void CloseBlackSession(BlackCardSession session, bool resume = true)
    {
        if (session != _blackSession) return;
        _blackSession = null;
        if (IsInstanceValid(session.Source)) session.Source.TreeExiting -= session.Close;
        if (IsInstanceValid(session.Player)) session.Player.TreeExiting -= session.Close;
        SetSelectionActive(false);
        if (resume) ResumeUpgradeQueue();
    }

    // 来源必须是另一颗可用核心的专属卡。不能借用通用卡、核心本身或黑卡。
    private string? BlackDonor(BuildEffectDefinition card, string host)
    {
        if (card.Rarity != BuildRarity.Black || card.BuildClass != host || string.IsNullOrWhiteSpace(card.EffectId)
            || card.EffectEntries.Count != 1 || card.EffectEntries[0]?.Scene == null
            || string.IsNullOrWhiteSpace(card.BlackSourceCardId)
            || EffectPool.Any(item => item?.EffectId == card.EffectId)
            || CorePool.Any(item => item?.CoreId == card.EffectId)
            || BlackCardPool.Count(item => item?.EffectId == card.EffectId) != 1) return null;
        var original = EffectPool.FirstOrDefault(item => item?.EffectId == card.BlackSourceCardId);
        return original is { IsOrdinary: true } && original.BuildClass != host
            && CorePool.Any(core => core is { Equippable: true } && core.BuildClass == original.BuildClass)
            ? original.BuildClass : null;
    }

    private BuildEffectDefinition[] DrawBlackCards(string host, BuildEffectDefinition[]? previous)
    {
        var available = new Dictionary<BuildEffectDefinition, string>();
        foreach (var card in BlackCardPool)
            if (card != null && !_pickRecords.Any(record => record.EffectId == card.EffectId)
                && BlackDonor(card, host) is { } donor)
                available.Add(card, donor);
        if (available.Count < 2) return Array.Empty<BuildEffectDefinition>();

        // 折返时别层可能已领走某张候选，只补冲突项，保留另一张及其位置。
        if (previous != null && previous.All(available.ContainsKey)) return previous;
        int firstIndex = previous != null && available.ContainsKey(previous[1]) ? 1 :
            previous != null && available.ContainsKey(previous[0]) ? 0 : _blackRandom.Next(2);
        var first = previous != null && available.ContainsKey(previous[firstIndex])
            ? previous[firstIndex] : available.Keys.ElementAt(_blackRandom.Next(available.Count));
        string firstSource = available[first];
        available.Remove(first);
        var other = available.Where(pair => pair.Value != firstSource).Select(pair => pair.Key).ToArray();
        var second = other.Length > 0 ? other[_blackRandom.Next(other.Length)]
            : available.Keys.ElementAt(_blackRandom.Next(available.Count));
        return firstIndex == 0 ? new[] { first, second } : new[] { second, first };
    }

    internal bool ClaimBlackReward(BlackCardSession session, BuildEffectDefinition? card, out string reason)
    {
        reason = "本次提取已完成或失效";
        if (_changingBlackCards || !IsCurrentBlackSession(session) || _blackFloors[session.Floor].Claimed) return false;
        var state = _blackFloors[session.Floor];
        _changingBlackCards = true;
        try
        {
            if (session.Core == null)
            {
                if (card != null || BlackCardCompensation == null ||
                    !BlackCardCompensation.TryGrant(session.Player, out reason)) return false;
            }
            else
            {
                if (card == null || !session.Options.Contains(card) || !BlackCardPool.Contains(card)
                    || BlackDonor(card, session.Core.BuildClass) == null
                    || _pickRecords.Any(record => record.EffectId == card.EffectId)) return false;
                // 备用卡同样要预检，防止存下无法装备的资源。预检实例不会入树。
                if (PrepareBlackCard(session.Player, card) is not { } effect)
                {
                    reason = "协议效果配置无效";
                    return false;
                }
                var record = new BuildPickRecord { EffectId = card.EffectId, Stacks = 1 };
                var slots = BlackRecords().Where(r => FindEffectById(r.EffectId)?.BuildClass == session.Core.BuildClass)
                    .Select(r => r.BlackSlot).ToHashSet();
                int slot = Enumerable.Range(0, BlackSlotCount).FirstOrDefault(index => !slots.Contains(index), BlackSlotCount);
                if (slot < BlackSlotCount)
                {
                    if (!AttachBlackCard(session.Player, effect)) { reason = "无法接入协议"; return false; }
                    record.BlackSlot = slot;
                    record.Active = true;
                }
                else effect.Free();
                _pickRecords.Add(record);
                RebuildPickedSnapshot();
            }
            state.Claimed = session.Claimed = true;
            state.Offers.Clear();
            reason = "";
            if (card != null) NotifyPickedEffectsChanged();
            return true;
        }
        finally { _changingBlackCards = false; }
    }

    internal bool SetBlackLoadout(BlackCardSession session, IReadOnlyList<string> ids, out string reason)
    {
        reason = "协议配置无效";
        if (_changingBlackCards || !IsCurrentBlackSession(session) || session.Core is not { } core) return false;
        var owned = BlackRecords().Where(r => FindEffectById(r.EffectId)?.BuildClass == core.BuildClass).ToArray();
        if (ids.Count != Math.Min(BlackSlotCount, owned.Length) || ids.Distinct().Count() != ids.Count
            || ids.Any(id => !owned.Any(record => record.EffectId == id))) return false;

        var next = ids.ToList();
        if (owned.All(record => record.BlackSlot == next.IndexOf(record.EffectId) && record.Active == next.Contains(record.EffectId)))
        {
            reason = "";
            return true;
        }
        _changingBlackCards = true;
        var incoming = new List<ActorEffect>();
        try
        {
            // 所有候选通过实例化和宿主检查后再动旧组合。预备实例不入树、不触发 OnApply。
            foreach (string id in next)
            {
                if (owned.Any(r => r.Active && r.EffectId == id)) continue;
                var card = FindEffectById(id)!;
                if (BlackDonor(card, core.BuildClass) == null || PrepareBlackCard(session.Player, card) is not { } instance)
                    return false;
                incoming.Add(instance);
            }
            foreach (var old in owned.Where(r => r.Active && !next.Contains(r.EffectId)))
                session.Player.RemoveEffect(old.EffectId);
            foreach (var instance in incoming)
            {
                if (!AttachBlackCard(session.Player, instance))
                {
                    foreach (var added in incoming)
                        if (IsInstanceValid(added) && session.Player.EffectController.GetEffect(added.EffectId) == added)
                            session.Player.RemoveEffect(added.EffectId);
                    RestoreBlackCards(session.Player, core.BuildClass);
                    reason = "协议接入失败，已保留原配置";
                    return false;
                }
            }
            foreach (var record in owned)
            {
                int slot = next.IndexOf(record.EffectId);
                record.BlackSlot = slot;
                record.Active = slot >= 0;
            }
            RebuildPickedSnapshot();
            reason = "";
            NotifyPickedEffectsChanged();
            return true;
        }
        finally
        {
            _changingBlackCards = false;
            foreach (var instance in incoming)
                if (IsInstanceValid(instance) && instance.GetParent() == null && !instance.IsQueuedForDeletion()) instance.Free();
        }
    }

    private static ActorEffect? PrepareBlackCard(SamplePlayer player, BuildEffectDefinition card)
    {
        var controller = player.EffectController;
        if (controller == null || controller.GetEffect(card.EffectId) != null || card.EffectEntries.Count != 1) return null;
        Node? node = null;
        try
        {
            node = card.EffectEntries[0]?.InstantiateNode();
            if (node is not ActorEffect instance || instance is not IBlackCardEffect) return null;
            instance.EffectId = card.EffectId;
            instance.DisplayName = card.DisplayName;
            instance.Duration = 0;
            if (!player.CanBeAffected(instance)) return null;
            node = null;
            return instance;
        }
        catch (Exception error)
        {
            GD.PushWarning($"[BlackCard] {card.EffectId} {error.Message}");
            return null;
        }
        finally { node?.Free(); }
    }

    private static bool InstallBlackCard(SamplePlayer player, BuildEffectDefinition card) =>
        PrepareBlackCard(player, card) is { } instance && AttachBlackCard(player, instance);

    private static bool AttachBlackCard(SamplePlayer player, ActorEffect instance)
    {
        var controller = player.EffectController;
        try
        {
            player.ApplyEffect(instance);
            return controller.GetEffect(instance.EffectId) == instance;
        }
        catch (Exception error)
        {
            if (controller.GetEffect(instance.EffectId) == instance)
                controller.RemoveEffect(instance);
            GD.PushWarning($"[BlackCard] {instance.EffectId} {error.Message}");
            return false;
        }
        finally
        {
            if (IsInstanceValid(instance) && instance.GetParent() == null && !instance.IsQueuedForDeletion()) instance.Free();
        }
    }

    private void RestoreBlackCards(SamplePlayer player, string host)
    {
        var owned = BlackRecords().ToArray();
        if (owned.Length == 0) return;
        foreach (var record in owned.Where(r => r.Active && FindEffectById(r.EffectId)?.BuildClass != host))
        {
            player.RemoveEffect(record.EffectId);
            record.Active = false;
        }
        foreach (var record in owned.Where(r => r.BlackSlot >= 0))
        {
            var card = FindEffectById(record.EffectId)!;
            if (card.BuildClass != host) continue;
            record.Active = player.EffectController?.GetEffect(record.EffectId) != null || InstallBlackCard(player, card);
        }
        RebuildPickedSnapshot();
        NotifyPickedEffectsChanged();
    }

    private void ResetBlackCards()
    {
        if (_blackSession != null) CloseBlackSession(_blackSession, resume: false);
        _blackFloors.Clear();
        if (IsInstanceValid(_boundPlayer) && IsInstanceValid(_boundPlayer!.EffectController))
            foreach (var record in BlackRecords().Where(r => r.Active))
                _boundPlayer.RemoveEffect(record.EffectId);
    }
}
