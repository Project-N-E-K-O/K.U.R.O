using Godot;
using Kuros.Environments;
using System.Collections.Generic;

namespace Kuros.Fx;

/// <summary>一层一个实例。只接收本场景内的灯具，按实际房间范围绘制环境暗幕。</summary>
internal sealed partial class AmbientLighting2D : Node2D
{
    internal const string Group = "ambient_lighting";
    internal AmbientLightProfile Profile { get; init; } = null!;

    private sealed class Room(Node2D owner, Rect2 bounds, Polygon2D layer, DarkCoverMask mask)
    {
        internal readonly Node2D Owner = owner;
        internal readonly Rect2 Bounds = bounds;
        internal readonly Polygon2D Layer = layer;
        internal readonly DarkCoverMask Mask = mask;
        internal readonly AmbientLightMap Map = new();
        internal readonly List<AmbientLightEmitter2D> Fixtures = new();
        internal SearchlightCover? Challenge;
    }

    private readonly List<Room> _rooms = new();
    private readonly List<AmbientLightEmitter2D> _moving = new();
    private bool _dirty = true;

    public override void _EnterTree()
    {
        AddToGroup(Group);
        ProcessPriority = 151; // 先让本房的挑战暗幕更新，再决定环境层是否需要显示。
        _dirty = true;
    }

    internal void AddRoom(Node2D owner, Rect2 bounds)
    {
        if (!bounds.HasArea()) return;
        Vector2 size = bounds.Size;
        var layer = new Polygon2D
        {
            Name = "AmbientCover",
            Visible = false,
            Position = bounds.Position,
            ZIndex = Profile.CoverZIndex,
            Polygon = [Vector2.Zero, new Vector2(size.X, 0), size, new Vector2(0, size.Y)]
        };
        var mask = DarkCoverMask.Attach(layer);
        if (mask == null) { layer.Free(); return; }
        AddChild(layer, true);
        _rooms.Add(new Room(owner, bounds, layer, mask));
        _dirty = true;
    }

    internal void InvalidateLayout() => _dirty = true;

    private void CollectSources(Node root, Transform2D toLocal)
    {
        _dirty = false;
        _moving.Clear();
        foreach (var room in _rooms)
        {
            room.Fixtures.Clear();
            room.Challenge = null;
        }
        foreach (var node in GetTree().GetNodesInGroup(AmbientLightEmitter2D.Group))
        {
            if (node is not AmbientLightEmitter2D lamp || !root.IsAncestorOf(lamp) ||
                lamp.GetWorld2D() != GetWorld2D()) continue;
            if (lamp.Dynamic) { _moving.Add(lamp); continue; }
            var center = toLocal * lamp.LightTransform.Origin;
            foreach (var room in _rooms)
                if (room.Bounds.HasPoint(center))
                {
                    room.Fixtures.Add(lamp);
                    break;
                }
        }
        foreach (var node in GetTree().GetNodesInGroup(SearchlightCover.Group))
            if (node is SearchlightCover cover && root.IsAncestorOf(cover))
                foreach (var room in _rooms)
                    if (IsInstanceValid(room.Owner) && room.Owner.IsAncestorOf(cover)) room.Challenge = cover;
    }

    public override void _Process(double delta)
    {
        if (!IsVisibleInTree()) return;
        var canvas = GetGlobalTransformWithCanvas();
        if (Mathf.IsZeroApprox(canvas.Determinant())) return;
        var view = canvas.AffineInverse() * GetViewportRect();
        var toLocal = GlobalTransform.AffineInverse();
        var root = GetParent();
        if (_dirty) CollectSources(root, toLocal);
        foreach (var room in _rooms)
        {
            if (!IsInstanceValid(room.Owner) || !room.Owner.IsVisibleInTree() ||
                !view.Intersects(room.Bounds) || Profile.DarkColor.A <= 0)
            {
                room.Layer.Visible = false;
                continue;
            }

            // 警报期间让出暗幕。开箱淡出时抵消前一层已吸收的光，保持背景明暗连续。
            float opacity = 1;
            if (room.Challenge is { } challenge && IsInstanceValid(challenge) && challenge.IsVisibleInTree())
            {
                float blend = challenge.ActiveOpacity;
                opacity = (1 - blend) / Mathf.Max(.001f, 1 - blend * challenge.DarkColor.A);
            }
            room.Layer.Visible = opacity > 0;
            if (!room.Layer.Visible) continue;

            var toMask = toLocal;
            toMask.Origin -= room.Bounds.Position;
            foreach (var lamp in room.Fixtures)
            {
                float strength = lamp.Brightness(root);
                if (strength > 0) room.Map.Collect(lamp, toMask * lamp.LightTransform, strength);
            }
            room.Map.Update(room.Mask, room.Bounds.Size, Profile.TexelSize);
            foreach (var lamp in _moving)
            {
                var pose = toMask * lamp.LightTransform;
                if (!new Rect2(Vector2.Zero, room.Bounds.Size).HasPoint(pose.Origin)) continue;
                float strength = lamp.Brightness(root);
                if (strength <= 0) continue;
                pose.Y *= lamp.DepthRatio;
                room.Mask.Add(pose.Origin, lamp.Radius, 1, lamp.Radius * lamp.Softness,
                    lamp.Color, pose, intensity: strength);
            }
            room.Mask.Submit(Profile.DarkColor, opacity);
        }
    }
}
