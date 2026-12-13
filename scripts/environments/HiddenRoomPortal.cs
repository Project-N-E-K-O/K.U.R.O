using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Godot;
using Kuros.Actors.Heroes;
using Kuros.Companions;
using Kuros.Core;
using Kuros.Core.Interactions;
using Kuros.Managers;
using Kuros.Systems.Cutscene;

namespace Kuros.Environments;

/// <summary>成对的罐式传送装置。楼层负责配对、探索及相机，本地负责启升与入罐事务。</summary>
public partial class HiddenRoomPortal : BaseInteractable
{
    public enum PortalPhase { Hidden, WaitingForClear, Rising, Ready, Sinking, ArrivalRising, ArrivalReveal, ArrivalSinking, DepartureBlocked }
    [Signal] public delegate void TeleportedEventHandler(GameActor actor);
    [Signal] public delegate void UnlockedEventHandler();

    [Export] public NodePath TargetPortalPath { get; set; } = new();
    [Export] public string ActionName { get; set; } = "interact";
    [Export] public bool IsUnlocked { get; set; } = true;
    [Export(PropertyHint.Range, "0.1,3,0.05")] public float TransferCooldown { get; set; } = 0.4f;
    [Export(PropertyHint.Range, "0,8,1")] public int LandingSearchRings { get; set; } = 4;
    [Export(PropertyHint.Range, "20,300,10")] public float LandingSearchStep { get; set; } = 120f;
    [Export(PropertyHint.Range, "0,2,0.05")] public float ArrivalRevealHold { get; set; } = .2f;
    [Export(PropertyHint.Range, "0,5,0.05,or_greater")] public float DepartureHideTime { get; set; } = .3f;

    public Func<bool>? CanUseConnection { get; set; }
    public PortalPhase Phase { get; private set; } = PortalPhase.Hidden;
    public bool IsTransferring => _transferOwner != null;
    public HiddenRoomPortal? PairedPortal => GodotObject.IsInstanceValid(_target) && !_target!.IsQueuedForDeletion()
        && _target.IsInsideTree() ? _target : null;

    private HiddenRoomPortal? _target;
    private HiddenRoomPortal? _transferOwner;
    private HiddenRoomPortal? _reservedTarget;
    private HiddenPortalPodVisual _pod = null!;
    private Area2D _area = null!;
    private Area2D _entryArea = null!;
    private CollisionShape2D _entryShape = null!;
    private Label _hint = null!;
    private Marker2D _arrival = null!;
    private GameActor? _actor;
    private GameActor? _mustExitActor;
    private GameActor? _activationActor;
    private GameActor? _departureActor;
    private readonly HashSet<ulong> _departedActors = new();
    private GameSettingsManager? _settings;
    private Rect2? _landingBounds;
    private ulong _blockedUntil;
    private bool _entryQueued;
    private bool _leaving;
    private double _clearanceCheckRemaining;
    private CompanionPresentation? _companions;

    public override void _Ready()
    {
        base._Ready();
        _pod = GetNode<HiddenPortalPodVisual>("PodVisual");
        _area = GetNode<Area2D>("InteractArea");
        _entryArea = GetNode<Area2D>("EnterArea");
        _entryShape = _entryArea.GetNode<CollisionShape2D>("CollisionShape2D");
        _hint = GetNode<Label>("HintLabel");
        Kuros.UI.KeyHintPresenter.Attach(_hint, keyOnly: true, actionName: ActionName);
        _arrival = GetNode<Marker2D>("ArrivalPoint");
        _pod.Timeline.AnimationFinished += OnAnimationFinished;
        _settings = GameSettingsManager.Instance;
        if (GodotObject.IsInstanceValid(_settings)) _settings!.InputBindingsChanged += RefreshHint;
        if (!TargetPortalPath.IsEmpty && GetNodeOrNull<HiddenRoomPortal>(TargetPortalPath) is { } target)
            PairWith(target);
        _pod.PlayHidden();
        RefreshHint();
    }

