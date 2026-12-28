using System.Collections.Generic;
using Godot;

namespace Kuros.Fx;

/// <summary>同一视口的物件共用索引图。只复制可见精灵的绘制参数，不复制游戏节点或物理状态。</summary>
internal sealed class ProjectedReceiverMap
{
    // 只在独立的 World2D 中使用，不占用主场景的可见层。
    private const uint SolidLayer = 1, FadingLayer = 2;
    private readonly record struct Entry(Node2D Order, Node Sprite, Transform2D Pose, Rect2 Rect, Vector2 A, Vector2 B);
    private readonly List<Entry> _visible = new();
    private readonly List<Sprite2D> _copies = new();
    private readonly Vector4[] _feet = new Vector4[64]; // 与 foreground_silhouette.gdshaderinc 一致
    private readonly Vector2[] _receiverParams = new Vector2[64]; // 软边补偿与当前遮挡率
    private SubViewport? _view, _fadeView;
    private Transform2D _screen;
    private Rect2 _bounds;
    private int _count;
    public bool HasReceivers => _count > 0;

    public void Clear()
    {
        ClearFadeView();
        if (GodotObject.IsInstanceValid(_view)) _view!.QueueFree();
        _view = null;
        _copies.Clear();
        _visible.Clear();
        _count = 0;
    }

    private void ClearFadeView()
    {
        if (GodotObject.IsInstanceValid(_fadeView)) _fadeView!.QueueFree();
        _fadeView = null;
    }

    public void Begin(Node2D owner)
    {
        System.Array.Clear(_receiverParams);
        var final = Kuros.Managers.GameSettingsManager.GetRenderTransform(owner.GetViewport());
        _screen = final * owner.GetCanvasTransform();
        _bounds = final * owner.GetViewportRect();
        _visible.Clear();
    }

    public void Add(Sprite2D sprite, Vector2 groundA, Vector2 groundB)
    {
        if (sprite.Texture == null || !sprite.IsVisibleInTree() || sprite.IsQueuedForDeletion()
            || Mathf.IsZeroApprox(sprite.GlobalTransform.Determinant())
            || !(_screen * sprite.GlobalTransform * sprite.GetRect()).Intersects(_bounds)) return;
        _visible.Add(new Entry(sprite, sprite, sprite.GlobalTransform, sprite.GetRect(), groundA, groundB));
    }

    // 有的原生 Sprite2D 挂了继承 Node 的脚本，C# 包装对象不一定能转型为 Sprite2D。
    public void AddStrip(Node sprite, Node2D order)
    {
        if (!sprite.Call(CanvasItem.MethodName.IsVisibleInTree).AsBool()) return;
        var pose = sprite.Get(Node2D.PropertyName.GlobalTransform).AsTransform2D();
        var rect = sprite.Call(Sprite2D.MethodName.GetRect).AsRect2();
        if (Mathf.IsZeroApprox(pose.Determinant()) || !(_screen * pose * rect).Intersects(_bounds)) return;
        _visible.Add(new Entry(order, sprite, pose, rect, pose * new Vector2(rect.Position.X, 0),
            pose * new Vector2(rect.End.X, 0)));
    }

    private SubViewport CreateView(Node2D owner, World2D world, uint layer)
    {
        var view = new SubViewport
        {
            Disable3D = true, TransparentBg = true, GuiDisableInput = true,
            World2D = world, CanvasCullMask = layer, RenderTargetUpdateMode = SubViewport.UpdateMode.Disabled
        };
        owner.AddChild(view, @internal: Node.InternalMode.Back);
        return view;
    }

    private void Render(SubViewport view)
    {
        var size = (Vector2I)_bounds.Size.Ceil();
        if (view.Size != size) view.Size = size;
        view.CanvasTransform = _screen;
        view.RenderTargetUpdateMode = SubViewport.UpdateMode.Once;
    }

