using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Kuros.Core;
using Kuros.Core.Effects;
using Kuros.Systems;
using Kuros.Systems.Rewards;
using Kuros.Systems.Stage;
using Kuros.UI;

namespace Kuros.Managers;

public partial class BuildSelectionManager
{
    /// <summary>奖励资格相关状态改变；商店只标记缓存失效，不在回调中执行交易。</summary>
    public event Action? RewardAvailabilityChanged;
    public void NotifyRewardAvailabilityChanged()
    {
        if (RewardAvailabilityChanged == null) return;
        foreach (Action listener in RewardAvailabilityChanged.GetInvocationList())
            try { listener(); } catch (Exception error) { GD.PushWarning($"[BuildSelectionManager] Observer: {error.Message}"); }
    }
    private void SetSelectionActive(bool active)
    {
        if (_isSelectionActive == active) return;
        _isSelectionActive = active;
        NotifyRewardAvailabilityChanged();
    }
    private readonly Queue<BuildRarity> _guarantees = new();
    private readonly Queue<string> _reservations = new();
    private readonly HashSet<string> _excludedCards = new();
    private readonly HashSet<string> _trialCards = new();
    private readonly Queue<int> _extraOptionRewards = new();
    public int ConsumableFreeRerolls { get; private set; }
    public int PendingExtraOptionRewards => _extraOptionRewards.Count;
    public bool CanUseConsumableReward(GameActor receiver, out string reason)
    {
        reason = "";
        if (receiver == _boundPlayer && _boundPlayer?.EffectController != null) return true;
        reason = "构筑尚未绑定当前玩家"; return false;
    }
    public void AddConsumableReward(BuildConsumableKind kind, int amount)
    {
        if (amount <= 0) return;
        if (kind == BuildConsumableKind.FreeRerolls) ConsumableFreeRerolls = (int)Math.Min(int.MaxValue, (long)ConsumableFreeRerolls + amount);
        else _extraOptionRewards.Enqueue(Math.Clamp(amount, 1, 7));
    }
    public bool TryConsumeRewardReroll()
    {
        if (ConsumableFreeRerolls <= 0) return false;
        ConsumableFreeRerolls--; return true;
    }
    private BuildEffectDefinition? _upgradeReserved, _upgradeGuaranteed;
    private Action<RewardChoiceResult>? _rewardChoiceCompleted;
    // 正式酒店使用已提交的 StageConfig；独立测试没有 StageSession 时使用当前场景身份。
    private object? _rewardFloor;
    private object? RewardFloorIdentity => (object?)StageSession.Current?.CurrentConfig ?? GetTree().CurrentScene;
    private void NotifyPickedEffectsChanged()
    {
        NotifyRewardAvailabilityChanged();
        if(PickedEffectsChanged==null) return;
        foreach(Action listener in PickedEffectsChanged.GetInvocationList())
            try { listener(); } catch(Exception error) { GD.PushWarning($"[BuildSelectionManager] Observer: {error.Message}"); }
    }
    public int PendingGuarantees => _guarantees.Count;
    public int PendingReservations => _reservations.Count;
    public IReadOnlyCollection<string> ExcludedCards => _excludedCards;
    public IReadOnlyCollection<string> TrialCards => _trialCards;
    public bool HasUpgradeableCard => UpgradeableCards().Any();
    private static int StackLimit(BuildEffectDefinition effect) => Math.Max(1, effect.MaxStacks);

    // 黑卡和普通卡共享持有记录，商店与宝箱只操作蓝、紫、金卡。
    private IEnumerable<BuildEffectDefinition> OwnedOrdinaryCards() => _pickedEffectIds.Keys
        .Select(FindEffectById).OfType<BuildEffectDefinition>().Where(card => card.IsOrdinary);