    public override void _ExitTree()
    {
        _leaving = true;
        if (GodotObject.IsInstanceValid(_settings)) _settings!.InputBindingsChanged -= RefreshHint;
        _companions?.Dispose(); _companions = null;
        ReleaseReservation();
        CanUseConnection = null;
        _actor = null;
        _activationActor = null;
        _departureActor = null;
        _target = null;
    }

    public void PairWith(HiddenRoomPortal other)
    {
        if (other == this || !GodotObject.IsInstanceValid(other)) return;
        if ((_target != null && _target != other) || (other._target != null && other._target != this))
            throw new InvalidOperationException("传送门已经配对，不能重复占用。");
        _target = other; other._target = this;
        RefreshHint(); other.RefreshHint();
    }

    internal void ConfigureArrival(Vector2 worldPosition, Rect2 floorBounds)
    {
        _arrival.GlobalPosition = worldPosition;
        _landingBounds = floorBounds;
    }

    public void Unlock()
    {
        IsUnlocked = true;
        if (PairedPortal is { } other) { other.IsUnlocked = true; other.RefreshHint(); }
        RefreshHint(); EmitSignal(SignalName.Unlocked);
    }

    private static bool Alive(GameActor actor) => GodotObject.IsInstanceValid(actor) && !actor.IsQueuedForDeletion()
        && actor.IsInsideTree() && !actor.IsDeadOrDying;
    private bool CanStart(GameActor actor) => Alive(actor) && actor.IsInGroup("player") && actor.CanProcess()
        && actor.IsVisibleInTree() && IsEnabled && IsVisibleInTree() && !GetTree().Paused
        && CanUseConnection?.Invoke() != false && IsUnlocked && PairedPortal is { IsEnabled: true, IsUnlocked: true } target
        && _transferOwner == null && target._transferOwner == null && Time.GetTicksMsec() >= _blockedUntil;

    protected override bool OnCanInteract(GameActor actor) => Phase == PortalPhase.Hidden && actor == _actor && CanStart(actor);
    protected override void OnInteract(GameActor actor)
    {
        _activationActor = actor;
        Phase = PortalPhase.WaitingForClear;
        TryRaisePending();
    }

    private void TryRaisePending()
    {
        _clearanceCheckRemaining = 0.1;
        if (_activationActor is not { } actor || !Alive(actor) || !IsEnabled || !IsUnlocked
            || PairedPortal is not { IsEnabled: true, IsUnlocked: true })
        {
            _activationActor = null;
            Phase = PortalPhase.Hidden;
            _pod.SetObstructionWarning(false);
            RefreshHint();
            return;
        }
        // 过场/暂停等临时接管期间保留请求；只有恢复可用后才能继续升起。
        if (!CanStart(actor)) return;
        if (!_pod.IsLiftFootprintClear(actor.CollisionMask | actor.CollisionLayer))
        { _pod.SetObstructionWarning(true); RefreshHint(); return; }
        _activationActor = null;
        Phase = PortalPhase.Rising;
        _pod.PlayRise();
        RefreshHint();
    }

    public override void _Process(double delta)
    {
        _actor = null;
        foreach (var body in _area.GetOverlappingBodies())
            if (body is GameActor actor && Alive(actor) && actor.IsInGroup("player")) { _actor = actor; break; }
        if (_mustExitActor != null && (!Alive(_mustExitActor) || !ContainsFoot(_mustExitActor)))
            _mustExitActor = null;
        RefreshHint();
        if (_actor != null && CanInteract(_actor) && SamplePlayer.IsActionJustPressedGlobal(ActionName)) Interact(_actor);
    }

