using Godot;

namespace Kuros.Scenes;

/// <summary>按调用方指定的墙段和容器放置墙面美术。门洞、碰撞与调试标记由生成器负责。</summary>
internal static class GridWallRenderer
{
    internal static Rect2 GetBounds(Vector2 start, Vector2 span, Vector2 inset) =>
        new(start + inset.Min(Vector2.Zero), span + inset.Abs());

    internal static bool Draw(Node2D parent, Vector2 start, Vector2 span, Vector2 inset,
        GridWallVisual? art, bool centerOnModule = false, Vector2? exteriorCenter = null, Node2D? fillParent = null)
    {
        if (art == null || inset == Vector2.Zero) return false;
        var bounds = GetBounds(start, span, inset);
        Vector2 direction = span.X == 0f ? Vector2.Down : Vector2.Right;
        float length = span.Dot(direction);
        Vector2 mirror = new(art.FlipHorizontally ? -1f : 1f, 1f);
        Vector2 anchor = centerOnModule ? bounds.GetCenter() : start + inset;
        if (art.VisualScene is { } scene && art.HasValidLength && scene.CanInstantiate())
        {
            var instance = scene.Instantiate();
            if (instance is Node2D visual)
            {
                int count = art.RepeatScene && !centerOnModule
                    ? Mathf.Max(1, Mathf.FloorToInt(length / art.ReferenceLength))
                    : 1;
                Vector2 step = direction * art.ReferenceLength;
                for (int i = 0; i < count; i++)
                {
                    var wall = i == 0 ? visual : scene.Instantiate<Node2D>();
                    Vector2 localAnchor = art.FootAnchor;
                    Vector2 placementAnchor = anchor + step * i;
                    if ((centerOnModule || exteriorCenter.HasValue) &&
                        wall.GetNodeOrNull<Marker2D>("WallAnchor") is { } marker)
                    {
                        localAnchor = wall.Transform * marker.Position;
                        if (exteriorCenter is { } center)
                            placementAnchor = center + step * (i - (count - 1) * 0.5f);
                    }
                    Place(parent, wall, placementAnchor, localAnchor, mirror);
                }
                return true;
            }
            instance.Free();
        }
        if (art.TiledTexture is { } texture && art.HasValidLength)
        {
            int count = centerOnModule ? 1 : Mathf.Max(1, Mathf.FloorToInt(length / art.ReferenceLength));
            Vector2 step = direction * art.ReferenceLength;
            for (int i = 0; i < count; i++)
            {
                var tile = new Sprite2D
                {
                    Name = "WallTile",
                    Texture = texture,
                    Centered = false
                };
                Place(parent, tile, anchor + step * i, art.FootAnchor, mirror);
            }
            return true;
        }
        if (art.FillColor.A > 0f)
        {
            Fill(fillParent ?? parent, bounds, art.FillColor, "WallFill");
            return true;
        }
        return false;
    }

    internal static void Place(Node2D parent, Node2D visual, Vector2 anchor, Vector2 localAnchor, Vector2 mirror)
    {
        // Z 层和排序原点由墙体场景根节点设置。这里仅应用摆放和镜像。
        var placement = new Transform2D(new Vector2(mirror.X, 0f), Vector2.Down, anchor);
        Transform2D visualTransform = visual.Transform;
        visualTransform.Origin -= localAnchor;
        visual.Transform = placement * visualTransform;
        parent.AddChild(visual, forceReadableName: true);
    }

    internal static void Fill(Node2D parent, Rect2 bounds, Color color, string name)
    {
        parent.AddChild(new ColorRect
        {
            Name = name,
            Position = bounds.Position,
            Size = bounds.Size,
            Color = color,
            MouseFilter = Control.MouseFilterEnum.Ignore
        }, forceReadableName: true);
    }
}
