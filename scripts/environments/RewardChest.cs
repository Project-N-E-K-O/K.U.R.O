using Godot;
using Kuros.Audio;
using Kuros.Core;
using Kuros.Core.Interactions;
using Kuros.Systems.Loot;
using Kuros.Systems.Rewards;
using Kuros.Managers;

namespace Kuros.Environments;

/// <summary>通用宝箱：只管理解锁、一次性打开与指定位置掉落，不依赖挑战房。</summary>
public partial class RewardChest : WorldActionInteractable
{
    [Signal] public delegate void UnlockedEventHandler();
    [Signal] public delegate void OpenedEventHandler();
    [Signal] public delegate void OpeningStartedEventHandler(GameActor actor);
    /// <summary>初始化时是否锁定。普通直接交互箱设false；运行时使用Unlock/TryUnlockAndOpen解锁，修改此初始值不切换当前状态。</summary>
    [Export] public bool StartsLocked { get; set; } = true;
    /// <summary>允许玩家委托同伴开箱。锁定时仍须访问策略明确授权，关闭后玩家仍可正常交互。</summary>
    [Export] public bool AllowCompanionOpen { get; set; } = true;
    [Export] public LootDropTable? LootTable { get; set; }
    [Export] public ChestRewardProfile? RewardProfile { get; set; }
    /// <summary>可选访问策略；没有策略的普通箱子只处理锁定、开箱与掉落。</summary>
    [Export] public NodePath AccessPolicyPath { get; set; } = new("AccessPolicy");
    /// <summary>描边节点（AnimatedSprite2D）：使用自己的一份 SpriteFrames（结构/帧数需与主视觉一致，
    /// 个别帧贴图可不同），并逐帧镜像主视觉的动画/帧。留空或不是 AnimatedSprite2D 时跳过同步。</summary>
    [Export] public NodePath OutlineAnimatedPath { get; set; } = new("Visual/Outline");
    public ChestRewardContext RewardContext { get; private set; }
    public ChestRewardSelection? SelectedReward { get; private set; }
    public void ConfigureRewardContext(int difficultyTier, int completedObjectives)
    { if (!IsOpened && SelectedReward == null) RewardContext = new(difficultyTier,completedObjectives); }
    [Export] public long RandomSeed { get; set; }
    public bool IsUnlocked { get; private set; }
    public bool IsOpened { get; private set; }
    public bool IsOpening => _opening || _pendingOpenActor != null;
    internal ChestAccessPolicy? AccessPolicy => _accessPolicy;
    public event System.Action<Node2D>? DropSpawned;
    private bool _opening;
    private bool _lidSoundTriggered;
    private readonly RandomNumberGenerator _random = new();
    private string _message = "";
    private AnimatedSprite2D? _visual;
    private AnimatedSprite2D? _outline;
    private bool _unlockAnimationPending;
    private bool _unlockAnimationPlaying;
    private bool _unlockAnimationCompleted;
    private GameActor? _pendingOpenActor;
    private ChestAccessPolicy? _accessPolicy;
    private bool CanPreview => !IsUnlocked && !IsOpened && _accessPolicy?.HasPreview == true;
    public override bool AutoOpenBubble => CanPreview && _accessPolicy!.AutoOpenPreview;
    public override bool HasInteractionBubble(GameActor actor) => CanPreview && _accessPolicy!.CanPreviewFor(actor);
    public override InteractionBubbleData DescribeBubble(GameActor actor) => _accessPolicy?.DescribePreview(actor) ?? base.DescribeBubble(actor);
    public override bool ConfirmBubble(GameActor actor, InteractionBubbleData expected)
        => IsInteractionAvailable(actor) && HasInteractionBubble(actor) && _accessPolicy!.ConfirmPreview(actor, expected);

    // 同一房间离树后再次挂载时，_Ready 不会重跑。每次入树都恢复与退树配对的监听。
    public override void _EnterTree()
    {
        base._EnterTree();
        _visual = GetNode<AnimatedSprite2D>("Visual/AnimatedSprite2D");
        _visual.AnimationFinished += OnVisualAnimationFinished;
    }