    public override void _PhysicsProcess(double delta)
    {
        if (Phase == PortalPhase.DepartureBlocked)
        {
            if (_departureActor is not { } pending || !Alive(pending) || !IsEnabled || !IsUnlocked
                || PairedPortal is not { IsEnabled: true, IsUnlocked: true } || !ContainsFoot(pending))
            {
                _departureActor = null; Phase = PortalPhase.Ready;
                UpdateReadyWarning(); RefreshHint(); return;
            }
            _clearanceCheckRemaining -= delta;
            if (_clearanceCheckRemaining > 0 || !CanStart(pending)) return;
            _clearanceCheckRemaining = .1;
            if (!CanDepart(pending, PairedPortal!, out _)) return;
            _departureActor = null; Phase = PortalPhase.Ready; _pod.SetObstructionWarning(false);
            _entryQueued = true;
            Callable.From(() => BeginTransfer(pending)).CallDeferred();
            return;
        }
        if (Phase == PortalPhase.WaitingForClear)
        {
            _clearanceCheckRemaining -= delta;
            if (_clearanceCheckRemaining <= 0) TryRaisePending();
            return;
        }
        if (Phase != PortalPhase.Ready || _transferOwner != null) return;
        _clearanceCheckRemaining -= delta;
        if (_clearanceCheckRemaining <= 0) UpdateReadyWarning();
        if (_entryQueued) return;
        foreach (var body in _entryArea.GetOverlappingBodies())
            if (body is GameActor actor && actor != _mustExitActor && CanStart(actor) && ContainsFoot(actor))
            {
                _entryQueued = true;
                Callable.From(() => BeginTransfer(actor)).CallDeferred();
                break;
            }
    }

    private void UpdateReadyWarning()
    {
        _clearanceCheckRemaining = .1;
        if (!IsEnabled || !IsUnlocked) { _pod.SetObstructionWarning(false); return; }
        // 警告不依赖入罐请求；玩家或同伴站在罐内不算家具障碍。
        uint mask = 0;
        foreach (var node in GetTree().GetNodesInGroup("player"))
            if (node is PhysicsBody2D player) mask |= player.CollisionMask | player.CollisionLayer;
        if (mask == 0) mask = 1u;
        _pod.SetObstructionWarning(!_pod.IsLiftFootprintClear(mask, ignoreTravelers: true));
    }

    private bool ContainsFoot(GameActor actor)
    {
        if (_entryShape.Shape == null) return false;
        var local = _entryShape.GlobalTransform.AffineInverse() * actor.GlobalPosition;
        return _entryShape.Shape is CircleShape2D circle ? local.LengthSquared() <= circle.Radius * circle.Radius
            : _entryShape.Shape.GetRect().HasPoint(local);
    }

    private void OnAnimationFinished(StringName animation)
    {
        if (animation != "up" || Phase != PortalPhase.Rising) return;
        Phase = PortalPhase.Ready;
        _pod.ShowOpen();
        RefreshHint();
    }

    private bool CanDepart(GameActor actor, HiddenRoomPortal target, out bool animateArrival)
    {
        animateArrival = false;
        if (!_pod.IsLiftFootprintClear(actor.CollisionMask | actor.CollisionLayer, actor)
            || !TryFindLanding(actor, out _) || !target.TryFindLanding(actor, out _)) return false;
        animateArrival = target._pod.IsLiftFootprintClear(actor.CollisionMask | actor.CollisionLayer);
        // 每名玩家只可对自己此前成功离开的端点使用返程兜底；首次进入仍需完整到站流程。
        return animateArrival || target._departedActors.Contains(actor.GetInstanceId());
    }

    private void WaitForDepartureClear(GameActor actor)
    {
        _departureActor = actor; Phase = PortalPhase.DepartureBlocked; _clearanceCheckRemaining = .1;
        _pod.SetObstructionWarning(true); RefreshHint();
    }

