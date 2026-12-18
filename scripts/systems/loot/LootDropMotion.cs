using System.Collections.Generic;
using Godot;
using Kuros.Items.Pickups;

namespace Kuros.Systems.Loot;

/// <summary>仅负责掉落表现。暂时接管节点处理与刚体，落地后恢复原状态，不进入武器投掷/伤害流程。</summary>
public partial class LootDropMotion : Node
{
    private const string FlightMeta = "loot_drop_in_flight";
    [Signal] public delegate void LandedEventHandler();
    public LootDropMotionPlan Plan { get; private set; }
    public float Progress { get; private set; }
    public float CurrentHeight { get; private set; }
    public bool IsFlying { get; private set; } = true;
    private Node2D _root = null!;
    private ProcessModeEnum _originalMode;
    private readonly List<(Node2D Node, Vector2 Position, ProcessModeEnum Mode)> _visuals = new();
    private readonly List<(RigidBody2D Node, Transform2D Transform, bool Freeze)> _bodies = new();
    private Node2D? _shadow;
    private Vector2 _shadowScale;
    private float _elapsed;
    private bool _initialized;
    private bool _finishing;
    private LootDropPresentation _settings = null!;

    public static bool IsInFlight(Node node) => node.HasMeta(FlightMeta) && node.GetMeta(FlightMeta).AsBool();

    internal static void Prepare(Node2D root, LootDropPresentation settings, LootDropMotionPlan plan)
    {
        var motion = new LootDropMotion { Name = "LootDropMotion", _root = root, _settings = settings,
            Plan = plan, _originalMode = root.ProcessMode, ProcessMode = ProcessModeEnum.Pausable };
        root.SetMeta(FlightMeta, true);
        root.ProcessMode = ProcessModeEnum.Disabled;
        root.AddChild(motion);
    }

    public override void _Ready() => Callable.From(Initialize).CallDeferred();

    private void Initialize()
    {
        if (!GodotObject.IsInstanceValid(_root) || _root.IsQueuedForDeletion()) return;
        _shadow = !_settings.ShadowPath.IsEmpty ? _root.GetNodeOrNull<Node2D>(_settings.ShadowPath) : null;
        if (_shadow == null && _root is Kuros.Items.World.RigidBodyWorldItemEntity item && !item.ShadowPath.IsEmpty)
            _shadow = _root.GetNodeOrNull<Node2D>(item.ShadowPath);
        _shadow ??= _root.GetNodeOrNull<Node2D>("shadow");
        _shadow ??= _root.FindChild("Shadow", true, false) as Node2D;
        if (_shadow != null) _shadowScale = _shadow.Scale;
        FindBodies(_root);
        var visual = !_settings.VisualRootPath.IsEmpty ? _root.GetNodeOrNull<Node2D>(_settings.VisualRootPath) : null;
        if (visual != null && visual != _root && visual != _shadow && visual is not CollisionObject2D) AddVisual(visual);
        else FindVisuals(_root);
        _initialized = true;
        ApplyPose(0);
    }

    private void FindBodies(Node node)
    {
        if (node is RigidBody2D body)
        {
            _bodies.Add((body, body.Transform, body.Freeze));
            body.Freeze = true;
            body.LinearVelocity = Vector2.Zero;
            body.AngularVelocity = 0;
        }
        foreach (Node child in node.GetChildren()) if (child != this) FindBodies(child);
    }

    private void FindVisuals(Node node)
    {
        foreach (Node child in node.GetChildren())
        {
            if (child == this || child == _shadow) continue;
            if (child is Node2D drawing && child is Sprite2D or AnimatedSprite2D or Polygon2D or Line2D or MeshInstance2D or MultiMeshInstance2D or GpuParticles2D or CpuParticles2D)
                AddVisual(drawing);
            else FindVisuals(child);
        }
    }

    private void AddVisual(Node2D visual)
    {
        _visuals.Add((visual, visual.Position, visual.ProcessMode));
        // 金币序列帧等原生视觉动画继续播放；物品本身的吸附/运动逻辑保持暂停。
        visual.ProcessMode = ProcessModeEnum.Pausable;
    }

    public override void _PhysicsProcess(double delta)
    {
        if (!_initialized || _finishing || _root.IsQueuedForDeletion()) return;
        _elapsed += (float)delta;
        Progress = Mathf.Clamp((_elapsed - Plan.StartDelay) / Plan.Duration, 0, 1);
        ApplyPose(Progress);
        if (Progress >= 1)
        {
            _finishing = true;
            Callable.From(Finish).CallDeferred();
        }
    }

    private void ApplyPose(float progress)
    {
        _root.GlobalPosition = Plan.Origin.Lerp(Plan.Target, progress);
        foreach (var state in _bodies)
            if (GodotObject.IsInstanceValid(state.Node)) state.Node.Transform = state.Transform;
        CurrentHeight = Plan.HeightAt(progress);
        var visualOffset = Plan.InitialVisualOffset * (1 - progress) + Vector2.Up * CurrentHeight;
        foreach (var state in _visuals)
        {
            if (!GodotObject.IsInstanceValid(state.Node)) continue;
            if (state.Node.GetParent() is Node2D parent)
                state.Node.GlobalPosition = parent.ToGlobal(state.Position) + visualOffset;
            else state.Node.Position = state.Position + visualOffset;
        }
        if (GodotObject.IsInstanceValid(_shadow))
            _shadow!.Scale = _shadowScale * Mathf.Lerp(1, Plan.ShadowMinScale,
                Plan.Height > 0 ? Mathf.Clamp(-visualOffset.Y / Plan.Height, 0, 1) : 0);
    }

    private void Finish()
    {
        if (!IsFlying) return;
        ApplyPose(1);
        Restore();
        if (_root is Coin coin) coin.FinishDropFlight(_elapsed);
        EmitSignal(SignalName.Landed);
        QueueFree();
    }

    private void Restore()
    {
        IsFlying = false;
        foreach (var state in _visuals)
            if (GodotObject.IsInstanceValid(state.Node)) { state.Node.Position = state.Position; state.Node.ProcessMode = state.Mode; }
        if (GodotObject.IsInstanceValid(_shadow)) _shadow!.Scale = _shadowScale;
        foreach (var state in _bodies)
            if (GodotObject.IsInstanceValid(state.Node)) state.Node.Freeze = state.Freeze;
        if (GodotObject.IsInstanceValid(_root))
        {
            _root.RemoveMeta(FlightMeta);
            _root.ProcessMode = _originalMode;
        }
    }

    public override void _ExitTree()
    {
        if (IsFlying && GodotObject.IsInstanceValid(_root) && _root.IsInsideTree() && !_root.IsQueuedForDeletion()) Restore();
    }
}
