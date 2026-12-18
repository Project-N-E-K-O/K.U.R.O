using Godot;
using System.Collections.Generic;
using Kuros.Companions;
using Kuros.Core;
using Kuros.Systems.Challenges;
using Kuros.Core.Interactions;
using Kuros.UI;

namespace Kuros.Environments;

/// <summary>挑战与宝箱的衔接：宝箱展示说明，确认后启动挑战，成功后请求开箱。</summary>
public partial class ChallengeChestAccess : ChestAccessPolicy, IHotelTerminal
{
    [Export] public NodePath ChallengePath { get; set; } = new("../../Challenge");
    [Export] public Godot.Collections.Array<ChallengeAdjustment> IntrusionOptions { get; set; } = new();
    Node2D? IHotelTerminal.Anchor => _chest;

    private bool Accessible(SamplePlayer player, Node2D partner) =>
        WorldInteractionFocus.Valid(_challenge) && WorldInteractionFocus.Valid(_chest) && !_chest!.IsUnlocked
        && _challenge!.ContainsWorldPoint(player.GlobalPosition) && _challenge.ContainsWorldPoint(partner.GlobalPosition)
        && (_challenge.CanStart || _challenge.ActivePlayer == player);

    IEnumerable<IntrusionOffer> IHotelTerminal.Offers(SamplePlayer player, Node2D partner)
    {
        if (!Accessible(player, partner)) yield break;
        var run = _challenge!.Run!;
        var state = run.State;
        var profile = _chest!.RewardProfile;
        foreach (var option in IntrusionOptions)
        {
            if (option == null || !_challenge.PrepareAdjustment(option, out _, out var preview)) continue;
            var delta = option.BaseRareChanceDelta;
            string reward = "";
            float old = profile?.BaseRareChance ?? 0;
            float next = old;
            if (delta != 0)
            {
                if (profile == null || !float.IsFinite(delta)) continue;
                next = Mathf.Clamp(old + delta, 0, profile.MaximumRareChance);
                reward = $"　基础稀有率 {old:0.#%}→{next:0.#%}";
            }
            yield return new(option.Title, preview + reward, () => {
                if (!Accessible(player, partner) || _challenge.Run != run || run.State != state
                    || !IntrusionOptions.Contains(option) || _chest.RewardProfile != profile
                    || option.BaseRareChanceDelta != delta || (profile != null &&
                        (profile.BaseRareChance != old || next > profile.MaximumRareChance))) return false;
                if (!_challenge.CommitAdjustment(option, preview)) return false;
                if (next != old && profile != null)
                {
                    var copy = (Kuros.Systems.Rewards.ChestRewardProfile)profile.Duplicate();
                    copy.BaseRareChance = next;
                    _chest.RewardProfile = copy;
                }
                return true;
            });
        }
    }

    private RewardChest? _chest;
    private ChallengeRoomController? _challenge;
    [Export] public bool AllowRefresh { get; set; } = true;
    internal bool Refreshed { get; private set; }
    internal ChallengeRoomController? Challenge => WorldInteractionFocus.Valid(_challenge) ? _challenge : null;
    private ChallengeRun? _checked;
    private bool _hasAlternative;
    internal bool CanRefresh
    {
        get
        {
            if (!AllowRefresh || Refreshed || Challenge is not { CanStart:true, Run:{ IsExternal:false } run } controller)
                return false;
            if (_checked != run)
            {
                _checked = run;
                _hasAlternative = controller.PrepareRefresh(run) != null;
            }
            return _hasAlternative;
        }
    }
    internal bool TryRefresh(ChallengeRun expected)
    {
        if (!CanRefresh || Challenge?.CommitRefresh(expected) != true) return false;
        Refreshed = true;
        return true;
    }

    public override void _Ready()
    {
        _chest = GetParent() as RewardChest;
        _challenge = GetNodeOrNull<ChallengeRoomController>(ChallengePath);
        if (_chest == null || _challenge == null)
        { GD.PushWarning($"{GetPath()}: ChallengeChestAccess requires a parent chest and a challenge controller."); return; }
        if (IntrusionOptions.Count > 0) AddToGroup(IHotelTerminal.Group);
        _challenge.ChallengeSucceeded += OnChallengeSucceeded;
        _chest.Unlocked += OnUnlocked;
        if (_chest.IsUnlocked) OnUnlocked();
    }

    public override bool HasPreview => _challenge?.Run?.State != ChallengeState.Running && _challenge?.CombatActive != true;
    public override bool AutoOpenPreview => true;
    public override bool CanActivateLocked(GameActor actor) => HasPreview;
    public override string GetLockedPrompt(GameActor actor) => HasPreview ? "[{KEY}]" : "";
    public override void ActivateLocked(GameActor actor)
    { if(_chest!=null) InteractionBubblePresenter.Ensure(this)?.Open(_chest,actor); }
    public override InteractionBubbleData DescribePreview(GameActor actor)
    {
        if(_challenge?.Run?.State==ChallengeState.Failed)
            return new(ChallengeTexts.Get("bubble.failed_title"),"","",false,
                ChallengeTexts.Get("bubble.failed_body"),_challenge.Run,
                ShowAction:false,EmphasizeTitle:true);
        string reason=ChallengeTexts.Get("error.not_connected");
        bool can=_challenge!=null && _challenge.CanStartWithCurrentConfiguration(out reason);
        if(can && !_challenge!.ContainsWorldPoint(actor.GlobalPosition)) { can=false; reason=ChallengeTexts.Get("error.enter_area"); }
        string description=_challenge?.StatusDescription ?? "";
        return new(_challenge?.ChallengeName ?? ChallengeTexts.Get("status.unavailable"),description,ChallengeTexts.Get("action.start"),can,
            can || description==reason ? "" : reason,_challenge?.Run);
    }
    public override bool ConfirmPreview(GameActor actor, InteractionBubbleData expected)
        => _chest!=null && !_chest.IsUnlocked && _chest.IsInteractionAvailable(actor) && _challenge!=null
            && expected.Identity==_challenge.Run && DescribePreview(actor).Description==expected.Description
            && _challenge.StartChallenge(actor);

    // 将来钥匙从同一入口请求解锁；进行中的战斗不能跳过，也不允许失败后重置挑战。
    public override bool CanUnlock(GameActor actor) => _challenge?.Run != null
        && _challenge.Run.State != ChallengeState.Running && !_challenge.CombatActive;

    private void OnChallengeSucceeded()
    {
        if (_challenge?.Run == null || !GodotObject.IsInstanceValid(_chest)) return;
        _chest!.ConfigureRewardContext(_challenge.Settings.DifficultyTier, _challenge.Run.CompletedObjectives);
        if (_challenge.ActivePlayer is { } actor) _chest.TryUnlockAndOpen(actor);
        else _chest.Unlock(); // 玩家已离树时保留已达成的解锁，之后仍能靠近领取。
    }

    private void OnUnlocked() => _challenge?.CloseEntry();

    public override void _ExitTree()
    {
        if (GodotObject.IsInstanceValid(_challenge)) _challenge!.ChallengeSucceeded -= OnChallengeSucceeded;
        if (GodotObject.IsInstanceValid(_chest)) _chest!.Unlocked -= OnUnlocked;
    }
}