    private async void BeginTransfer(GameActor actor)
    {
        _entryQueued = false;
        if (_leaving || Phase != PortalPhase.Ready || actor == _mustExitActor || !CanStart(actor) || !ContainsFoot(actor)) return;
        var manager = GetTree().GetFirstNodeInGroup("cutscene_manager") as CutsceneManager;
        if (manager == null || manager.IsPlaying || manager.Player != actor)
        { _mustExitActor = actor; RefreshHint(); return; }
        var target = PairedPortal!;
        if (!CanDepart(actor, target, out _)) { WaitForDepartureClear(actor); return; }

        _transferOwner = target._transferOwner = this;
        _reservedTarget = target;
        Phase = PortalPhase.Sinking;
        bool committed = false;
        bool waitForClear = false;
        CutsceneContext? transferContext = null;
        var sequence = new CutsceneSequence { SequenceId = "hidden_pod_transfer", DisablePlayerInput = true,
            HidePlayer = false, TakeOverCamera = false };
        try
        {
            _companions = new CompanionPresentation(GetTree());
            await manager.PlayInteractiveCutscene(sequence, async ctx =>
            {
                transferContext = ctx;
                bool hidden = false;
                double? hideAt = null;
                if (!await PlayTransferAnimation(ctx, this, target, actor, "down", _pod.PlayDescent, elapsed =>
                {
                    hideAt ??= Mathf.Clamp(DepartureHideTime, 0, (float)_pod.Timeline.CurrentAnimationLength);
                    if (hidden || elapsed + .000001 < hideAt.Value) return;
                    hidden = true;
                    ctx.Manager.HideInteractivePlayer();
                    _companions?.Hide();
                })) return;
                // 只提交已经获得两端所有权的事务，不再走被过场锁住的 Interact。
                if (!CanDepart(actor, target, out bool animateArrival)) { waitForClear = true; return; }
                committed = TryCommitTransfer(actor, target);
                if (!committed) return;
                Phase = PortalPhase.Hidden; _pod.PlayHidden();
                if (!animateArrival)
                {
                    // 家具占住目标罐体时，从已经校验的安全落点恢复玩家，避免返程被美术动画阻断。
                    target.Phase = PortalPhase.Hidden; target._pod.PlayHidden();
                    return;
                }
                target.Phase = PortalPhase.ArrivalRising;
                if (!await PlayTransferAnimation(ctx, target, target, actor, "up", target._pod.PlayRise)) return;
                target._pod.ShowOpen();
                target.Phase = PortalPhase.ArrivalReveal;
                // 到站up完成即结束输入接管，由CutsceneManager恢复原有显隐及ProcessMode。
            });
            _companions?.Dispose(); _companions = null;
            // 收尾动画独立于过场继续，两端仍保留占用，不再冻结玩家或其他世界交互。
            if (committed && transferContext != null && TransferStillValid(transferContext, target, actor)
                && target.Phase == PortalPhase.ArrivalReveal)
            {
                ulong until = Time.GetTicksMsec() + (ulong)(Mathf.Max(0, target.ArrivalRevealHold) * 1000);
                while (TransferStillValid(transferContext, target, actor) && Time.GetTicksMsec() < until) await transferContext.NextFrame();
                if (!TransferStillValid(transferContext, target, actor)) return;
                target.Phase = PortalPhase.ArrivalSinking;
                await PlayTransferAnimation(transferContext, target, target, actor, "down", target._pod.PlayDescent);
            }
        }
        catch (Exception error) { GD.PushError($"HiddenRoomPortal 传送失败: {error}"); }
        finally
        {
            if (GodotObject.IsInstanceValid(target) && target.IsInsideTree() && !target._leaving
                && (target._transferOwner == this || target._transferOwner == null)
                && target.Phase is PortalPhase.ArrivalRising or PortalPhase.ArrivalReveal or PortalPhase.ArrivalSinking)
            { target.Phase = PortalPhase.Hidden; target._pod.PlayHidden(); }
            if (committed)
            {
                ulong until = Time.GetTicksMsec() + (ulong)(Mathf.Max(.1f, TransferCooldown) * 1000);
                _blockedUntil = until;
                if (GodotObject.IsInstanceValid(target)) target._blockedUntil = until;
            }
            _companions?.Dispose(); _companions = null;
            ReleaseReservation();
            if (!_leaving && IsInsideTree())
            {
                if (!committed)
                {
                    Phase = PortalPhase.Ready; _pod.ShowOpen();
                    if (waitForClear && Alive(actor) && ContainsFoot(actor)) WaitForDepartureClear(actor);
                    else _mustExitActor = actor;
                }
                RefreshHint();
            }
        }
    }

