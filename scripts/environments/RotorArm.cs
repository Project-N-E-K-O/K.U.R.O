using Godot;
using Kuros.Items.World;
using System.Collections.Generic;

namespace Kuros.Environments;

/// <summary>固定底座。宿主提供目标，只有 Pivot 和它的子节点随探头转动。</summary>
[Tool, GlobalClass]
public partial class RotorArm : Node2D
{
    [Export] public Node2D Pivot { get; set; } = null!;
    [Export] public RotorArmVisual Visual { get; set; } = null!;
    [Export] public RotorRearSector RearSector { get; set; } = null!;
    [Export] public Marker2D Dock { get; set; } = null!;
    [Export(PropertyHint.Range, "1,180,1")] public float DegreesPerSecond { get; set; } = 32;
    /// <summary>轴心附近的追踪倍率。1 保持匀速，不影响家具回弹。</summary>
    [Export(PropertyHint.Range, "1,10,0.05")] public float InnerSpeedMultiplier { get; set; } = 1;
    /// <summary>沿轴心到宝箱端的线段，玩家进入此距离后达到最高追踪转速。</summary>
    [Export(PropertyHint.Range, "0,1400,10")] public float InnerSpeedRadius { get; set; } = 300;
    /// <summary>越过实体杆端半径后，蓝端加速效果衰减至零的距离。</summary>
    [Export(PropertyHint.Range, "1,500,1")] public float DockSpeedFalloff { get; set; } = 100;
    /// <summary>追踪转速每秒最多降低的度数。数值越小，减速越慢。设为 0 关闭惯性。</summary>
    [Export(PropertyHint.Range, "0,1000,5")] public float TrackingDeceleration { get; set; } = 120;
    /// <summary>越过目标到回正的秒数。越长则过冲越远，设为 0 对准即停。</summary>
    [Export(PropertyHint.Range, "0,1.5,0.05")] public float ReturnDuration { get; set; } = .4f;
    private float _trackingSpeed;
    private float _turnVelocity;
    private float _returnElapsed = -1;
    internal float MaxTrackingSpeed => DegreesPerSecond * Mathf.Max(1, InnerSpeedMultiplier);

    [Export] public CollisionShape2D Bar { get; set; } = null!;
    [Export] public RotorHitArea? HitArea { get; set; }
    private bool _fitHitAreaToBar = true;
    /// <summary>关闭时保留 HitArea 中手工设置的矩形尺寸与偏移。</summary>
    [Export]
    public bool FitHitAreaToBar
    {
        get => _fitHitAreaToBar;
        set { _fitHitAreaToBar = value; UpdateGeometry(); }
    }
    private float _hitMargin = 32;
    [Export(PropertyHint.Range, "0,100,1")]
    public float HitMargin
    {
        get => _hitMargin;
        set { _hitMargin = Mathf.Max(0, value); UpdateGeometry(); }
    }
    private float _endPadding = 150;
    [Export(PropertyHint.Range, "0,400,1")]
    public float EndPadding
    {
        get => _endPadding;
        set { _endPadding = value; UpdateGeometry(); }
    }
    [Export(PropertyHint.Layers2DPhysics)] public uint FurnitureMask { get; set; } = 8;
    [Export(PropertyHint.Range, "0,180,1")] public float BounceSpeed { get; set; } = 65;
    [Export(PropertyHint.Range, "10,1500,10")] public float BounceDeceleration { get; set; } = 360;
    private float _bounce;
    // 家具可能直接落在杆上。只在回弹及回到原接触角期间容许已有重叠。
    private float _contactAngle;
    private readonly HashSet<ulong> _overlap = new();
    private readonly HashSet<ulong> _hits = new();
    private float _lastDirection = 1;
    private readonly PhysicsShapeQueryParameters2D _query = new();
    private float _radius = 700;
    [Export(PropertyHint.Range, "500,1400,10")]
    public float Radius
    {
        get => _radius;
        set { _radius = Mathf.Max(500, value); UpdateGeometry(); }
    }

    public override void _Ready() => UpdateGeometry();

    private void UpdateGeometry()
    {
        if (IsInstanceValid(Dock)) Dock.Position = Vector2.Right * Radius;
        if (IsInstanceValid(Bar) && Bar.Shape is RectangleShape2D shape)
        {
            shape.Size = new Vector2(2 * (Radius + EndPadding), shape.Size.Y);
            if (FitHitAreaToBar && IsInstanceValid(HitArea) && HitArea!.ContactShape?.Shape is RectangleShape2D contact)
                contact.Size = shape.Size + Vector2.One * (2 * HitMargin);
        }
        if (IsInstanceValid(Visual)) Visual.SetRadius(Radius);
        if (IsInstanceValid(RearSector)) RearSector.SetPreviewRadius(Radius);
    }

    private void FindFurniture(float angle, HashSet<ulong> hits)
    {
        hits.Clear();
        if (Bar.Disabled || Bar.Shape is not RectangleShape2D shape) return;
        _query.Shape = shape;
        _query.CollisionMask = FurnitureMask;
        var relative = Pivot.GlobalTransform.AffineInverse() * Bar.GlobalTransform;
        _query.Transform = GlobalTransform * new Transform2D(angle, Pivot.Position) * relative;
        foreach (var hit in GetWorld2D().DirectSpaceState.IntersectShape(_query))
        {
            if (hit["collider"].AsGodotObject() is not StaticBody2D body) continue;
            for (Node? node = body; node != null; node = node.GetParent())
                if (node is RigidBodyWorldItemEntity { ItemDefinition.IsFurniture: true, IsBeingCarried: false } item
                    && !item.IsQueuedForDeletion())
                {
                    hits.Add(body.GetInstanceId());
                    break;
                }
        }
    }

