using Godot;

namespace Kuros.Core;

/// <summary>合成角色的可见部分，更新普通描边或投影材质。朝向、骨骼与动画仍由主 Spine 控制。</summary>
[Tool, GlobalClass]
public partial class SpineVisualGroup : CanvasGroup
{
    public enum Samples { Low = 4, Medium = 8, High = 12, Ultra = 16 }

    // SpineSprite 在 C# 中没有专用绑定。独立描边时，主骨架由同一角色在本组外绘制。
    [Export] public Node2D? SpineSprite { get; set; }
    /// <summary>可选的组内轮廓骨架。指定后本组只输出描边，事件和挂点仍属于主骨架。</summary>
    [Export] public Node2D? OutlineSource { get; set; }
    [Export] public bool OutlineEnabled { get; set; } = true;
    [Export] public Color OutlineColor { get; set; } = new(0.02f, 0.02f, 0.02f);
    [Export(PropertyHint.Range, "0,64,0.25,or_greater")] public float OutlineWidth { get; set; } = 20f;
    /// <summary>开启时宽度按组内局部单位计算，关闭时按渲染目标像素计算。</summary>
    [Export] public bool ScaleWithZoom { get; set; } = true;
    [Export(PropertyHint.Range, "0,1,0.01")] public float OutlineOpacity { get; set; } = 1.0f;
    /// <summary>忽略低于此透明度的描边采样，避免半透明投影产生黑边。0 保留原始采样。</summary>
    [Export(PropertyHint.Range, "0,0.99,0.01")] public float OutlineAlphaThreshold { get; set; }
    [Export] public Samples OutlineQuality { get; set; } = Samples.High;

    private ShaderMaterial _outline = null!;
    private Vector4 _lastBasis;
    private float _lastWidth = -1;
    private float _lastThreshold;
    private bool _lastOutlineOnly;
    private Color _lastColor;
    private Samples _lastQuality;

    // 主骨架可以位于组外，由 GameActor 校验归属。缺少描边来源不能中断主骨架。
    public Node2D? ResolveSpineSprite() =>
        IsInstanceValid(SpineSprite) && SpineSprite.IsClass("SpineSprite") ? SpineSprite : null;

    private bool DrawOutlineOnly => IsInstanceValid(SpineSprite)
        ? !IsAncestorOf(SpineSprite) : OutlineSource != null;

    public Node2D? ResolveOutlineSource() =>
        IsInstanceValid(OutlineSource) && DrawOutlineOnly
            && IsAncestorOf(OutlineSource) && OutlineSource.IsClass("SpineSprite")
            ? OutlineSource : null;

    public override void _EnterTree()
    {
        // 只共享 Shader。每个实例独占参数，避免同屏敌人和编辑器预览互相覆盖。
        _outline ??= new ShaderMaterial
        {
            Shader = GD.Load<Shader>("res://shaders/materials/group_outline.gdshader"),
            ResourceLocalToScene = true
        };
        Material = _outline;
        UpdateOutline();
    }

    internal Kuros.Fx.HologramVisualEffect? Hologram { get; set; }

    public override void _Process(double delta)
    {
        if (Hologram != null) Hologram.Tick(delta);
        else UpdateOutline();
    }

    private void UpdateOutline()
    {
        bool outlineOnly = DrawOutlineOnly;
        if (outlineOnly != _lastOutlineOnly)
        {
            _outline.SetShaderParameter("outline_only", outlineOnly);
            _lastOutlineOnly = outlineOnly;
        }
        Color color = OutlineColor;
        color.A *= Mathf.Clamp(OutlineOpacity, 0f, 1f);
        float width = OutlineEnabled && color.A > 0 ? Mathf.Max(0, OutlineWidth) : 0;
        if (outlineOnly && ResolveOutlineSource() == null) width = 0;
        // 旧副本的偏移在主精灵的父坐标系中。保留非均匀缩放和旋转，忽略平移及精灵翻转。
        Transform2D transform = ScaleWithZoom && width > 0
            ? Kuros.Managers.GameSettingsManager.GetRenderTransform(GetViewport()) * GetGlobalTransformWithCanvas()
            : Transform2D.Identity;
        var basis = new Vector4(transform.X.X, transform.X.Y, transform.Y.X, transform.Y.Y);
        if (width != _lastWidth || !basis.IsEqualApprox(_lastBasis))
        {
            _outline.SetShaderParameter("outline_size", width);
            _outline.SetShaderParameter("outline_basis", basis);
            float radiusX = new Vector2(transform.X.X, transform.Y.X).Length();
            float radiusY = new Vector2(transform.X.Y, transform.Y.Y).Length();
            // 留出双线性采样边缘，同时清空采样范围，避免读到相邻组的残留。
            FitMargin = ClearMargin = Mathf.Ceil(width * Mathf.Max(radiusX, radiusY)) + 2;
            _lastWidth = width;
            _lastBasis = basis;
        }
        float threshold = Mathf.Clamp(OutlineAlphaThreshold, 0f, 0.99f);
        if (threshold != _lastThreshold)
        {
            _outline.SetShaderParameter("outline_alpha_threshold", threshold);
            _lastThreshold = threshold;
        }
        if (color != _lastColor)
        {
            _outline.SetShaderParameter("outline_color", color);
            _lastColor = color;
        }
        if (OutlineQuality != _lastQuality)
        {
            _outline.SetShaderParameter("outline_samples", (int)OutlineQuality);
            _lastQuality = OutlineQuality;
        }
    }
}