    public override void _Ready()
    {
        base._Ready();
        _outline = OutlineAnimatedPath.IsEmpty ? null : GetNodeOrNull<AnimatedSprite2D>(OutlineAnimatedPath);
        _accessPolicy = AccessPolicyPath.IsEmpty ? null : GetNodeOrNull<ChestAccessPolicy>(AccessPolicyPath);
        if (_accessPolicy?.PreviewScene is { } preview) BubbleScene = preview;
        if (RandomSeed == 0) _random.Randomize(); else _random.Seed = (ulong)RandomSeed;
        bool wasUnlocked = IsUnlocked;
        IsUnlocked |= !StartsLocked; // 保留入树前已经通过Unlock()设置的解锁状态。
        if (IsUnlocked && !wasUnlocked) EmitSignal(SignalName.Unlocked);
        RefreshVisual();
        SyncOutlineFrame();
    }
    public void Unlock()
    {
        if (IsUnlocked) return;
        IsUnlocked = true;
        _unlockAnimationPending = !IsOpened;
        EmitSignal(SignalName.Unlocked);
        if (IsNodeReady()) RefreshVisual();
    }
    /// <summary>通过已获许可的来源解锁，并在开箱动画结束后掉落。这里只提供入口，不管理钥匙库存。</summary>
    public bool TryUnlockAndOpen(GameActor actor)
    {
        // 策略只审批尚未解锁的箱子；初始或外部已解锁后，开箱不再依赖旧解锁条件。
        if (!ValidReceiver(actor) || IsOpened || _opening || _pendingOpenActor != null
            || (!IsUnlocked && _accessPolicy?.CanUnlock(actor) == false)) return false;
        _pendingOpenActor = actor;
        EmitSignal(SignalName.OpeningStarted, actor);
        PlayLidOnce();
        if (IsUnlocked && !_unlockAnimationPlaying && !_unlockAnimationCompleted) _unlockAnimationPending = true;
        Unlock();
        if (IsNodeReady()) RefreshVisual();
        if (!_unlockAnimationPlaying && !_unlockAnimationPending) CompletePendingOpen();
        return IsOpened || _pendingOpenActor != null;
    }

    private void PlayLidOnce()
    {
        // 开盖和出货是两次独立反馈。掉落失败后重试时，已经打开的箱盖不再重播。
        if (_lidSoundTriggered) return;
        _lidSoundTriggered = true;
        if (AudioManager.Instance is { } audio && audio.Cooperation?.ChestOpen is { } cue)
            audio.PlayAt(cue, this);
    }

    public override void _Process(double delta)
    {
        base._Process(delta);
        RefreshVisual();
        // 主节点的动画在其自身 _Process 里推进（父节点先执行），直接同步会晚一帧；
        // 延迟到本帧处理结束再镜像，保证绘制时轮廓与主视觉是同一帧。
        RequestOutlineSync();
    }

    private bool _outlineSyncQueued;

    private void RequestOutlineSync()
    {
        if (_outlineSyncQueued) return;
        _outlineSyncQueued = true;
        Callable.From(() =>
        {
            _outlineSyncQueued = false;
            if (IsInsideTree()) SyncOutlineFrame();
        }).CallDeferred();
    }

    /// <summary>描边 AnimatedSprite2D 逐帧镜像主视觉的动画/帧名。
    /// 轮廓使用自己的一份 SpriteFrames（帧数需一致、个别帧贴图可不同），这里只同步动画名与帧号。</summary>
    private void SyncOutlineFrame()
    {
        if (_outline == null || !GodotObject.IsInstanceValid(_outline)) return;
        if (_visual == null || !GodotObject.IsInstanceValid(_visual)) return;

        var frames = _outline.SpriteFrames;
        if (frames == null || !frames.HasAnimation(_visual.Animation)) return;
        if (_outline.Animation != _visual.Animation)
            _outline.Animation = _visual.Animation;

        int frameCount = frames.GetFrameCount(_visual.Animation);
        if (frameCount <= 0) return;
        int frame = Mathf.Min(_visual.Frame, frameCount - 1);
        _outline.SetFrameAndProgress(frame, _visual.FrameProgress);
    }
    private bool CanOpen => IsUnlocked && !IsOpened && !_opening && _pendingOpenActor == null && (RewardProfile != null || LootTable != null);
    private static bool ValidReceiver(GameActor actor) => GodotObject.IsInstanceValid(actor) && !actor.IsQueuedForDeletion()
        && actor.IsInsideTree() && !actor.IsDeadOrDying;
    protected override bool CanActivate(GameActor actor) => IsUnlocked ? CanOpen : !IsOpened && _accessPolicy?.CanActivateLocked(actor) == true;
    protected override string GetPrompt(GameActor actor)
    {
        // 无文字版提示：仅显示交互键徽章（[{KEY}] → [E]）；当前不可交互（已打开/打开中/锁定且无入口）时不显示任何提示。
        // 原带文案版本（注释保留，需要时恢复）：
        // return IsOpened ? "宝箱已打开" : !IsUnlocked
        //     ? _accessPolicy?.GetLockedPrompt(actor) ?? "宝箱已锁定" : _pendingOpenActor != null ? "正在打开宝箱…"
        //     : string.IsNullOrEmpty(_message) ? "[{KEY}] 打开宝箱" : _message + "\n[{KEY}] 再次尝试";
        return CanActivate(actor) ? "[{KEY}]" : string.Empty;
    }
    protected override void PerformAction(GameActor actor)
    {
        if (IsUnlocked) TryUnlockAndOpen(actor);
        else _accessPolicy?.ActivateLocked(actor);
    }

