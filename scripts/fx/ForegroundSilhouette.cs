using Godot;
using System.Collections.Generic;

namespace Kuros.Fx;

/// <summary>只取指定角色可见组的透明度。与主视口共享 Canvas，裁到角色附近，无须复制骨骼或读取 CPU 图像。</summary>
internal sealed class ForegroundSilhouette(string slot)
{
    private static uint _usedLayers;
    private readonly StringName _imageParam = new(slot);
    private readonly StringName _rectParam = new(slot + "_rect");
    private readonly List<CanvasItem> _tagged = new();
    private uint _layer;
    private CanvasItem? _visual;
    private SubViewport? _view;
    private Vector4 _rect;

    private void Tag(CanvasItem item)
    {
        if ((item.VisibilityLayer & _layer) != 0 || item.VisibilityLayer == 0) return;
        item.VisibilityLayer |= _layer;
        _tagged.Add(item);
    }

    private void TagBranch(CanvasItem item)
    {
        Tag(item);
        foreach (var node in item.GetChildren(true))
            if (node is CanvasItem child) TagBranch(child);
    }

    public void Clear()
    {
        foreach (var item in _tagged)
            if (GodotObject.IsInstanceValid(item)) item.VisibilityLayer &= ~_layer;
        _tagged.Clear();
        _usedLayers &= ~_layer;
        _layer = 0;
        _visual = null;
        if (GodotObject.IsInstanceValid(_view)) _view!.QueueFree();
        _view = null;
        _rect = default;
    }

    public void Capture(Node2D owner, CanvasItem visual, uint layers, Rect2 localBounds)
    {
        if (_visual != visual || (_layer & layers) == 0 || (_view != null && _view.World2D != owner.GetWorld2D())) Clear();
        _rect = default;
        if (!localBounds.HasArea()) return;
        var final = Kuros.Managers.GameSettingsManager.GetRenderTransform(visual.GetViewport());
        var screen = final * visual.GetGlobalTransformWithCanvas() * localBounds;
        if (!screen.HasArea() || !screen.Intersects(final * visual.GetViewportRect())) return;
        if (_view == null)
        {
            // 同屏多房间不要共用一个抓取层。只追加声明保留的位，退出时只还原自己改过的位。
            uint available = layers & ~_usedLayers;
            if (available == 0) return;
            _layer = available & (0u - available);
            _usedLayers |= _layer;
            _visual = visual;
            for (var parent = visual.GetParent() as CanvasItem; parent != null; parent = parent.GetParent() as CanvasItem)
                Tag(parent);
            TagBranch(visual);
            _view = new SubViewport
            {
                Disable3D = true, TransparentBg = true, GuiDisableInput = true,
                CanvasCullMask = _layer, RenderTargetUpdateMode = SubViewport.UpdateMode.Disabled
            };
            owner.AddChild(_view, @internal: Node.InternalMode.Back);
            _view.World2D = owner.GetWorld2D();
        }

        // 与主视口逐像素对齐。按块分配，避免呼吸、走动时不断修改纹理尺寸。
        var origin = screen.Position.Floor();
        var size = ((screen.Size + Vector2.One) / 64).Ceil() * 64;
        var textureSize = size.Min(Vector2.One * 1024);
        if (_view.Size != (Vector2I)textureSize) _view.Size = (Vector2I)textureSize;
        var transform = final * visual.GetCanvasTransform();
        transform.Origin -= origin;
        _view.CanvasTransform = transform.Scaled(textureSize / size);
        _view.RenderTargetUpdateMode = SubViewport.UpdateMode.Once;
        _rect = new Vector4(origin.X, origin.Y, size.X, size.Y);
    }

    private static int EffectiveZ(CanvasItem item) => item.ZIndex +
        (item.ZAsRelative && !item.TopLevel && item.GetParent() is CanvasItem parent ? EffectiveZ(parent) : 0);

    // 按实际参与 Y 排序的节点比较。未开启 Y 排序的分支随其根一起绘制。
    private static Node2D SortAnchor(Node2D node)
    {
        while (!node.TopLevel && node.GetParent() is Node2D parent && !parent.YSortEnabled)
            node = parent;
        return node;
    }

    internal static bool InFrontOf(Node2D a, Node2D b)
    {
        int z = EffectiveZ(a).CompareTo(EffectiveZ(b));
        if (z != 0) return z > 0;
        var front = SortAnchor(a);
        var back = SortAnchor(b);
        return front.GlobalPosition.Y == back.GlobalPosition.Y ? a.IsGreaterThan(b)
            : front.GlobalPosition.Y > back.GlobalPosition.Y;
    }

    public void Bind(ShaderMaterial material, bool enabled)
    {
        var rect = enabled ? _rect : default;
        material.SetShaderParameter(_rectParam, rect);
        material.SetShaderParameter(_imageParam, rect.Z > 0 ? Variant.From(_view!.GetTexture()) : default);
    }
}
