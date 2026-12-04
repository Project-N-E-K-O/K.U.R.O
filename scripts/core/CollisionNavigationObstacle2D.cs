using System;
using Godot;

namespace Kuros.Core;

/// <summary>
/// 用实体 CollisionShape2D 的占地维护导航烘焙障碍，不改变实体碰撞、受击范围或破坏阶段。
/// 工具模式提供场景预览；运行时同步动画禁用、形状替换、尺寸变化、移动与删除。
/// </summary>
[Tool, GlobalClass]
public partial class CollisionNavigationObstacle2D : NavigationObstacle2D
{
    /// <summary>实体碰撞形状路径，必须直接属于 PhysicsBody2D；不能使用 HitArea 的受击形状。</summary>
    [Export] public NodePath CollisionShapePath { get; set; } = new("../CollisionShape2D");

    /// <summary>是否允许本组件阻挡导航。实际启用还取决于实体碰撞是否存在、启用且有碰撞层。</summary>
    [Export] public bool BlockNavigation { get; set; } = true;

    /// <summary>圆形轮廓的近似分段数；矩形始终为四个顶点，不按美术边缘增加顶点。</summary>
    [Export(PropertyHint.Range, "8,64,2")] public int CurveSegments { get; set; } = 16;

    public bool IsBlockingNavigation => AffectNavigationMesh && Vertices.Length >= 3;

    private Shape2D? _observedShape;
    private Transform2D _lastRelativeTransform;
    private Transform2D _lastGlobalTransform;
    private int _lastSegments;
    private bool _geometryDirty = true;
    private bool _initialized;

    public CollisionNavigationObstacle2D()
    {
        // 默认只影响烘焙；局部回避可在具体场景按需启用，不用它代替导航网格阻挡。
        AvoidanceEnabled = false;
    }

    public override void _EnterTree()
    {
        if (!IsInGroup(NavigationRebakeCoordinator.SourceGeometryGroup))
            AddToGroup(NavigationRebakeCoordinator.SourceGeometryGroup);
        AffectNavigationMesh = false;
        _initialized = false;
        _geometryDirty = true;
    }

    public override void _Ready() => Synchronize();

    public override void _Process(double delta) => Synchronize();

    public override void _ExitTree()
    {
        bool wasBlocking = AffectNavigationMesh;
        AffectNavigationMesh = false;
        if (GodotObject.IsInstanceValid(_observedShape)) _observedShape!.Changed -= MarkGeometryDirty;
        _observedShape = null;
        _initialized = false;
        if (wasBlocking && !Engine.IsEditorHint()) NavigationRebakeCoordinator.RequestRebake(this);
    }

    /// <summary>碰撞占地由生成器或通路动画更新后可立即调用；普通动画和移动也会自动同步。</summary>
    public void Synchronize()
    {
        if (!IsInsideTree()) return;
        var source = GetNodeOrNull<CollisionShape2D>(CollisionShapePath);
        var shape = source?.Shape;
        if (shape != _observedShape)
        {
            if (GodotObject.IsInstanceValid(_observedShape)) _observedShape!.Changed -= MarkGeometryDirty;
            _observedShape = shape;
            if (GodotObject.IsInstanceValid(shape)) shape!.Changed += MarkGeometryDirty;
            _geometryDirty = true;
        }

        var relative = source != null ? GlobalTransform.AffineInverse() * source.GlobalTransform : Transform2D.Identity;
        bool geometryChanged = _geometryDirty || relative != _lastRelativeTransform || CurveSegments != _lastSegments;
        if (geometryChanged)
        {
            Vector2[] points = MakeOutline(shape, CurveSegments);
            for (int i = 0; i < points.Length; i++) points[i] = relative * points[i];
            Vertices = points;
            _geometryDirty = false;
            _lastRelativeTransform = relative;
            _lastSegments = CurveSegments;
            if (Engine.IsEditorHint()) UpdateConfigurationWarnings();
        }

        bool enabled = BlockNavigation && source != null && !source.Disabled && Vertices.Length >= 3
            && source.GetParent() is PhysicsBody2D body && body.CollisionLayer != 0;
        bool wasBlocking = AffectNavigationMesh;
        bool moved = _initialized && GlobalTransform != _lastGlobalTransform;
        AffectNavigationMesh = enabled;
        _lastGlobalTransform = GlobalTransform;
        _initialized = true;

        if (!Engine.IsEditorHint() && (wasBlocking != enabled || (geometryChanged || moved) && (wasBlocking || enabled)))
            NavigationRebakeCoordinator.RequestRebake(this);
    }

    public override string[] _GetConfigurationWarnings()
    {
        var source = GetNodeOrNull<CollisionShape2D>(CollisionShapePath);
        if (source == null) return new[] { "请指定实体 CollisionShape2D；没有实体碰撞的对象不需要此导航障碍。" };
        if (source.GetParent() is not PhysicsBody2D) return new[] { "导航占地必须来自实体 PhysicsBody2D，不能使用 HitArea 的受击形状。" };
        if (MakeOutline(source.Shape, CurveSegments).Length < 3)
            return new[] { "导航占地支持矩形、圆形、胶囊及凸多边形；当前形状缺失或没有有效面积。" };
        return Array.Empty<string>();
    }

    private void MarkGeometryDirty() => _geometryDirty = true;

    private static Vector2[] MakeOutline(Shape2D? shape, int segments)
    {
        segments = Mathf.Clamp(segments, 8, 64);
        switch (shape)
        {
            case RectangleShape2D rectangle when rectangle.Size.X > 0 && rectangle.Size.Y > 0:
                Vector2 half = rectangle.Size * 0.5f;
                return new[] { -half, new Vector2(half.X, -half.Y), half, new Vector2(-half.X, half.Y) };
            case CircleShape2D circle when circle.Radius > 0:
                return MakeCircle(circle.Radius, segments);
            case CapsuleShape2D capsule when capsule.Radius > 0 && capsule.Height > 0:
                float stem = Mathf.Max(0, capsule.Height * 0.5f - capsule.Radius);
                if (Mathf.IsZeroApprox(stem)) return MakeCircle(capsule.Radius, segments);
                int halfSegments = segments / 2;
                var capsulePoints = new Vector2[(halfSegments + 1) * 2];
                for (int i = 0; i <= halfSegments; i++)
                {
                    float angle = Mathf.Pi * i / halfSegments;
                    capsulePoints[i] = Vector2.FromAngle(Mathf.Pi + angle) * capsule.Radius + Vector2.Up * stem;
                    capsulePoints[i + halfSegments + 1] = Vector2.FromAngle(angle) * capsule.Radius + Vector2.Down * stem;
                }
                return capsulePoints;
            case ConvexPolygonShape2D polygon when polygon.Points.Length >= 3:
                var hull = Geometry2D.ConvexHull(polygon.Points);
                if (hull.Length > 1 && hull[0].IsEqualApprox(hull[^1])) Array.Resize(ref hull, hull.Length - 1);
                return hull;
            default:
                return Array.Empty<Vector2>();
        }
    }

    private static Vector2[] MakeCircle(float radius, int segments)
    {
        var points = new Vector2[segments];
        for (int i = 0; i < segments; i++) points[i] = Vector2.FromAngle(Mathf.Tau * i / segments) * radius;
        return points;
    }
}
