using System;
using Godot;
using Kuros.Actors.Heroes;
using Kuros.Companions;
using Kuros.Core;
using Kuros.Core.Interactions;
using Kuros.Managers;

namespace Kuros.Environments;

/// <summary>成对的同场景传送装置。入口规则、房间探索和相机区域由楼层管理。</summary>
public partial class HiddenRoomPortal : BaseInteractable
{
    [Signal] public delegate void TeleportedEventHandler(GameActor actor);
    [Signal] public delegate void UnlockedEventHandler();

    [Export] public NodePath TargetPortalPath { get; set; } = new();
    [Export] public string ActionName { get; set; } = "interact";
    [Export] public string PromptTemplate { get; set; } = "[{KEY}] 传送";
    [Export] public bool IsUnlocked { get; set; } = true;
    [Export(PropertyHint.Range, "0.1,3,0.05")] public float TransferCooldown { get; set; } = 0.4f;
    [Export(PropertyHint.Range, "0,8,1")] public int LandingSearchRings { get; set; } = 4;
    [Export(PropertyHint.Range, "20,300,10")] public float LandingSearchStep { get; set; } = 120f;

    public Func<bool>? CanUseConnection { get; set; }
    public HiddenRoomPortal? PairedPortal => GodotObject.IsInstanceValid(_target) && !_target!.IsQueuedForDeletion()
        && _target.IsInsideTree() ? _target : null;

    private HiddenRoomPortal? _target;
    private Area2D _area = null!;
    private Label _hint = null!;
    private Marker2D _arrival = null!;
    private GameActor? _actor;
    private GameSettingsManager? _settings;
    private Rect2? _landingBounds;
    private ulong _blockedUntil;
    private bool _landingBlocked;

    public override void _Ready()
    {
        base._Ready();
        _area = GetNode<Area2D>("InteractArea");
        _hint = GetNode<Label>("HintLabel");
        _arrival = GetNode<Marker2D>("ArrivalPoint");
        _area.BodyEntered += OnBodyEntered;
        _area.BodyExited += OnBodyExited;
        _settings = GameSettingsManager.Instance;
        if (GodotObject.IsInstanceValid(_settings)) _settings!.InputBindingsChanged += RefreshHint;
        if (!TargetPortalPath.IsEmpty && GetNodeOrNull<HiddenRoomPortal>(TargetPortalPath) is { } target)
            PairWith(target);
        RefreshHint();
    }

    public override void _ExitTree()
    {
        if (GodotObject.IsInstanceValid(_settings)) _settings!.InputBindingsChanged -= RefreshHint;
        CanUseConnection = null;
        _actor = null;
        _target = null;
    }

    public void PairWith(HiddenRoomPortal other)
    {
        if (other == this || !GodotObject.IsInstanceValid(other)) return;
        // 一个插槽只属于一条连接，防止重新配对留下单向出口。
        if ((_target != null && _target != other) || (other._target != null && other._target != this))
            throw new InvalidOperationException("传送门已经配对，不能重复占用。");
        _target = other;
        other._target = this;
        RefreshHint();
        other.RefreshHint();
    }

    internal void ConfigureArrival(Vector2 worldPosition, Rect2 floorBounds)
    {
        _arrival.GlobalPosition = worldPosition;
        _landingBounds = floorBounds;
    }

    /// <summary>机关、钥匙或谜题完成后可调用；两端同步解锁，不提前揭示隐藏房。</summary>
    public void Unlock()
    {
        IsUnlocked = true;
        if (PairedPortal is { } other)
        {
            other.IsUnlocked = true;
            other.RefreshHint();
        }
        RefreshHint();
        EmitSignal(SignalName.Unlocked);
    }

    public override void _Process(double delta)
    {
        if (_actor != null && (!GodotObject.IsInstanceValid(_actor) || _actor.IsQueuedForDeletion())) _actor = null;
        RefreshHint();
        if (_actor != null && CanInteract(_actor) && SamplePlayer.IsActionJustPressedGlobal(ActionName))
            Interact(_actor);
    }