    private bool TransferStillValid(CutsceneContext ctx, HiddenRoomPortal target, GameActor actor)
        => !ctx.IsCancelled && !_leaving && IsInsideTree() && !IsQueuedForDeletion() && Alive(actor)
            && IsEnabled && IsUnlocked && PairedPortal == target && target.IsEnabled && target.IsUnlocked
            && !target._leaving && _transferOwner == this && target._transferOwner == this;

    private async Task<bool> PlayTransferAnimation(CutsceneContext ctx, HiddenRoomPortal visual,
        HiddenRoomPortal target, GameActor actor, StringName animation, Action play, Action<double>? onProgress = null)
    {
        var timeline = visual._pod.Timeline;
        bool finished = false;
        void OnFinished(StringName name) { if (name == animation) finished = true; }
        timeline.AnimationFinished += OnFinished;
        try
        {
            play();
            double length = timeline.CurrentAnimationLength;
            // 动画配置错误或外部停止也必须结束事务，不能永久隐藏玩家或占用两端。
            ulong deadline = Time.GetTicksMsec() + (ulong)((Mathf.Max(1, (float)length) + 2) * 1000);
            while (TransferStillValid(ctx, target, actor) && Time.GetTicksMsec() < deadline)
            {
                // 大帧步进跨过阈值时，也必须先隐藏再提交传送。
                if (finished) onProgress?.Invoke(length);
                else if (timeline.CurrentAnimation == animation) onProgress?.Invoke(timeline.CurrentAnimationPosition);
                if (finished) return true;
                await ctx.NextFrame();
            }
            return false;
        }
        finally
        {
            if (GodotObject.IsInstanceValid(timeline)) timeline.AnimationFinished -= OnFinished;
        }
    }

    private bool TryCommitTransfer(GameActor actor, HiddenRoomPortal target)
    {
        if (!Alive(actor) || !IsEnabled || !IsUnlocked || PairedPortal != target || !target.IsEnabled || !target.IsUnlocked
            || _transferOwner != this || target._transferOwner != this || !target.TryFindLanding(actor, out var landing)) return false;
        ulong until = Time.GetTicksMsec() + (ulong)(Mathf.Max(0.1f, TransferCooldown) * 1000f);
        _blockedUntil = target._blockedUntil = until;
        target._mustExitActor = actor;
        actor.GlobalPosition = landing;
        actor.Velocity = Vector2.Zero;
        actor.ForceUpdateTransform(); actor.ResetPhysicsInterpolation();
        actor.GetNodeOrNull<PlayerFallController>("FallController")?.ResetSafeHistory();
        _departedActors.Add(actor.GetInstanceId());
        foreach (Node node in GetTree().GetNodesInGroup("companions"))
            if (node is P2CompanionController companion && GodotObject.IsInstanceValid(companion))
            { companion.SnapToPlayer(); companion.ResetPhysicsInterpolation(); }
        // 先通知楼层刷新房间和区域，再对位相机，最后由过场恢复玩家。
        EmitSignal(SignalName.Teleported, actor);
        if (GetViewport().GetCamera2D() is CameraFollow follow)
        { follow.SnapToTarget(); follow.ResetPhysicsInterpolation(); }
        GetViewport().GetCamera2D()?.ForceUpdateScroll();
        _actor = null; target.RefreshHint();
        return true;
    }

