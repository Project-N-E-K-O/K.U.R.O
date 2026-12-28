using Godot;
using System.Collections.Generic;
using System;

namespace Kuros.Environments;

/// <summary>
/// 简单直线往返平台：在「起点（场景摆放位置）」与「起点 + TravelOffset」之间匀速往返。
/// 按 player / enemies / world_items 组筛选乘客，再验证身体碰撞或物件生命周期。
/// 平台先承载，角色状态机随后处理主动移动；重叠平台每帧只承载同一对象一次。
/// </summary>
[Tool, GlobalClass]
public partial class FallMovingPlatform : Node2D
{
    private Vector2 _travelOffset;
    private float _phase;
    private bool _parking;

    /// <summary>沿原轨道驶向中点并保持承托，不改变起始相位。</summary>
    public void ParkAtMidpoint() => _parking = true;
    private bool _showPhasePreview = true;
    private Node2D? _guide;

    /// <summary>终点相对起点的局部偏移，0 表示原地；可做水平、垂直或斜向移动。</summary>
    [Export] public Vector2 TravelOffset
    {
        get => _travelOffset;
        set { _travelOffset = value; RefreshPreview(); }
    }
    /// <summary>移动速度（px/秒）。0 = 原地不动；无加减速，到达端点立刻掉头。</summary>
    [Export(PropertyHint.Range, "1,2000,1,or_greater")] public float Speed { get; set; } = 200;
    /// <summary>首次入树时在完整往返周期中的位置。0 和 1 从起点出发，0.5 从终点返回。</summary>
    [Export(PropertyHint.Range, "0,1,0.01")] public float Phase
    {
        get => _phase;
        set { _phase = value; RefreshPreview(); }
    }
    /// <summary>仅编辑器生效。关闭后显示原始摆放位置，便于调整起点及子节点。</summary>
    [Export] public bool ShowPhasePreview
    {
        get => _showPhasePreview;
        set { _showPhasePreview = value; RefreshPreview(); }
    }
    /// <summary>承载判定区：合格乘客的脚底必须位于本 FallSupportArea，且 SupportEnabled。</summary>
    [Export] public NodePath SupportPath { get; set; } = new("SupportArea");
    [ExportGroup("Passengers")]
    [Export] public bool CarryPlayers { get; set; } = true;
    [Export] public bool CarryEnemies { get; set; } = true;
    [Export] public bool CarryWorldItems { get; set; } = true;
    /// <summary>该组内对象始终不承载；身体形状全部禁用的角色也自动排除。</summary>
    [Export] public string ExcludedGroup { get; set; } = "platform_carry_excluded";
    /// <summary>家具位移扫掠阻挡层，默认 Environment + Enemy + Player。</summary>
    [Export(PropertyHint.Layers2DPhysics)] public uint FurnitureObstacleMask { get; set; } = 7;
    /// <summary>场景中摆放的局部起点，按相位定位前记录一次。</summary>
    private Vector2 _start;
    private bool _started;
    /// <summary>当前方向：true = 驶向 TravelOffset 终点；false = 驶回起点。</summary>
    private bool _outward = true;
    private FallSupportArea? _support;
    private readonly HashSet<IPlatformPassenger> _attached = new();
    public void RegisterAttachedPassenger(IPlatformPassenger passenger) => _attached.Add(passenger);
    public void UnregisterAttachedPassenger(IPlatformPassenger passenger) => _attached.Remove(passenger);
    /// <summary>平台本帧完成平移后的实际世界位移，供显式附着的地面效果使用。</summary>
    public event Action<Vector2>? WorldDisplaced;
    public FallSupportArea? SupportArea => _support;
    public bool CanAttachEffects => IsInsideTree() && !IsQueuedForDeletion() && CanProcess()
        && PlatformCarryPhysics.IsSupportEnabled(_support);

    private Vector2 PhaseOffset => Phase is > 0 and < 1 ? TravelOffset * Mathf.PingPong(Phase * 2f, 1f) : Vector2.Zero;
    private bool StartsOutward => !(Phase is >= .5f and < 1);

    public override void _Notification(int what)
    {
        if (what == NotificationLocalTransformChanged) RefreshPreview();
    }

    private void RefreshPreview()
    {
        if (!Engine.IsEditorHint() || !IsInsideTree()) return;
        // 只偏移渲染，不改写 Transform、子节点坐标或场景中序列化的轨道起点。
        var visual = Transform;
        if (ShowPhasePreview) visual.Origin += PhaseOffset;
        RenderingServer.CanvasItemSetTransform(GetCanvasItem(), visual);
        if (IsInstanceValid(_guide)) _guide!.QueueRedraw();
    }

    private void DrawPreview()
    {
        if (!ShowPhasePreview || TravelOffset.IsZeroApprox() || Mathf.IsZeroApprox(Transform.Determinant())) return;
        // 行程是父级坐标。去掉平台自身的旋转、缩放，保留房间的变换。
        var guide = _guide!;
        var basis = Transform;
        basis.Origin = Vector2.Zero;
        guide.DrawSetTransformMatrix(basis.AffineInverse());
        var start = -PhaseOffset;
        var end = start + TravelOffset;
        var color = new Color("31e5f2");
        float unit = Mathf.Min(TravelOffset.Length() / 120f, 8f);
        guide.DrawDashedLine(start, end, new Color(color, .75f), unit, unit * 5);
        guide.DrawCircle(start, unit * 2, color);
        guide.DrawCircle(end, unit * 2, color, false, unit * .8f, true);
        var forward = TravelOffset.Normalized() * (StartsOutward ? unit : -unit);
        var side = forward.Orthogonal() * 4;
        var tip = forward * 7;
        guide.DrawCircle(Vector2.Zero, unit * 8, new Color("102639ce"));
        guide.DrawLine(-forward * 5, forward * 2, color, unit * 2, true);
        guide.DrawColoredPolygon([tip, forward + side, forward - side], color);
    }

