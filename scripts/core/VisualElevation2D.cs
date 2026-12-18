using Godot;
using System.Collections.Generic;

namespace Kuros.Core;

/// <summary>一次升降的视觉快照。只移动指定的绘制节点，阴影仅缩放，根节点保留地面坐标。</summary>
internal sealed class VisualElevation2D
{
    private readonly Node2D _root;
    private readonly List<(Node2D Node, Vector2 Origin, float Rotation)> _targets = new();
    private readonly Node2D? _shadow;
    private readonly Vector2 _scale, _shadowOrigin;
    private bool _shadowMoved;
    private bool? _previousYSort;

    internal VisualElevation2D(Node2D root, IEnumerable<Node2D> targets, Node2D? shadow)
    {
        _root = root;
        if (GodotObject.IsInstanceValid(shadow) && root.IsAncestorOf(shadow))
        {
            _shadow = shadow;
            _scale = shadow!.Scale;
            _shadowOrigin = shadow.Position;
        }
        foreach (var node in targets)
        {
            if (!GodotObject.IsInstanceValid(node) || node == root || node == shadow || node is CollisionObject2D
                || !root.IsAncestorOf(node) || _targets.Exists(t => t.Node == node || t.Node.IsAncestorOf(node))) continue;
            _targets.RemoveAll(t => node.IsAncestorOf(t.Node));
            _targets.Add((node, node.Position, node.Rotation));
        }
    }

    internal void Apply(Vector2 worldOffset, float shadowScale, float angle = 0, Vector2 worldPivot = default,
        Vector2 shadowWorldOffset = default)
    {
        // 嵌套 Y 排序会把抬高的子节点与家具逐个比较。升降期间让父场景只按脚下的根节点排序。
        if (!_previousYSort.HasValue && _targets.Count > 0)
        {
            _previousYSort = _root.YSortEnabled;
            _root.YSortEnabled = false;
        }
        foreach (var (node, origin, rotation) in _targets)
        {
            if (!GodotObject.IsInstanceValid(node) || node.GetParent() is not Node2D parent) continue;
            var pivot = angle == 0 ? Vector2.Zero : parent.ToLocal(worldPivot);
            var turn = parent.GlobalTransform.Determinant() < 0 ? -angle : angle;
            node.Position = pivot + (origin - pivot).Rotated(turn) + parent.GlobalTransform.AffineInverse().BasisXform(worldOffset);
            if (angle != 0 || _rotated) node.Rotation = rotation + turn;
        }
        _rotated = angle != 0;
        if (GodotObject.IsInstanceValid(_shadow))
        {
            _shadow!.Scale = _scale * shadowScale;
            if ((_shadowMoved || shadowWorldOffset != Vector2.Zero) && _shadow.GetParent() is Node2D ground)
            {
                _shadow.Position = _shadowOrigin + ground.GlobalTransform.AffineInverse().BasisXform(shadowWorldOffset);
                _shadowMoved = shadowWorldOffset != Vector2.Zero;
            }
        }
    }

    private bool _rotated;
    internal Vector2 HeightOffset(float height) => _root.GlobalTransform.BasisXform(Vector2.Up * height);

    internal void Restore()
    {
        foreach (var (node, origin, rotation) in _targets)
        {
            if (!GodotObject.IsInstanceValid(node)) continue;
            node.Position = origin;
            if (_rotated) node.Rotation = rotation;
        }
        _rotated = false;
        if (GodotObject.IsInstanceValid(_shadow))
        {
            _shadow!.Scale = _scale;
            if (_shadowMoved) _shadow.Position = _shadowOrigin;
        }
        _shadowMoved = false;
        if (_previousYSort.HasValue && GodotObject.IsInstanceValid(_root))
            _root.YSortEnabled = _previousYSort.Value;
        _previousYSort = null;
    }
}