    private List<BuildEffectDefinition> RewardCandidates(BuildRarity? rarity = null, ISet<string>? removed = null)
    {
        var core = FindActiveCore();
        var allowed = core?.AllowedEffectClasses is { Count: > 0 } classes ? new HashSet<string>(classes)
            : new HashSet<string> { _playerCoreClass ?? DefaultBuildClass };
        var ids = new HashSet<string>();
        return EffectPool.Where(effect => effect != null && !string.IsNullOrWhiteSpace(effect.EffectId)
            && effect.IsOrdinary && ids.Add(effect.EffectId) && allowed.Contains(effect.BuildClass)
            && (!rarity.HasValue || effect.Rarity == rarity) && !_excludedCards.Contains(effect.EffectId)
            && (removed?.Contains(effect.EffectId) == true || ActiveStacksOf(effect.EffectId) < StackLimit(effect))
            && Weight(effect) > 0).ToList();
    }

    private double Weight(BuildEffectDefinition effect)
    {
        float multiplier = RarityMultiplier != null && RarityMultiplier.TryGetValue(effect.Rarity.ToString(), out float value) ? value : 1;
        return float.IsFinite(multiplier) && multiplier > 0 ? Math.Max(0, effect.Weight) * (double)multiplier : 0;
    }

    private List<BuildEffectDefinition> WeightedCards(IEnumerable<BuildEffectDefinition> source, int count)
    {
        var candidates = source.ToList();
        var result = new List<BuildEffectDefinition>();
        while (result.Count < count && candidates.Count > 0)
        {
            double roll = _rng.NextDouble() * candidates.Sum(Weight);
            int index = candidates.Count - 1;
            for (int i=0; i<candidates.Count; i++) { roll -= Weight(candidates[i]); if (roll < 0) { index=i; break; } }
            result.Add(candidates[index]); candidates.RemoveAt(index);
        }
        return result;
    }

    private List<BuildEffectDefinition> RandomCards(int count, ICollection<string>? exclude)
    {
        var all = RewardCandidates();
        var candidates = all.Where(effect => exclude?.Contains(effect.EffectId) != true).ToList();
        if (candidates.Count < count) candidates.AddRange(all.Where(effect => exclude?.Contains(effect.EffectId) == true));
        return WeightedCards(candidates, count);
    }

    private List<BuildEffectDefinition> BeginUpgradeOptions(int count)
    {
        _upgradeReserved = _upgradeGuaranteed = null;
        var candidates = RewardCandidates();
        while (_reservations.TryDequeue(out string? id))
            if (candidates.Find(effect => effect.EffectId == id) is { } reserved) { _upgradeReserved=reserved; break; }
        if (_guarantees.TryPeek(out var rarity))
        {
            var matching = candidates.Where(effect => effect.Rarity == rarity).ToList();
            if (_upgradeReserved?.Rarity == rarity) { _upgradeGuaranteed=_upgradeReserved; _guarantees.Dequeue(); }
            else if (count > (_upgradeReserved == null ? 0 : 1) && matching.Count > 0)
            { _upgradeGuaranteed=WeightedCards(matching,1)[0]; _guarantees.Dequeue(); }
        }
        return UpgradeOptions(count, null);
    }

    private List<BuildEffectDefinition> UpgradeOptions(int count, ICollection<string>? exclude)
    {
        var result = new List<BuildEffectDefinition>();
        if (_upgradeReserved is { IsOrdinary: true }) result.Add(_upgradeReserved);
        if (_upgradeGuaranteed is { IsOrdinary: true } && !result.Contains(_upgradeGuaranteed)) result.Add(_upgradeGuaranteed);
        var all = RewardCandidates().Where(effect => result.All(card => card.EffectId != effect.EffectId)).ToList();
        var candidates = all.Where(effect => exclude?.Contains(effect.EffectId) != true).ToList();
        if (candidates.Count < count-result.Count) candidates.AddRange(all.Where(effect => exclude?.Contains(effect.EffectId) == true));
        result.AddRange(WeightedCards(candidates, Math.Max(0,count-result.Count)));
        return result;
    }

    private IEnumerable<BuildEffectDefinition> UpgradeableCards() => OwnedOrdinaryCards()
        .Where(card => ActiveStacksOf(card.EffectId) < StackLimit(card));

