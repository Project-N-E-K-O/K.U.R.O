using Godot;
using Kuros.Companions;
using Kuros.Fx;

namespace Kuros.Tests;

/// <summary>F6 对照两个正式投影。只改变本次试玩的参数，保留同一份线稿和治疗粒子。</summary>
public partial class ProjectionMotionPreview : Node2D
{
    [Export] public InkProjection Lamp { get; set; } = null!;
    [Export] public InkProjection Field { get; set; } = null!;
    [Export] public P2SkillBranch HealingBranch { get; set; } = null!;
    [Export] public Font HudFont { get; set; } = null!;
    internal Button StrokeToggle { get; private set; } = null!;
    internal Button FlickerToggle { get; private set; } = null!;

    public override void _Ready()
    {
        if (HealingBranch.OverrideHandler is P2HealingFieldHandler settings)
        {
            Field.Radius = settings.Radius;
            Field.DepthRatio = settings.EffectiveDepthRatio;
            Field.ProjectionHeight = settings.HoverHeight;
        }
        var hud = new CanvasLayer();
        AddChild(hud);
        var theme = new Theme { DefaultFont = HudFont, DefaultFontSize = 26 };
        foreach (var state in new[] { "normal", "hover", "pressed", "hover_pressed" })
        {
            var style = new StyleBoxFlat { BgColor = new Color(state switch
                { "normal" => "293040", "hover" => "38475e", "pressed" => "236355", _ => "357769" }) };
            style.SetCornerRadiusAll(10);
            theme.SetStylebox(state, "Button", style);
        }
        var background = new ColorRect { Color = new Color("101521ed") };
        hud.AddChild(background);
        background.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.BottomWide);
        background.OffsetTop = -112;
        var bar = new HBoxContainer { Theme = theme, Alignment = BoxContainer.AlignmentMode.Center };
        background.AddChild(bar);
        bar.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        bar.OffsetTop = 24;
        bar.OffsetBottom = -24;
        bar.AddThemeConstantOverride("separation", 18);
        void Caption(string title, InkProjection area, string color)
        {
            var label = new Label { Text = $"{title}    {area.StrokeFrameSeconds:0.##} 秒    {area.FlickerHz:0.#} Hz",
                Modulate = new Color(color), HorizontalAlignment = HorizontalAlignment.Center,
                SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
            bar.AddChild(label);
        }
        Button Toggle(string title)
        {
            var button = new Button { ToggleMode = true, ButtonPressed = true,
                CustomMinimumSize = new Vector2(210, 0), FocusMode = Control.FocusModeEnum.None };
            void Update(bool enabled) => button.Text = title + (enabled ? "   开" : "   关");
            Update(true);
            button.Toggled += Update;
            bar.AddChild(button);
            return button;
        }
        Caption("探灯", Lamp, "ff8593");
        StrokeToggle = Toggle("动态笔触");
        FlickerToggle = Toggle("光锥微闪");
        Caption("Yui 治疗圈", Field, "7cf3b1");
        foreach (var area in new[] { Lamp, Field })
        {
            float pixels = area.StrokeMotionPixels, intensity = area.FlickerStrength;
            StrokeToggle.Toggled += on => area.StrokeMotionPixels = on ? pixels : 0;
            FlickerToggle.Toggled += on => area.FlickerStrength = on ? intensity : 0;
        }
    }
}