    private float TrackingSpeed(Vector2 offset)
    {
        if (InnerSpeedMultiplier <= 1) return DegreesPerSecond;
        // 红端按轴距追踪。蓝端取到轴心—宝箱锚点线段的距离，沿杆靠近宝箱不会减速。
        var nearest = new Vector2(Mathf.Clamp(offset.X, 0, Radius), 0);
        float outer = Radius + EndPadding;
        float inner = Mathf.Clamp(InnerSpeedRadius, 0, outer - 1);
        float side = Mathf.SmoothStep(inner, outer, offset.DistanceTo(nearest));
        float outside = Mathf.SmoothStep(outer, outer + Mathf.Max(1, DockSpeedFalloff), offset.Length());
        return Mathf.Lerp(MaxTrackingSpeed, DegreesPerSecond, Mathf.Max(side, outside));
    }

    private void ResetReturn()
    {
        _turnVelocity = 0;
        _returnElapsed = -1;
    }

    private float TrackingTurn(float error, float dt)
    {
        float speed = Mathf.DegToRad(_trackingSpeed);
        float step = speed * dt;
        if (ReturnDuration <= 0 || speed <= 0)
        {
            ResetReturn();
            return Mathf.Clamp(error, -step, step);
        }

        if (_returnElapsed < 0)
        {
            if (Mathf.Abs(error) > step)
            {
                _turnVelocity = Mathf.Sign(error) * speed;
                return _turnVelocity * dt;
            }
            // 从静止开始的微调没有余速。跨过目标的这一帧只计入越过后的时间。
            if (_turnVelocity == 0 || error * _turnVelocity < 0)
            {
                ResetReturn();
                return error;
            }
            _returnElapsed = -Mathf.Abs(error) / speed;
        }

        _returnElapsed += dt;
        // 三次曲线从入射角速度起步，末端位移和速度都归零。每帧跟随玩家当前方位。
        float remaining = Mathf.Max(0, 1 - _returnElapsed / ReturnDuration);
        float turn = error + _turnVelocity * _returnElapsed * remaining * remaining;
        if (remaining == 0 || Mathf.Abs(turn) > step) ResetReturn();
        return Mathf.Clamp(turn, -step, step);
    }

    public void Track(Vector2 target, double delta)
    {
        var offset = Pivot.ToLocal(target);
        if (offset.IsZeroApprox()) return;
        float dt = (float)delta;
        float targetSpeed = TrackingSpeed(offset);
        _trackingSpeed = TrackingDeceleration > 0 && _trackingSpeed > targetSpeed
            ? Mathf.MoveToward(_trackingSpeed, targetSpeed, TrackingDeceleration * dt)
            : targetSpeed;
        bool rebounding = _bounce != 0;
        float turn = rebounding ? _bounce * dt : TrackingTurn((-offset).Angle(), dt);
        _bounce = Mathf.MoveToward(_bounce, 0, Mathf.DegToRad(BounceDeceleration) * dt);
        float angle = Pivot.Rotation;
        if (Mathf.IsZeroApprox(turn))
        {
            // 玩家恰好在探头正前方时，直接落下的家具也能触发回弹。
            FindFurniture(angle, _overlap);
            if (_overlap.Count > 0)
            {
                ResetReturn();
                _contactAngle = angle;
                _bounce = -_lastDirection * Mathf.DegToRad(BounceSpeed);
            }
            return;
        }

        float remaining = _contactAngle - angle;
        bool retracing = !rebounding && _overlap.Count > 0 && remaining * turn > 0;
        if (retracing && Mathf.Abs(turn) > Mathf.Abs(remaining)) turn = remaining;
        if (!rebounding) _lastDirection = Mathf.Sign(turn);

        // Sample before committing the turn so a slow frame cannot skip a chair.
        int count = Mathf.CeilToInt(Mathf.Abs(turn) / Mathf.DegToRad(2));
        for (int i = 0; i < count; i++)
        {
            float next = angle + turn / count;
            FindFurniture(next, _hits);
            if (rebounding || retracing)
            {
                _overlap.IntersectWith(_hits);
                _hits.ExceptWith(_overlap);
            }
            if (_hits.Count > 0)
            {
                ResetReturn();
                if (rebounding) _bounce = 0;
                else
                {
                    _contactAngle = angle;
                    FindFurniture(angle, _overlap);
                    _bounce = -Mathf.Sign(turn) * Mathf.DegToRad(BounceSpeed);
                }
                break;
            }
            angle = next;
        }
        Pivot.Rotation = angle;
    }

    internal void ApplyContact(Kuros.Scenes.RoomScope2D scope, SamplePlayer player, double delta)
    {
        if (IsInstanceValid(HitArea) && Pivot.IsAncestorOf(HitArea) && !Bar.Disabled)
            HitArea!.Tick(scope, player, delta);
    }

    public void SetIndicators(bool tracking, bool ready)
    {
        if (!tracking)
        {
            ResetReturn();
            _trackingSpeed = 0;
            _bounce = 0;
            _lastDirection = 1;
            _overlap.Clear();
            if (IsInstanceValid(HitArea) && IsAncestorOf(HitArea)) HitArea!.Stop();
        }
        if (IsInstanceValid(Visual)) Visual.SetIndicators(tracking, ready);
    }
}