    private void ReleaseReservation()
    {
        if (GodotObject.IsInstanceValid(_reservedTarget) && _reservedTarget!._transferOwner == this)
            _reservedTarget._transferOwner = null;
        _reservedTarget = null;
        if (_transferOwner == this) _transferOwner = null;
    }

    private bool TryFindLanding(GameActor actor, out Vector2 position)
    {
        position = _arrival.GlobalPosition;
        if (actor.GetNodeOrNull<CollisionShape2D>("CollisionShape2D") is not { Shape: { } shape } collision) return false;
        using var query = new PhysicsShapeQueryParameters2D
        {
            Shape = shape, CollisionMask = actor.CollisionMask, CollideWithAreas = false, CollideWithBodies = true,
            Exclude = new Godot.Collections.Array<Rid> { actor.GetRid() }, Margin = 1f
        };
        Vector2 origin = position;
        for (int ring = 0; ring <= Mathf.Clamp(LandingSearchRings, 0, 8); ring++)
        {
            int samples = ring == 0 ? 1 : ring * 8;
            for (int index = 0; index < samples; index++)
            {
                Vector2 candidate = origin + Vector2.FromAngle(Mathf.Tau * index / samples) * ring * LandingSearchStep;
                Transform2D transform = collision.GlobalTransform; transform.Origin += candidate - actor.GlobalPosition;
                var bodyBounds = transform * shape.GetRect();
                if (_landingBounds is { } bounds && !bounds.Encloses(bodyBounds)) continue;
                // 到站还会升起圆挡并启用舱壁，落点不能只检查当前处于隐藏状态的物理世界。
                if (_pod.LiftShape.Shape is { } lift && bodyBounds.Intersects(_pod.LiftShape.GlobalTransform * lift.GetRect(), true)) continue;
                bool overlapsCabin = false;
                foreach (var node in _pod.CabinWalls.GetChildren())
                    if (node is CollisionShape2D { Shape: { } wallShape } wall
                        && bodyBounds.Intersects(wall.GlobalTransform * wallShape.GetRect(), true)) { overlapsCabin = true; break; }
                if (overlapsCabin) continue;
                query.Transform = transform;
                if (GetWorld2D().DirectSpaceState.IntersectShape(query, 1).Count != 0) continue;
                // 自定义到站锚点也不得落在目标端的入罐触发区内。
                var local = _entryShape.GlobalTransform.AffineInverse() * candidate;
                if (_entryShape.Shape?.GetRect().HasPoint(local) == true) continue;
                position = candidate; return true;
            }
        }
        return false;
    }

    private void RefreshHint()
    {
        if (!GodotObject.IsInstanceValid(_hint)) return;
        _hint.Visible = _actor is { } actor && CanInteract(actor);
        _hint.Text = _settings?.FormatActionPrompt("[{KEY}]", ActionName) ?? FormatFallbackPrompt();
    }

    private string FormatFallbackPrompt()
    {
        var bindings = InputMap.ActionGetEvents(ActionName);
        return "[" + (bindings.Count > 0 ? bindings[0].AsText() : "?") + "]";
    }

    private sealed class CompanionPresentation : IDisposable
    {
        private readonly List<(CanvasItem Node, bool Visible, ProcessModeEnum Mode)> _saved = new();
        public CompanionPresentation(SceneTree tree)
        {
            foreach (var node in tree.GetNodesInGroup("companions"))
                if (node is CanvasItem item && GodotObject.IsInstanceValid(item))
                { _saved.Add((item, item.Visible, item.ProcessMode)); item.ProcessMode = ProcessModeEnum.Disabled; }
        }
        public void Hide()
        {
            foreach (var entry in _saved)
                if (GodotObject.IsInstanceValid(entry.Node)) entry.Node.Hide();
        }
        public void Dispose()
        {
            foreach (var entry in _saved)
                if (GodotObject.IsInstanceValid(entry.Node))
                { entry.Node.Visible = entry.Visible; entry.Node.ProcessMode = entry.Mode; }
            _saved.Clear();
        }
    }
}
