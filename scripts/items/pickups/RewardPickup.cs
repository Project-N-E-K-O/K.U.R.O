using System;
using Godot;
using Kuros.Audio;
using Kuros.Core;
using Kuros.Core.Interactions;
using Kuros.Items.World;
using Kuros.Systems.Loot;
using Kuros.Systems.Rewards;

namespace Kuros.Items.Pickups;

/// <summary>固定一份奖励快照；一次领取/放弃后消失，不允许取消重抽。</summary>
public partial class RewardPickup : WorldActionInteractable, ICompanionCarryable, ICommandHighlight
{
    [Export] public Sprite2D? Outline { get; set; }
    private bool _commandHighlighted;
    private bool _carried;
    public bool IsBeingCarried
    {
        get => _carried;
        set
        {
            _carried = value;
            if (value) SetCommandHighlighted(false);
        }
    }

    public void SetCommandHighlighted(bool highlighted)
    {
        _commandHighlighted = highlighted;
        UpdateOutline();
    }

    private void UpdateOutline()
    {
        if (IsInstanceValid(Outline))
            Outline!.Visible = (_commandHighlighted || HasInteractionFocus) && Available;
    }

    public override void _Process(double delta)
    {
        base._Process(delta);
        UpdateOutline();
    }
    public Vector2 CarryPoint => GlobalPosition;
    public bool CanCompanionCarry => IsInGroup(Kuros.Companions.CompanionInteractable2D.Group) && Available;
    private bool Available => !IsBeingCarried && !IsClaimed && !IsClaiming
        && !LootDropMotion.IsInFlight(this) && Reward?.IsValid == true;
    [Export] public RewardDefinition? Reward { get; set; }
    public bool IsClaimed { get; private set; }
    public bool IsClaiming { get; private set; }
    private GameActor? _receiver;
    private string _message = "";
    public override bool AutoOpenBubble => true;
    public override bool HasInteractionBubble(GameActor actor) => !IsClaimed && !IsClaiming;
    public override InteractionBubbleData DescribeBubble(GameActor actor)
    {
        string reason="奖励配置无效";
        bool can=CanActivate(actor) && Reward!.CanGrant(actor,out reason);
        return new(Reward?.GetDisplayName()??"奖励",Reward?.GetDescription()??"","领取",can,can?_message:reason,Reward);
    }
    public override bool ConfirmBubble(GameActor actor, InteractionBubbleData expected)
        => IsInteractionAvailable(actor) && ReferenceEquals(expected.Identity,Reward) && TryClaim(actor);

    public override void _Ready()
    {
        base._Ready();
        AddToGroup(WorldItemSpawner.StageWorldItemsGroup);
        var sprite = GetNode<Sprite2D>("Visual/Icon");
        if (Reward?.GetIcon() is { } icon)
        {
            sprite.Texture = icon;
            sprite.Scale = Vector2.One * 120 / Mathf.Max(icon.GetWidth(), icon.GetHeight());
        }
        if (IsInstanceValid(Outline)) Outline!.Texture = sprite.Texture;
    }
    protected override bool CanActivate(GameActor actor) => Available;
    protected override string GetPrompt(GameActor actor) => Reward == null ? "奖励配置无效"
        : $"{Reward.GetDisplayName()}\n{Reward.GetDescription()}\n{(IsClaiming ? "正在选择" : string.IsNullOrEmpty(_message) ? "[{KEY}] 领取" : _message)}";
    protected override void PerformAction(GameActor actor) => TryClaim(actor);

    public bool TryClaim(GameActor actor)
    {
        if (!CanActivate(actor) || !Reward!.CanGrant(actor, out _message)) return false;
        IsClaiming = true; _receiver = actor;
        try
        {
            if (Reward is IInteractiveReward { RequiresChoice: true } choice)
            {
                if (choice.BeginChoice(actor, CompleteChoice, out _message)) return true;
                IsClaiming = false; _receiver = null; return false;
            }
            if (!Reward.TryGrant(actor, out _message)) { IsClaiming = false; _receiver = null; return false; }
            Consume(granted: true); return true;
        }
        catch (Exception error)
        { GD.PushWarning($"[RewardPickup] {error.Message}"); IsClaiming = false; _receiver = null; return false; }
    }
    private void CompleteChoice(RewardChoiceResult result)
    {
        if (!GodotObject.IsInstanceValid(this) || IsQueuedForDeletion() || !IsClaiming) return;
        if (result.Outcome == RewardChoiceOutcome.Abandoned) { Consume(granted: false); return; }
        if (result.Outcome == RewardChoiceOutcome.Selected && result.Choice is { } choice)
        {
            try
            {
                var validation = choice.Validate();
                var grant = validation.Success ? choice.Grant() : validation;
                if (grant.Success) { Consume(granted: true); return; }
                _message = grant.Reason;
            }
            catch (Exception error) { GD.PushWarning($"[RewardPickup] {error.Message}"); }
        }
        IsClaiming = false; _receiver = null;
    }
    private void Consume(bool granted)
    {
        IsClaimed = true;
        IsClaiming = false;
        _receiver = null;
        // 主动放弃也会移除地面奖励。只有直接发放或选项提交成功才确认到账。
        if (granted && AudioManager.Instance is { } audio && audio.Cooperation?.RewardGrant is { } cue)
            audio.PlayAt(cue, this);
        Hide();
        QueueFree();
    }
    public override void _ExitTree()
    {
        if (IsClaiming && Reward is IInteractiveReward choice && GodotObject.IsInstanceValid(_receiver))
        { IsClaiming = false; choice.CancelChoice(_receiver!); }
        _receiver = null;
    }
}
