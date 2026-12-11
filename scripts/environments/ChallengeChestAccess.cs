using Godot;
using Kuros.Core;
using Kuros.Systems.Challenges;
using Kuros.Core.Interactions;
using Kuros.UI;

namespace Kuros.Environments;

/// <summary>挑战与宝箱的衔接：宝箱展示说明，确认后启动挑战，成功后请求开箱。</summary>
public partial class ChallengeChestAccess : ChestAccessPolicy
{
    [Export] public NodePath ChallengePath { get; set; } = new("../../Challenge");
    private RewardChest? _chest;
    private ChallengeRoomController? _challenge;

    public override void _Ready()
    {
        _chest = GetParent() as RewardChest;
        _challenge = GetNodeOrNull<ChallengeRoomController>(ChallengePath);
        if (_chest == null || _challenge == null)
        { GD.PushWarning($"{GetPath()}: ChallengeChestAccess requires a parent chest and a challenge controller."); return; }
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