    public bool CanUseReward(BuildServiceKind kind, GameActor receiver, out string reason)
    {
        reason="";
        if (receiver != _boundPlayer || _boundPlayer?.EffectController == null) { reason="构筑尚未绑定当前玩家"; return false; }
        if (_isSelectionActive) { reason="请先完成当前选牌"; return false; }
        bool available = kind switch
        {
            BuildServiceKind.GuaranteeRare => RewardCandidates(BuildRarity.Rare).Count > 0,
            BuildServiceKind.GuaranteeEpic => RewardCandidates(BuildRarity.Epic).Count > 0,
            BuildServiceKind.UpgradeRandom => HasUpgradeableCard,
            BuildServiceKind.ReplaceOne => ReplacementTargets().Count > 0,
            BuildServiceKind.ReplaceAll => TryReplacementPlan(OwnedOrdinaryCards().ToArray(), out _, randomize:false),
            BuildServiceKind.TrialEpic => TrialCandidates().Count > 0,
            _ => RewardCandidates().Count > 0
        };
        if (!available) reason="没有符合条件的卡牌";
        return available;
    }

    public bool GrantReward(BuildServiceKind kind, GameActor receiver, out string reason)
    {
        if (!CanUseReward(kind,receiver,out reason)) return false;
        switch (kind)
        {
            case BuildServiceKind.GuaranteeRare: _guarantees.Enqueue(BuildRarity.Rare); return true;
            case BuildServiceKind.GuaranteeEpic: _guarantees.Enqueue(BuildRarity.Epic); return true;
            case BuildServiceKind.UpgradeRandom:
                var cards=UpgradeableCards().ToList(); ApplyEffectBonuses(cards[_rng.Next(cards.Count)]); return true;
            case BuildServiceKind.ReplaceAll:
                if (TryReplacementPlan(OwnedOrdinaryCards().ToArray(),out var plan)) return ApplyReplacement(plan,out reason);
                break;
        }
        reason="奖励需要选择或当前不可用"; return false;
    }

    public bool BeginRewardChoice(BuildServiceKind kind, int count, GameActor receiver,
        Action<RewardChoiceResult> completed, out string reason)
    {
        if (!CanUseReward(kind,receiver,out reason)) return false;
        var candidates = kind == BuildServiceKind.ReplaceOne ? ReplacementTargets()
            : kind == BuildServiceKind.TrialEpic ? WeightedCards(TrialCandidates(),count) : RandomCards(count,null);
        if (candidates.Count == 0) { reason="没有可选卡牌"; return false; }
        _windowScene ??= GD.Load<PackedScene>("res://scenes/ui/windows/BuildSelectionWindow.tscn");
        if (_windowScene == null) { reason="无法加载选择界面"; return false; }
        BuildSelectionWindow? window=null;
        CanvasLayer? layer=null;
        try
        {
            window=_windowScene.Instantiate<BuildSelectionWindow>();
            layer=new CanvasLayer { Layer=2 };
            GetTree().Root.AddChild(layer);layer.AddChild(window);
            _activeWindow=window;SetSelectionActive(true);_rewardChoiceCompleted=completed;
            window.ShowWindow(candidates, selected =>
            {
                var callback=_rewardChoiceCompleted;_rewardChoiceCompleted=null;_activeWindow=null;SetSelectionActive(false);
                callback?.Invoke(new(RewardChoiceOutcome.Selected,CreateRewardChoice(kind, selected, receiver)));
                ResumeUpgradeQueue();
            }, _pickedEffectIds, onSkipped: () => CancelRewardChoice(abandoned:true), skipLabel:"放弃");
            return true;
        }
        catch(Exception error)
        {
            _rewardChoiceCompleted=null;_activeWindow=null;SetSelectionActive(false);
            if(IsInstanceValid(window)) window!.CloseWindow(immediate:true);
            if(IsInstanceValid(layer) && !layer!.IsQueuedForDeletion()) layer.QueueFree();
            else if(IsInstanceValid(window) && !window!.IsQueuedForDeletion()) window.QueueFree();
            reason="无法打开选牌界面";GD.PushWarning($"[BuildSelectionManager] {error.Message}");return false;
        }
    }

