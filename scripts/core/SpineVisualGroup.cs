using Godot;

namespace Kuros.Core;

/// <summary>合成角色的可见部分。只负责描边，朝向、骨骼与动画仍由主 Spine 控制。</summary>
[Tool, GlobalClass]
public partial class SpineVisualGroup : CanvasGroup
{
    public enum Samples { Low = 4, Medium = 8, High = 12, Ultra = 16 }

    // SpineSprite 在 C# 中没有专用绑定。只接受本组内显式指定的骨架。
    [Export] public Node2D? SpineSprite { get; set; }
    [Export] public bool OutlineEnabled { get; set; } = true;
    [Export] public Color OutlineColor { get; set; } = new(0.02f, 0.02f, 0.02f);
    [Export(PropertyHint.Range, "0,64,0.25,or_greater")] public float OutlineWidth { get; set; } = 20f;
    /// <summary>开启时宽度按组内局部单位计算，关闭时按渲染目标像素计算。</summary>
    [Export] public bool ScaleWithZoom { get; set; } = true;
    [Export(PropertyHint.Range, "0,1,0.01")] public float OutlineOpacity { get; set; } = 0.85f;
    [Export] public Samples OutlineQuality { get; set; } = Samples.High;

    private ShaderMaterial _outline = null!;
    private Vector4 _lastBasis;
    private float _lastWidth = -1;
    private Color _lastColor;
    private Samples _lastQuality;

    public Node2D? ResolveSpineSprite() =>
        IsInstanceValid(SpineSprite) && IsAncestorOf(SpineSprite) && SpineSprite.IsClass("SpineSprite")
            ? SpineSprite : null;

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

    public override void _Process(double delta) => UpdateOutline();

    private void UpdateOutline()
    {
        Color color = OutlineColor;
        color.A *= Mathf.Clamp(OutlineOpacity, 0f, 1f);
        float width = OutlineEnabled && color.A > 0 ? Mathf.Max(0, OutlineWidth) : 0;
        // 旧副本的偏移在主精灵的父坐标系中。保留非均匀缩放和旋转，忽略平移及精灵翻转。
        Transform2D transform = ScaleWithZoom && width > 0
            ? GetViewport().GetFinalTransform() * GetGlobalTransformWithCanvas()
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