    public override void _EnterTree()
    {
        if (Engine.IsEditorHint())
        {
            SetPhysicsProcess(false);
            SetNotifyLocalTransform(true);
            RefreshPreview();
            return;
        }
        // 先于承托区和附属机关入树定位。离树重入时保留原行程、当前位置和方向。
        if (_started) return;
        _started = true;
        _start = Position;
        _outward = StartsOutward;
        Position = _start + PhaseOffset;
    }

    public override void _Ready()
    {
        if (Engine.IsEditorHint())
        {
            if (!IsInstanceValid(_guide))
            {
                _guide = new Node2D { ZIndex = 20 };
                _guide.Draw += DrawPreview;
                AddChild(_guide, false, InternalMode.Back);
            }
            RefreshPreview();
            return;
        }
        _support = GetNodeOrNull<FallSupportArea>(SupportPath);
        // 比玩家（默认优先级 0）更早执行：先移动平台并带动乘客，再让玩家处理自己的移动/碰撞。
        ProcessPhysicsPriority = -100;
    }

    public override void _PhysicsProcess(double delta)
    {
        if (Engine.IsEditorHint()) return;
        // 两端点之间直线插值，MoveToward 保证恒速且不会越过目标。
        Vector2 target = _start + (_parking ? TravelOffset * .5f : _outward ? TravelOffset : Vector2.Zero);
        if (_parking && Position == target) return;
        Vector2 next = Position.MoveToward(target, Mathf.Max(0, Speed) * (float)delta);

        // 本节点 Position 是父级局部坐标；乘客在世界坐标移动，需要把位移换算到世界空间
        // （父节点带缩放/旋转时直接加 (next - Position) 会错位）。
        Vector2 displacement = GetParent() is Node2D parent
            ? parent.GlobalTransform.BasisXform(next - Position) : next - Position;

        var riders = new List<Node>();
        if (PlatformCarryPhysics.IsSupportEnabled(_support) && !displacement.IsZeroApprox())
        {
            var seen = new HashSet<ulong>();
            if (CarryPlayers) Collect("player", riders, seen);
            if (CarryEnemies) Collect("enemies", riders, seen);
            if (CarryWorldItems) Collect("world_items", riders, seen);
        }

        // 先移动平台，再把同样的位移施加给乘客（MoveAndCollide：撞墙会被挡，不会被硬推进墙里）。
        Vector2 previousWorldPosition = GlobalPosition;
        Position = next;
        foreach (var rider in riders)
        {
            if (!IsInstanceValid(rider) || rider.IsQueuedForDeletion()) continue;
            ApplyMotion(rider as IPlatformPassenger, rider as Node2D, displacement);
        }
        Vector2 actualDisplacement = GlobalPosition - previousWorldPosition;
        if (CanAttachEffects && !actualDisplacement.IsZeroApprox())
            foreach (var attached in new List<IPlatformPassenger>(_attached))
            {
                if (attached is GodotObject obj && !IsInstanceValid(obj)) { _attached.Remove(attached); continue; }
                ApplyMotion(attached, attached.PlatformTarget, actualDisplacement);
            }
        if (!actualDisplacement.IsZeroApprox()) WorldDisplaced?.Invoke(actualDisplacement);

        // 到端点后掉头（MoveToward 保证不会越过，所以近似相等即可）。
        if (!_parking && Position.IsEqualApprox(target)) _outward = !_outward;
    }

    private void Collect(string group, List<Node> riders, HashSet<ulong> seen)
    {
        foreach (Node node in GetTree().GetNodesInGroup(group))
        {
            if (!seen.Add(node.GetInstanceId()) || node.IsQueuedForDeletion() || !node.CanProcess()
                || (!string.IsNullOrEmpty(ExcludedGroup) && node.IsInGroup(ExcludedGroup))) continue;
            var sensor = GroundContactSensor.For(node);
            if (!PlatformCarryPhysics.CanStand(node, sensor)) continue;
            bool supported = sensor != null ? sensor.SampleNow().Platform == this
                : node is Node2D actor && PlatformCarryPhysics.IsOnPlatform(GetWorld2D(),
                    PlatformCarryPhysics.CharacterGroundPosition(actor), this);
            if (supported)
                riders.Add(node);
        }
    }

    private void ApplyMotion(IPlatformPassenger? passenger, Node2D? target, Vector2 motion)
    {
        if (!IsInstanceValid(target) || !target!.IsInsideTree() || target.IsQueuedForDeletion() || !target.CanProcess()
            || !string.IsNullOrEmpty(ExcludedGroup) && target.IsInGroup(ExcludedGroup)
            || target.IsInGroup("world_items") && !CarryWorldItems
            || target.IsInGroup("player") && !CarryPlayers || target.IsInGroup("enemies") && !CarryEnemies) return;
        PlatformCarryPhysics.ApplyMotion(passenger, target, motion, FurnitureObstacleMask);
    }
}