    public bool TryOpen(GameActor actor)
    {
        if (!CanOpen || !ValidReceiver(actor)) return false;
        if (GodotObject.IsInstanceValid(BuildSelectionManager.Instance) && BuildSelectionManager.Instance.IsSelectionActive)
        { _message = "请先完成当前选牌"; return false; }
        _opening = true;
        ulong state = _random.State;
        try
        {
            var marker = GetNode<Marker2D>("RewardSpawn");
            var table = LootTable;
            if (RewardProfile != null)
            {
                if (SelectedReward == null)
                {
                    if (!RewardProfile.TrySelect(actor, RewardContext, _random, out var selection, out _message))
                    {
                        _random.State = state;
                        GD.PushWarning($"[RewardChest] {GetPath()} / {RewardProfile.ResourcePath}: {_message}");
                        return false;
                    }
                    SelectedReward = selection;
                }
                table = RewardProfile.CreateDropTable(SelectedReward!);
                state = _random.State; // 失败只重试同一份内容与运动，不重新抽奖励。
            }
            int count = LootDropSystem.SpawnLootAt(actor, GetParent(), marker.GlobalPosition, table, _random, DropSpawned);
            if (count == 0)
            { _random.State = state; _message = "奖励暂时无法生成，请稍后重试"; return false; }
            IsOpened = true;
            IsEnabled = false; // 已开宝箱不再抢占附近奖励拾取物的交互焦点。
            if (!_unlockAnimationPlaying && !_unlockAnimationCompleted) _unlockAnimationPending = true;
            RefreshVisual();
            PlayLidOnce(); // 兼容已解锁箱直接 TryOpen，跳过 OpeningStarted 的路径。
            if (AudioManager.Instance is { } audio && audio.Cooperation?.ChestDispense is { } cue)
                audio.PlayAt(cue, this);
            EmitSignal(SignalName.Opened);
            return true;
        }
        finally { _opening = false; }
    }

    private void RefreshVisual()
    {
        if (!GodotObject.IsInstanceValid(_visual)) return;
        if (_unlockAnimationPending)
        {
            _unlockAnimationPending = false;
            if (_visual!.SpriteFrames.HasAnimation("unlock") && _visual.SpriteFrames.GetFrameCount("unlock") > 0
                && !_visual.SpriteFrames.GetAnimationLoop("unlock"))
            {
                _unlockAnimationPlaying = true;
                _visual.Play("unlock");
                _visual.SetFrameAndProgress(0, 0);
            }
            else
            {
                _unlockAnimationCompleted = true;
                CompletePendingOpen(); // 未配置动画也不能永远卡住奖励。
            }
            return;
        }
        // 解锁动画优先级最高，靠近、离开或领取奖励都不截断它。
        if (_unlockAnimationPlaying) return;
        if (_unlockAnimationCompleted)
        {
            if (_visual!.SpriteFrames.HasAnimation("unlock") && _visual.SpriteFrames.GetFrameCount("unlock") > 0)
            {
                int last = _visual.SpriteFrames.GetFrameCount("unlock") - 1;
                if (_visual.Animation != "unlock" || _visual.IsPlaying() || _visual.Frame != last)
                {
                    _visual.Stop();
                    _visual.Animation = "unlock";
                    _visual.SetFrameAndProgress(last, 1);
                }
            }
            return;
        }
        bool proximity = !IsUnlocked && !IsOpened && NearbyPlayer != null;
        if (proximity)
        {
            if (_visual!.Animation != "proximity" || !_visual.IsPlaying()) _visual.Play("proximity");
        }
        else if (_visual!.Animation != "idle" || _visual.IsPlaying() || _visual.Frame != 0)
        {
            _visual.Stop();
            _visual.Animation = "idle";
            _visual.SetFrameAndProgress(0, 0);
        }
    }
    private void OnVisualAnimationFinished()
    {
        if (_visual?.Animation != "unlock") return;
        _unlockAnimationPlaying = false;
        _unlockAnimationCompleted = true;
        RefreshVisual();
        CompletePendingOpen();
    }
    private void CompletePendingOpen()
    {
        var actor = _pendingOpenActor;
        _pendingOpenActor = null;
        if (actor == null) return;
        if (!ValidReceiver(actor)) { _message = "奖励尚未领取，靠近后可重新打开"; return; }
        TryOpen(actor); // 失败保留解锁状态及已经固定的奖励，交互重试，不在每帧重抽。
    }
    public override void _ExitTree()
    {
        _pendingOpenActor = null;
        if (GodotObject.IsInstanceValid(_visual)) _visual!.AnimationFinished -= OnVisualAnimationFinished;
    }
}
