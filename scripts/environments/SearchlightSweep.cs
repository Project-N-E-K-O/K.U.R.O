using Godot;
using Kuros.Companions;

namespace Kuros.Environments;

/// <summary>巡扫区域只影响自主路线。多个灯可以引用同一范围，最后一盏关闭才释放。</summary>
[GlobalClass]
public partial class SearchlightSweep : RoamExclusion2D
{
    [Export] public SearchlightAlarm? Alarm { get; set; }
    [Export] public Godot.Collections.Array<SearchlightBeam> Lights { get; set; } = new();
    /// <summary>启动后按已启用的灯路和光斑调整中心及尺寸。关闭时沿用手工摆放。</summary>
    [Export] public bool AutoFit { get; set; }
    /// <summary>自动范围每侧的局部余量。Yui 自身占地和绕行余量由路径规划器另行计算。</summary>
    [Export(PropertyHint.Range, "0,200,1,or_greater")] public float SafetyMargin { get; set; } = 5;

    public override void _Ready()
    {
        if (!IsInstanceValid(Scope) && IsInstanceValid(Alarm) && IsInstanceValid(Alarm!.Scope)
            && Alarm.Scope!.GetParent().IsAncestorOf(this))
            Scope = Alarm.Scope;
        if (AutoFit) RefreshGeometry();
    }

    // 路线、目标和对外观察均先检查 IsActive，保证同帧修改半径或启停灯后读到当前范围。
    public override bool IsActive => Enabled && IsInstanceValid(Alarm) && Alarm!.Active && Alarm.CanProcess()
        && RefreshGeometry() && base.IsActive;

    public bool RefreshGeometry()
    {
        if (!IsInsideTree() || IsQueuedForDeletion() || !IsInstanceValid(Alarm) || !Alarm!.IsInsideTree()
            || Alarm.IsQueuedForDeletion() || Alarm.Scope != Scope || Alarm.GetWorld2D() != GetWorld2D()
            || Lights == null || Alarm.Beams == null) return false;

        var room = IsInstanceValid(Scope) && Scope!.IsInsideTree() && !Scope.IsQueuedForDeletion() ? Scope.GetParent() : null;
        if (AutoFit && (room == null || room.IsQueuedForDeletion() || !room.IsAncestorOf(this)
            || !room.IsAncestorOf(Alarm) || !float.IsFinite(SafetyMargin))) return false;
        var frame = GlobalTransform;
        if (!frame.IsFinite() || Mathf.IsZeroApprox(frame.Determinant())) return false;
        var bounds = new Rect2();
        bool found = false;
        foreach (var light in Lights)
        {
            if (!IsInstanceValid(light) || !light.IsInsideTree() || light.IsQueuedForDeletion()
                || !light.Enabled || !light.CanProcess() || !light.IsVisibleInTree()
                || light.GetWorld2D() != GetWorld2D() || !Alarm.Beams.Contains(light)) continue;
            if (!AutoFit) return true;
            // 移动区域不能带动灯本身，也不能把另一间房的同名灯纳入当前区域。
            if (IsAncestorOf(light) || !room!.IsAncestorOf(light)) continue;
            if (!found) frame.Origin = light.GlobalPosition;
            var pose = frame.AffineInverse() * light.GlobalTransform;
            var radii = light.SpotRadii;
            if (!pose.IsFinite() || Mathf.IsZeroApprox(pose.Determinant())
                || !radii.IsFinite() || !light.TravelOffset.IsFinite()) continue;

            // 两条椭圆半轴投影到区域坐标系。每轴用投影分量的平方和开根，兼容旋转、镜像和非等比缩放。
            var x = pose.X * radii.X;
            var y = pose.Y * radii.Y;
            var half = new Vector2(new Vector2(x.X, y.X).Length(), new Vector2(x.Y, y.Y).Length());
            var lane = new Rect2(pose.Origin, pose.BasisXform(light.TravelOffset)).Abs();
            var box = new Rect2(lane.Position - half, lane.Size + half * 2);
            bounds = found ? bounds.Merge(box) : box;
            found = true;
        }
        if (!found) return false;
        var center = frame * bounds.GetCenter();
        var size = bounds.Size + Vector2.One * (2 * Mathf.Max(0, SafetyMargin));
        if (!center.IsFinite() || !size.IsFinite()) return false;
        if (GlobalPosition.DistanceSquaredTo(center) > 1e-8f) GlobalPosition = center;
        Size = size;
        return true;
    }
}