    private RewardChoice CreateRewardChoice(BuildServiceKind kind, BuildEffectDefinition selected, GameActor receiver)
    {
        bool Valid() => IsInstanceValid(this) && IsInsideTree() && IsInstanceValid(receiver) && receiver == _boundPlayer && !receiver.IsDeadOrDying;
        bool Eligible() => kind switch
        {
            BuildServiceKind.ReplaceOne => ReplacementTargets().Contains(selected),
            BuildServiceKind.TrialEpic => TrialCandidates().Contains(selected),
            _ => RewardCandidates().Contains(selected)
        };
        return new RewardChoice(() => new(Valid() && Eligible(),"卡牌状态已变化"), () =>
        {
            if (!Valid() || !Eligible()) return new(false,"卡牌已不可领取");
            switch(kind)
            {
                case BuildServiceKind.Reserve: _reservations.Enqueue(selected.EffectId); return new(true);
                case BuildServiceKind.Exclude: _excludedCards.Add(selected.EffectId); NotifyRewardAvailabilityChanged(); return new(true);
                case BuildServiceKind.TrialEpic:
                    ApplyTrial(selected); return new(true);
                case BuildServiceKind.ReplaceOne:
                    if(TryReplacementPlan(new[]{selected},out var plan))
                    { bool success=ApplyReplacement(plan,out string error);return new(success,error); }
                    break;
            }
            return new(false,"无法完成替换");
        });
    }

    private void CancelRewardChoice(bool abandoned = false)
    {
        if(IsInstanceValid(_activeWindow) && !_activeWindow!.IsQueuedForDeletion()) _activeWindow.CloseWindow(immediate:true);
        var callback=_rewardChoiceCompleted;_rewardChoiceCompleted=null;
        _activeWindow=null;SetSelectionActive(false);
        callback?.Invoke(new(abandoned ? RewardChoiceOutcome.Abandoned : RewardChoiceOutcome.Cancelled));
        ResumeUpgradeQueue();
    }

    private void ResumeUpgradeQueue()
    {
        if(!IsInsideTree()) return;
        Callable.From(() =>
        {
            if(IsInstanceValid(this) && IsInsideTree() && IsInstanceValid(_boundPlayer) && !_isSelectionActive)
                CheckAndTriggerSelection(_boundPlayer!.Score);
        }).CallDeferred();
    }

    public void CancelRewardSelection(GameActor receiver)
    {
        if(receiver==_boundPlayer && _rewardChoiceCompleted!=null) CancelRewardChoice();
    }

    private sealed record Replacement(string OldId, BuildEffectDefinition NewCard, int OldStacks);
    private List<BuildEffectDefinition> ReplacementTargets() => OwnedOrdinaryCards()
        .Where(card => TryReplacementPlan(new[]{card},out _, randomize:false)).ToList();

    private bool TryReplacementPlan(BuildEffectDefinition[] targets, out List<Replacement> plan, bool randomize = true)
    {
        plan=new(); if(targets.Length==0 || targets.Any(card => !card.IsOrdinary)) return false;
        var removed=targets.Select(card => card.EffectId).ToHashSet();
        var current=new HashSet<string>(_pickedEffectIds.Keys);
        var available=RewardCandidates(removed:removed).Where(card=>!current.Contains(card.EffectId) && !_trialCards.Contains(card.EffectId)).ToList();
        foreach(var rarity in targets.GroupBy(card=>card.Rarity))
            if(available.Count(card=>card.Rarity==rarity.Key)<rarity.Count()) return false;
        var families=new HashSet<string>(OwnedOrdinaryCards().Where(card=>!removed.Contains(card.EffectId))
            .Select(card=>card.FamilyKey).Where(key=>!string.IsNullOrEmpty(key)).Cast<string>());
        var result=new List<Replacement>();int budget=10000;
        bool Search(int index)
        {
            if(index==targets.Length) return true;
            if(--budget<0) return false;
            var old=targets[index];
            var matching = available.Where(card=>card.Rarity==old.Rarity);
            foreach(var candidate in randomize ? matching.OrderBy(_=>_rng.Next()) : matching.OrderBy(card=>card.EffectId, StringComparer.Ordinal))
            {
                if(result.Any(item=>item.NewCard.EffectId==candidate.EffectId) || candidate.FamilyKey is { } family && families.Contains(family)) continue;
                bool added=candidate.FamilyKey is { Length:>0 } key && families.Add(key);
                result.Add(new Replacement(old.EffectId,candidate,ActiveStacksOf(old.EffectId)));
                if(Search(index+1)) return true;
                result.RemoveAt(result.Count-1);if(added) families.Remove(candidate.FamilyKey!);
            }
            return false;
        }
        if(!Search(0)) return false;
        plan=result;return true;
    }