    protected override bool OnCanInteract(GameActor actor) => actor == _actor && actor.IsInGroup("player")
        && !actor.IsDeadOrDying && actor.CanProcess() && IsVisibleInTree() && CanUseConnection?.Invoke() != false
        && IsUnlocked && PairedPortal is { IsUnlocked: true } && Time.GetTicksMsec() >= _blockedUntil;

    protected override void OnInteract(GameActor actor)
    {
        var target = PairedPortal;
        if (target == null || !target.TryFindLanding(actor, out var landing))
        {
            _landingBlocked = true;
            RefreshHint();
            return;
        }

        ulong until = Time.GetTicksMsec() + (ulong)(Mathf.Max(0.1f, TransferCooldown) * 1000f);
        _blockedUntil = target._blockedUntil = until;
        _landingBlocked = false;
        actor.GlobalPosition = landing;
        actor.Velocity = Vector2.Zero;
        actor.ForceUpdateTransform();
        actor.ResetPhysicsInterpolation();
        actor.GetNodeOrNull<PlayerFallController>("FallController")?.ResetSafeHistory();
        foreach (Node node in GetTree().GetNodesInGroup("companions"))
            if (node is P2CompanionController companion && GodotObject.IsInstanceValid(companion))
            {
                companion.SnapToPlayer();
                companion.ResetPhysicsInterpolation();
            }

        // 楼层先切换房间区域与缩放，再将相机直接对位。
        EmitSignal(SignalName.Teleported, actor);
        if (GetViewport().GetCamera2D() is CameraFollow follow)
        {
            follow.SnapToTarget();
            follow.ResetPhysicsInterpolation();
        }
        GetViewport().GetCamera2D()?.ForceUpdateScroll();
        _actor = null;
        RefreshHint();
    }

    private bool TryFindLanding(GameActor actor, out Vector2 position)
    {
        position = _arrival.GlobalPosition;
        if (actor.GetNodeOrNull<CollisionShape2D>("CollisionShape2D") is not { Shape: { } shape } collision) return false;
        using var query = new PhysicsShapeQueryParameters2D
        {
            Shape = shape,
            CollisionMask = actor.CollisionMask,
            CollideWithAreas = false,
            CollideWithBodies = true,
            Exclude = new Godot.Collections.Array<Rid> { actor.GetRid() },
            Margin = 1f
        };
        Vector2 origin = position;
        for (int ring = 0; ring <= Mathf.Clamp(LandingSearchRings, 0, 8); ring++)
        {
            int samples = ring == 0 ? 1 : ring * 8;
            for (int index = 0; index < samples; index++)
            {
                Vector2 candidate = origin + Vector2.FromAngle(Mathf.Tau * index / samples) * ring * LandingSearchStep;
                Transform2D transform = collision.GlobalTransform;
                transform.Origin += candidate - actor.GlobalPosition;
                if (_landingBounds is { } bounds && !bounds.Encloses(transform * shape.GetRect())) continue;
                query.Transform = transform;
                if (GetWorld2D().DirectSpaceState.IntersectShape(query, 1).Count != 0) continue;
                position = candidate;
                return true;
            }
        }
        return false;
    }

    private void OnBodyEntered(Node2D body)
    {
        if (body is GameActor actor && actor.IsInGroup("player"))
        {
            _actor = actor;
            _landingBlocked = false;
            RefreshHint();
        }
    }

    private void OnBodyExited(Node2D body)
    {
        if (body == _actor) _actor = null;
        RefreshHint();
    }

    private void RefreshHint()
    {
        if (!GodotObject.IsInstanceValid(_hint)) return;
        _hint.Visible = _actor != null && IsEnabled && PairedPortal != null
            && _actor.CanProcess() && CanUseConnection?.Invoke() != false;
        _hint.Text = !IsUnlocked ? "传送装置尚未激活" : _landingBlocked ? "传送落点被阻挡，请稍后重试"
            : _settings?.FormatActionPrompt(PromptTemplate, ActionName) ?? FormatFallbackPrompt();
    }

    private string FormatFallbackPrompt()
    {
        var bindings = InputMap.ActionGetEvents(ActionName);
        string key = bindings.Count > 0 ? bindings[0].AsText() : "?";
        return PromptTemplate.Replace("{KEY}", key);
    }
}
