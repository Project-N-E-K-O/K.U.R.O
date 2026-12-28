using Godot;

namespace Kuros.Builds.Replica;

/// <summary>附身的选区和外观只依赖角色视觉，不添加物理判定。</summary>
internal static class ReplicaAttachment
{
    internal static bool PointsAt(SamplePlayer player, Vector2 cursor, Rect2 localRect)
    {
        if (!cursor.IsFinite() || !localRect.HasArea() || !localRect.IsFinite()) return false;
        // 随可见身体升降，不把武器、影子或地面受击框并入选区。
        Node2D body = player.VisualGroup ?? (Node2D)player;
        var point = body.ToLocal(cursor);
        if (!localRect.HasPoint(point)) return false;

        // 以选区宽度为基准，向头顶和双脚收窄，留出脚侧的近距离外放空间。
        var uv = (point - localRect.Position) / localRect.Size;
        float crown = Mathf.SmoothStep(0f, .18f, uv.Y);
        float feet = Mathf.SmoothStep(.8f, .9f, uv.Y);
        float halfWidth = Mathf.Lerp(.35f, .5f, crown) - .22f * feet;
        return Mathf.Abs(uv.X - .5f) <= halfWidth;
    }

    internal static void Style(PlayerReplica copy, int layer)
    {
        if (copy.VisualGroup is not { } group) return;
        // 同脚点时只将投影视觉放到本体背后，避免多层残留与低电闪烁遮住本体。
        // 关闭纵深排序的场景由 PlayerReplica 自身的预制体提供后层。
        if (copy.GetParent() is CanvasItem { YSortEnabled: true }) group.ZIndex = -1;
        if (group.Hologram == null || group.Material is not ShaderMaterial material) return;

        // Attach 为每个实例复制了合成材质。保留扫描和预警，第二层在青色轮廓外再显一圈蓝光。
        float width = layer == 0 ? 9f : 14f;
        var rim = layer == 0 ? new Color(.18f, 1f, .98f) : new Color(.24f, .53f, 1f, .72f);
        float extra = Mathf.Max(0f, width - material.GetShaderParameter("outline_size").AsSingle());
        material.SetShaderParameter("outline_color", rim);
        material.SetShaderParameter("outline_size", width);
        group.FitMargin += extra;
        group.ClearMargin += extra;
    }
}