    public void Submit(Node2D owner, Node2D? player, Node2D? partner, float softness)
    {
        if (_visible.Count == 0) { Clear(); return; }
        _view ??= CreateView(owner, new World2D(), SolidLayer);
        bool hasFade = false;
        _visible.Sort((a, b) => a.Order == b.Order ? 0 :
            ForegroundSilhouette.InFrontOf(a.Order, b.Order) ? 1 : -1);
        int count = Mathf.Min(_feet.Length, _visible.Count);
        var local = owner.GlobalTransform.AffineInverse();
        for (int i = 0; i < count; i++)
        {
            var entry = _visible[_visible.Count - count + i];
            var sprite = entry.Order;
            if (i == _copies.Count)
            {
                var stamp = new Sprite2D { Material = new ShaderMaterial
                    { Shader = GD.Load<Shader>("res://shaders/materials/foreground_cutout.gdshader") } };
                _view.AddChild(stamp);
                _copies.Add(stamp);
            }
            var output = _copies[i];
            float opacity = CopySprite(entry.Sprite, output);
            bool fading = opacity is > 0 and < 1;
            output.VisibilityLayer = fading ? FadingLayer : SolidLayer;
            hasFade |= fading;
            output.Transform = entry.Pose;
            var a = local * entry.A;
            var b = local * entry.B;
            _feet[i] = new Vector4(a.X, a.Y, b.X, b.Y);
            int order = (player != null && ForegroundSilhouette.InFrontOf(sprite, player) ? 1 : 0)
                + (partner != null && ForegroundSilhouette.InFrontOf(sprite, partner) ? 2 : 0);
            var material = (ShaderMaterial)output.Material;
            material.SetShaderParameter("index_order", new Vector2(i / 255f, order / 3f));
            material.SetShaderParameter("span", GroundSpan(entry, out float compression));
            _receiverParams[i] = new Vector2(1 + Mathf.Max(0, softness) * (compression - 1), opacity);
        }
        for (int i = count; i < _count; ++i)
        {
            _copies[i].Hide();
            _copies[i].Texture = null;
        }
        _count = count;
        Render(_view);
        // 淡出的绿篱不能覆盖背后实物的索引。两层共用同一批绘制节点。
        if (hasFade)
        {
            _fadeView ??= CreateView(owner, _view.World2D, FadingLayer);
            Render(_fadeView);
        }
        else if (_fadeView != null) ClearFadeView();
    }

    // 横排沿物件宽度分配落点。纵排两端各有一根直立的柱子，过渡只发生在中间的连接段。
    private static Vector4 GroundSpan(Entry entry, out float compression)
    {
        compression = 1;
        if (entry.A.IsEqualApprox(entry.B)) return default;
        var inverse = entry.Pose.AffineInverse();
        var start = inverse * entry.A;
        var end = inverse * entry.B;
        if (Mathf.Abs(end.X - start.X) >= Mathf.Abs(end.Y - start.Y))
            return new Vector4(start.X, 0, 1 / (end.X - start.X), 0);
        float back = Mathf.Min(start.Y, end.Y);
        float distance = Mathf.Abs(end.Y - start.Y);
        float gap = Mathf.Max(distance - (back - entry.Rect.Position.Y), 1);
        // 支点不移动，只把投影压缩比交给着色器，供两层光照共用。
        compression = Mathf.Max(1, distance / gap);
        return start.Y < end.Y ? new Vector4(0, back, 0, 1 / gap)
            : new Vector4(0, back + gap, 0, -1 / gap);
    }

    private static readonly StringName[] SpriteProperties =
    [
        Sprite2D.PropertyName.Texture, Sprite2D.PropertyName.Centered, Sprite2D.PropertyName.Offset,
        Sprite2D.PropertyName.FlipH, Sprite2D.PropertyName.FlipV, Sprite2D.PropertyName.RegionEnabled,
        Sprite2D.PropertyName.RegionRect, Sprite2D.PropertyName.Hframes, Sprite2D.PropertyName.Vframes,
        Sprite2D.PropertyName.Frame
    ];

    private static float CopySprite(Node sprite, Sprite2D copy)
    {
        foreach (var property in SpriteProperties) copy.Set(property, sprite.Get(property));
        // 代理精灵没有原来的父链。SelfModulate 只作用于本体，Modulate 会向下传递。
        float alpha = sprite.Get(CanvasItem.PropertyName.SelfModulate).AsColor().A;
        for (Node? node = sprite; node != null && node.IsClass("CanvasItem"); node = node.GetParent())
        {
            alpha *= node.Get(CanvasItem.PropertyName.Modulate).AsColor().A;
            if (node.Get(CanvasItem.PropertyName.TopLevel).AsBool()) break;
        }
        // 索引图保持不透明，避免半透明视口的预乘处理改变索引和落点。
        copy.Visible = alpha > 0;
        return Mathf.Clamp(alpha, 0, 1);
    }

    public void Bind(ShaderMaterial material, bool enabled = true)
    {
        bool active = enabled && HasReceivers;
        bool fading = active && _fadeView != null;
        material.SetShaderParameter("has_receivers", active);
        material.SetShaderParameter("receiver_map", active ? Variant.From(_view!.GetTexture()) : default);
        material.SetShaderParameter("has_fading_receivers", fading);
        material.SetShaderParameter("fade_map", fading ? Variant.From(_fadeView!.GetTexture()) : default);
        if (active)
        {
            material.SetShaderParameter("receiver_feet", _feet);
            material.SetShaderParameter("receiver_params", _receiverParams);
        }
    }
}
