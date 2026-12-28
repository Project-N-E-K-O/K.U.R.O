using System.Collections.Generic;
using Godot;
using Kuros.Scenes;

namespace Kuros.Companions;

/// <summary>仅计划本同伴在当前房间的自主路线。所有对外点位均为世界坐标。</summary>
internal sealed class P2RoamPlanner
{
    private readonly record struct Region(RoamExclusion2D Node, Transform2D Local, Vector2 Half, Vector2 Corner)
    {
        public bool Contains(Vector2 point) => RoamExclusion2D.Inside(Local * point, Half);
        public bool Crosses(Vector2 from, Vector2 to) => RoamExclusion2D.Crosses(Local * from, Local * to, Half);
    }

    private readonly List<Region> _regions = new();
    private RoomScope2D? _scope;
    public bool HasRegions => _regions.Count > 0;
    public readonly List<RoamExclusion2D> Active = new();
    public readonly List<Vector2> Path = new();

    public void Refresh(P2CompanionController actor)
    {
        Active.Clear();
        _regions.Clear();
        _scope = null;
        if (!actor.IsInsideTree() || !actor.GetTree().HasGroup(RoamExclusion2D.Group)
            || !RoomScope2D.TryResolve(actor, out _scope)) return;
        foreach (var entry in actor.GetTree().GetNodesInGroup(RoamExclusion2D.Group))
        {
            if (entry is not RoamExclusion2D area || area.GetWorld2D() != actor.GetWorld2D()
                || !area.InRoom(_scope)) continue;
            var local = area.GlobalTransform.AffineInverse();
            // 世界圆形余量在矩形两条局部坐标轴上的投影。非等比缩放及旋转的父级均参与计算。
            var scale = new Vector2(new Vector2(local.X.X, local.Y.X).Length(), new Vector2(local.X.Y, local.Y.Y).Length());
            var half = area.Size * 0.5f + Footprint(actor, local) + scale * Mathf.Max(0, actor.RoamClearance);
            _regions.Add(new Region(area, local, half, half + scale * Mathf.Max(0.1f, actor.RoamDetourMargin)));
            Active.Add(area);
        }
    }

    private static Vector2 Footprint(P2CompanionController actor, Transform2D local)
    {
        var hit = actor.SkillHitArea;
        if (!GodotObject.IsInstanceValid(hit) || !hit!.IsInsideTree()) return Vector2.Zero;
        var origin = local * actor.GlobalPosition;
        var size = Vector2.Zero;
        foreach (uint owner in hit.GetShapeOwners())
        {
            if (hit.IsShapeOwnerDisabled(owner)) continue;
            var transform = local * hit.GlobalTransform * hit.ShapeOwnerGetTransform(owner);
            for (int i = 0; i < hit.ShapeOwnerGetShapeCount(owner); ++i)
            {
                var rect = transform * hit.ShapeOwnerGetShape(owner, i).GetRect();
                size = size.Max((rect.Position - origin).Abs()).Max((rect.End - origin).Abs());
            }
        }
        return size;
    }

    private bool InRoom(Vector2 point) => point.IsFinite() && (_scope == null || _scope.Contains(point));

    public bool Safe(Vector2 point)
    {
        if (!InRoom(point)) return false;
        foreach (var region in _regions)
            if (region.Contains(point)) return false;
        return true;
    }

    // 从区内出发只豁免已经重叠的区域。上层先选最近出口，不允许以此跳过其他区域。
    public bool Clear(Vector2 from, Vector2 to)
    {
        if (!InRoom(to)) return false;
        foreach (var region in _regions)
            if (!region.Contains(from) && region.Crosses(from, to)) return false;
        return true;
    }

    public bool TryExit(Vector2 from, out Vector2 exit)
    {
        var nearest = from;
        float distance = float.PositiveInfinity;
        foreach (var region in _regions)
        {
            if (!region.Contains(from)) continue;
            var point = region.Local * from;
            var corner = region.Corner;
            void Consider(Vector2 local)
            {
                var candidate = region.Node.ToGlobal(local);
                float d = candidate.DistanceSquaredTo(from);
                if (d >= distance || !Safe(candidate) || !Clear(from, candidate)) return;
                distance = d;
                nearest = candidate;
            }
            foreach (int sign in new[] { -1, 1 })
            {
                Consider(new Vector2(point.X, sign * corner.Y));
                Consider(new Vector2(sign * corner.X, point.Y));
                Consider(new Vector2(sign * corner.X, corner.Y));
                Consider(new Vector2(sign * corner.X, -corner.Y));
            }
        }
        exit = nearest;
        return float.IsFinite(distance);
    }

    // 每帧复查当前段。绕行点未到达但已有直视路径时可以提前转向，不按到达距离切角。
    public bool TryNext(Vector2 from, Vector2 goal, out Vector2 next)
    {
        next = from;
        if (!Safe(goal)) { Path.Clear(); return false; }
        if (Safe(from) && Path.Count != 0 && Path[^1] == goal)
        {
            for (int i = Path.Count - 1; i >= 0; --i)
            {
                if (!Clear(from, Path[i])) continue;
                Path.RemoveRange(0, i);
                next = Path[0];
                return true;
            }
        }
        if (!TryPlan(from, goal, Path)) return false;
        next = Path[0];
        return true;
    }

    public bool TryPlan(Vector2 from, Vector2 goal, List<Vector2> result)
    {
        result.Clear();
        if (!Safe(goal)) return false;
        if (!Safe(from))
        {
            if (!TryExit(from, out var exit)) return false;
            result.Add(exit);
            from = exit;
        }
        if (Clear(from, goal)) { result.Add(goal); return true; }

        // 只在直达受阻且没有可复用路径时构造可见图。节点数取决于本房配置。
        var points = new List<Vector2> { from, goal };
        void Add(Vector2 p) { if (Safe(p)) points.Add(p); }
        foreach (var region in _regions)
        {
            foreach (var marker in region.Node.DetourPoints)
                if (GodotObject.IsInstanceValid(marker) && marker.IsInsideTree() && !marker.IsQueuedForDeletion()
                    && marker.GetWorld2D() == region.Node.GetWorld2D()) Add(marker.GlobalPosition);
            if (!region.Node.UseCorners) continue;
            var corner = region.Corner;
            Add(region.Node.ToGlobal(corner));
            Add(region.Node.ToGlobal(-corner));
            Add(region.Node.ToGlobal(new Vector2(-corner.X, corner.Y)));
            Add(region.Node.ToGlobal(new Vector2(corner.X, -corner.Y)));
        }
        var cost = new float[points.Count];
        var visited = new bool[points.Count];
        var previous = new int[points.Count];
        System.Array.Fill(cost, float.PositiveInfinity);
        cost[0] = 0;
        while (true)
        {
            int best = -1;
            for (int i = 0; i < points.Count; ++i)
                if (!visited[i] && float.IsFinite(cost[i]) && (best < 0 || cost[i] < cost[best])) best = i;
            if (best < 0) { result.Clear(); return false; }
            if (best == 1) break;
            visited[best] = true;
            for (int i = 1; i < points.Count; ++i)
            {
                if (visited[i]) continue;
                float candidate = cost[best] + points[best].DistanceTo(points[i]);
                if (candidate >= cost[i] || !Clear(points[best], points[i])) continue;
                cost[i] = candidate;
                previous[i] = best;
            }
        }
        int offset = result.Count;
        for (int i = 1; i != 0; i = previous[i]) result.Add(points[i]);
        result.Reverse(offset, result.Count - offset);
        return true;
    }
}