    private bool ApplyReplacement(List<Replacement> plan, out string reason)
    {
        reason="";
        var snapshot=_pickRecords.Select(record=>new BuildPickRecord { EffectId=record.EffectId,Stacks=record.Stacks,Active=record.Active,BlackSlot=record.BlackSlot }).ToArray();
        var touched=plan.SelectMany(item=>new[]{item.OldId,item.NewCard.EffectId}).Distinct().ToArray();
        try
        {
            foreach(var item in plan)
            {
                _boundPlayer!.RemoveEffect(item.OldId);
                foreach(var record in _pickRecords.Where(record=>record.Active && record.EffectId==item.OldId)) record.Active=false;
            }
            RebuildPickedSnapshot();
            foreach(var item in plan)
                for(int level=0;level<Math.Min(item.OldStacks,StackLimit(item.NewCard));level++) ApplyEffectBonuses(item.NewCard);
            return true;
        }
        catch(Exception error)
        {
            foreach(string id in touched) _boundPlayer!.RemoveEffect(id);
            _pickRecords.Clear();_pickRecords.AddRange(snapshot);RebuildPickedSnapshot();
            foreach(string id in touched)
                if(ActiveStacksOf(id)>0 && FindEffectById(id) is { } card) InstallCard(card,ActiveStacksOf(id));
            NotifyPickedEffectsChanged();reason="替换失败，已恢复原卡牌";GD.PushWarning($"[BuildSelectionManager] {error.Message}");return false;
        }
    }

    private List<BuildEffectDefinition> TrialCandidates()
    {
        var families = OwnedOrdinaryCards().Concat(_trialCards.Select(FindEffectById).OfType<BuildEffectDefinition>())
            .Select(card => card.FamilyKey).ToHashSet();
        return RewardCandidates(BuildRarity.Epic)
            .Where(card => ActiveStacksOf(card.EffectId) == 0 && !_trialCards.Contains(card.EffectId)
                && (card.FamilyKey == null || !families.Contains(card.FamilyKey))).ToList();
    }

    private void InstallCard(BuildEffectDefinition card,int stacks)
    {
        foreach(var entry in card.EffectEntries)
        {
            var instance=entry?.InstantiateEffect();if(instance==null) continue;
            instance.EffectId=card.EffectId;instance.DisplayName=card.DisplayName;instance.Duration=0;
            _boundPlayer!.ApplyEffect(instance);
        }
        for(int i=1;i<stacks;i++) _boundPlayer!.EffectController?.GetEffect(card.EffectId)?.Refresh(1);
    }

    private void ApplyTrial(BuildEffectDefinition card)
    {
        InstallCard(card,1);_trialCards.Add(card.EffectId);_rewardFloor=RewardFloorIdentity;
        NotifyPickedEffectsChanged();
    }

    private void RemoveTrial(string id)
    {
        if(!_trialCards.Remove(id)) return;
        if(IsInstanceValid(_boundPlayer)) _boundPlayer!.RemoveEffect(id);
    }

    public void ExpireTrialRewards()
    {
        foreach(string id in _trialCards.ToArray()) RemoveTrial(id);
        NotifyPickedEffectsChanged();
    }

    private void UpdateRewardFloor()
    {
        var floor=RewardFloorIdentity;
        if(_trialCards.Count>0 && floor!=_rewardFloor) ExpireTrialRewards();
        _rewardFloor=floor;
    }

    private void ResetRewardState()
    {
        if(_rewardChoiceCompleted!=null) CancelRewardChoice();
        ExpireTrialRewards();_guarantees.Clear();_reservations.Clear();_excludedCards.Clear();
        _upgradeReserved=_upgradeGuaranteed=null;_rewardFloor=null;
        _extraOptionRewards.Clear(); ConsumableFreeRerolls = 0;
    }
}
