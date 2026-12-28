using Godot;
using Kuros.UI;

namespace Kuros.Fx;

/// <summary>协助罐只在屏外显示。进度由对应攻击实例提供。</summary>
[Tool]
public partial class AssistJarIndicator : EdgeProgressIndicator
{
    [Export] public NodePath TargetAnchor { get; set; } = new("");
    [Export] public Texture2D? Icon { get; set; }
    [Export(PropertyHint.Range, "12,44,1")] public float IconSize { get; set; } = 34;
    [Export] public Color Tint { get; set; } = new("adee4d");
    private Node2D? _target;

    internal void Bind(Node2D jar)
    {
        _target = TargetAnchor.IsEmpty ? jar : jar.GetNodeOrNull<Node2D>(TargetAnchor) ?? jar;
        SetProgress(1);
    }

    internal void SetProgress(float fraction)
    {
        if (!IsInstanceValid(_target)) { Hide(); return; }
        Present(_target!, fraction, Tint);
    }

    protected override (float Fraction, Color Color) PreviewStyle() => (.65f, Tint);

    protected override void DrawSymbol()
    {
        if (Icon == null) return;
        Vector2 size = Icon.GetSize();
        float longest = Mathf.Max(size.X, size.Y);
        if (longest <= 0) return;
        size *= IconSize / longest;
        DrawTextureRect(Icon, new Rect2(-size * .5f, size), false);
    }
}
