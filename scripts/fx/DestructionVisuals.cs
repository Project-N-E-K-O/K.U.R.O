using Godot;
using Kuros.Items;

namespace Kuros.Fx;

/// <summary>纯视觉破坏特效接收来源的世界范围，不参与伤害、碰撞或掉落。</summary>
public interface IDestructionVisualEffect
{
    void ConfigureDestruction(Rect2 worldBounds);
}

public interface IDestructionTierEffect
{
    void ConfigureDestructionTier(ThrowableTier tier);
}

public static class DestructionVisuals
{
    /// <summary>在入树前传入实际美术范围；只有声明该能力的特效才读取来源。</summary>
    public static void Configure(Node effect, Node2D source, Node2D? visual = null, ThrowableTier tier = ThrowableTier.None)
    {
        if (effect is not IDestructionVisualEffect receiver) return;
        if (effect is IDestructionTierEffect tierReceiver) tierReceiver.ConfigureDestructionTier(tier);
        if (visual != null && TryVisualRect(visual, out var preferred))
        {
            receiver.ConfigureDestruction(preferred);
            return;
        }
        Rect2? bounds = null;
        Collect(source, ref bounds);
        if (bounds.HasValue) receiver.ConfigureDestruction(bounds.Value);
    }

    /// <summary>先定位再入树，确保一次性粒子在 _Ready 使用最终变换。</summary>
    public static void PlaceAndAdd(Node2D effect, Node parent, Vector2 worldPosition)
    {
        effect.Position = !effect.TopLevel && parent is Node2D node ? node.ToLocal(worldPosition) : worldPosition;
        parent.AddChild(effect);
    }

    private static void Collect(Node node, ref Rect2? bounds)
    {
        string name = node.Name.ToString();
        if (name.Contains("Shadow", System.StringComparison.OrdinalIgnoreCase)
            || node is GpuParticles2D or CpuParticles2D) return;
        // Outline 往往是主体 Sprite 的父节点，跳过它自身而保留其子树。
        if (!name.Contains("Outline", System.StringComparison.OrdinalIgnoreCase)
            && !name.Contains("Highlight", System.StringComparison.OrdinalIgnoreCase)
            && node is Node2D visual && TryVisualRect(visual, out var rect))
            bounds = bounds.HasValue ? bounds.Value.Merge(rect) : rect;
        foreach (var child in node.GetChildren()) Collect(child, ref bounds);
    }

    internal static bool TryVisualRect(Node2D visual, out Rect2 bounds)
    {
        Rect2 rect;
        switch (visual)
        {
            case Sprite2D { Texture: not null } sprite:
                rect = sprite.GetRect();
                break;
            case AnimatedSprite2D { SpriteFrames: not null } animated:
                var texture = animated.SpriteFrames.GetFrameTexture(animated.Animation, animated.Frame);
                if (texture == null) { bounds = default; return false; }
                var size = texture.GetSize();
                rect = new Rect2(animated.Offset - (animated.Centered ? size * .5f : Vector2.Zero), size);
                break;
            default:
                bounds = default;
                return false;
        }
        // 使用实际全局变换，包括投掷中的刚体、父级缩放、负缩放及 Sprite.Offset。
        var transform = visual.GlobalTransform;
        bounds = new Rect2(transform * rect.Position, Vector2.Zero);
        bounds = bounds.Expand(transform * new Vector2(rect.End.X, rect.Position.Y));
        bounds = bounds.Expand(transform * rect.End);
        bounds = bounds.Expand(transform * new Vector2(rect.Position.X, rect.End.Y));
        return bounds.Size.X > 0 && bounds.Size.Y > 0;
    }
}
