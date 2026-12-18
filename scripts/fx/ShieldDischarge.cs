using Godot;
using Kuros.Core;
using Kuros.Core.Interactions;
using System.Collections.Generic;

namespace Kuros.Fx;

internal static class ShieldEllipse
{
    internal static bool Contains(Vector2 delta, float radius, float depthRatio)
    {
        delta.Y /= depthRatio;
        return radius > 0 && delta.LengthSquared() <= radius * radius;
    }

    // 在第一象限求最近点。将拉格朗日乘子平移 b² 后，椭圆方程在正半轴单调递减。
    internal static Vector2 Nearest(Vector2 delta, float a, float b)
    {
        if (a <= 0 || b <= 0) return Vector2.Zero;
        float x = Mathf.Abs(delta.X), y = Mathf.Abs(delta.Y);
        float gap = (a - b) * (a + b);
        float u, v;
        if (y == 0)
        {
            // 长轴上的内部点可能有两个等距解，固定选下侧。
            u = gap > 0 ? Mathf.Min(1, a * x / gap) : 1;
            v = Mathf.Sqrt(1 - u * u);
        }
        else
        {
            float low = b * y, high = a * x + b * y;
            for (int i = 0; i < 24; i++)
            {
                float mid = (low + high) * .5f;
                u = a * x / (mid + gap);
                v = b * y / mid;
                if (u * u + v * v > 1) low = mid;
                else high = mid;
            }
            u = a * x / (high + gap);
            v = Mathf.Sqrt(Mathf.Max(0, 1 - u * u));
        }
        return new Vector2(delta.X < 0 ? -a * u : a * u, delta.Y < 0 ? -b * v : b * v);
    }
}

// 一次放电共用一个绘制节点和材质，命中数量不增加射线或场景实例。
public partial class ShieldDischarge : Node2D
{
    [Export] public Texture2D? Bolt { get; set; }
    [Export] public float Duration { get; set; } = .2f;
    [Export] public float Width { get; set; } = 120;
    [Export(PropertyHint.Range, "0.1,1,0.01")] public float OriginDepthRatio { get; set; } = .5f;
    internal int TargetCount => _targets.Count;
    private float _radius, _depthRatio, _ringRadius;
    private readonly List<GameActor> _targets = new();
    private float _remaining;

    internal void Strike(GameActor enemy, float radius, float depthRatio, float ringRadius)
    {
        if (_remaining <= 0) _targets.Clear();
        _radius = radius;
        _depthRatio = depthRatio;
        _ringRadius = ringRadius;
        _targets.Add(enemy);
        _remaining = Duration;
        SetProcess(true);
        QueueRedraw();
    }

    private bool _finishing;

    internal void Finish()
    {
        if (_remaining > 0) _finishing = true;
        else QueueFree();
    }

    public override void _Ready() => SetProcess(false);

    public override void _Process(double delta)
    {
        _remaining -= (float)delta;
        if (_remaining <= 0)
        {
            _targets.Clear();
            SetProcess(false);
            if (_finishing) QueueFree();
        }
        QueueRedraw();
    }

    public override void _Draw()
    {
        if (_remaining <= 0 || Bolt == null || GetParent() is not GameActor source) return;
        var center = source.GetVisualAnchorWorld();
        float depth = _ringRadius * Mathf.Clamp(OriginDepthRatio, .1f, 1);
        float t = _remaining / Duration;
        float width = Width * Mathf.Min(1, t * 3);
        foreach (var target in _targets)
        {
            if (!WorldInteractionFocus.Valid(target) || !target.IsVisibleInTree() || target.IsDeadOrDying
                || !ShieldEllipse.Contains(target.GlobalPosition - source.GlobalPosition, _radius, _depthRatio)) continue;
            var end = target.GetVisualAnchorWorld();
            var origin = center + ShieldEllipse.Nearest(end - center, _ringRadius, depth);
            var offset = end - origin;
            if (offset.IsZeroApprox()) continue;
            DrawSetTransformMatrix(GlobalTransform.AffineInverse() * new Transform2D(offset.Angle(), origin));
            DrawTextureRect(Bolt, new Rect2(0, -width / 2, offset.Length(), width), false);
        }
    }
}
