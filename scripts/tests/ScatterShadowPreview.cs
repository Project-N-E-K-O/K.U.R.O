using Godot;
using Kuros.Fx;
using System;

namespace Kuros.Tests;

/// <summary>独立的干刷地面试样。仅操作预览实例的材质，不触发正式爆炸。</summary>
public partial class ScatterShadowPreview : Node2D
{
    [Export] public InkScorch LeftMark { get; set; } = null!;
    [Export] public InkScorch RightMark { get; set; } = null!;
    [Export(PropertyHint.Range, "0,999999,1")] public int InitialSeed { get; set; }
    [Export(PropertyHint.Range, "0,75,1")] public float DarkTilt { get; set; }
    [Export(PropertyHint.Range, "0,75,1")] public float LightTilt { get; set; }

    private static readonly Color Panel = new("#251f24");
    private static readonly Color Gold = new("#ffbd69");
    private static readonly Color Paper = new("#fff1dc");
    private Label _seedLabel = null!;

    private enum View { Light, Dark, Both }
    private View _view;

    public override void _Ready()
    {
        if (LeftMark?.Material is not ShaderMaterial left || RightMark?.Material is not ShaderMaterial right)
        {
            GD.PushError("干刷阴影预览需要深浅两组试样及其材质。");
            return;
        }
        Caption("K.U.R.O   /   FX", -906, -497, 22, Gold);
        Caption("爆炸阴影", -706, -509, 38, Paper);
        _seedLabel = Caption("", -514, -493, 23, Gold);
        SetSeed(InitialSeed);
        var compare = ButtonAt("按住看地面", 34);
        compare.ButtonDown += () => LeftMark.Visible = RightMark.Visible = false;
        compare.ButtonUp += () => LeftMark.Visible = RightMark.Visible = true;
        var reset = ButtonAt("还原参数", 252);
        ButtonAt("更换种子", 470, true).Pressed += () =>
        {
            int next;
            do next = Random.Shared.Next(1_000_000);
            while (next == LeftMark.Seed);
            SetSeed(next);
        };

        Caption("01", -906, 362, 23, Gold);
        var leftTitle = Caption("", -848, 359, 26, Paper);
        Caption("02", 54, 362, 23, Gold);
        var rightTitle = Caption("", 112, 359, 26, Paper);
        var original = ButtonAt("按住看原线", 710);
        original.Position = new(710, 352);
        original.Size = new(194, 48);
        original.ButtonDown += () => ShowLines(true);
        original.ButtonUp += () => ShowLines(false);
        VisibilityChanged += () =>
        {
            LeftMark.Visible = RightMark.Visible = true;
            ShowLines(false);
        };
        var group = new ButtonGroup();
        string[] views = { "浅色对比", "暗色对比", "双底预览" };
        for (int i = 0; i < views.Length; i++)
        {
            var view = (View)i;
            var button = ButtonAt(views[i], -316 + i * 114);
            button.Size = new(106, 64);
            button.AddThemeFontSizeOverride("font_size", 21);
            button.ToggleMode = true;
            button.ButtonGroup = group;
            foreach (var state in new[] { "pressed", "hover_pressed" })
            {
                button.AddThemeStyleboxOverride(state, Rounded(Paper));
                button.AddThemeColorOverride($"font_{state}_color", Panel);
            }
            button.Toggled += on =>
            {
                if (!on) return;
                _view = view;
                left.SetShaderParameter("ground_tilt", view == View.Light ? LightTilt : DarkTilt);
                right.SetShaderParameter("ground_tilt", view == View.Dark ? DarkTilt : LightTilt);
                leftTitle.Text = view == View.Both ? "暗色 · 干刷收尾" : "原黑线";
                rightTitle.Text = view == View.Both ? "浅色 · 干刷收尾" : "干刷收尾";
                ShowLines(false);
                QueueRedraw();
            };
            if (i == 0) button.ButtonPressed = true;
        }
        void ShowLines(bool held)
        {
            left.SetShaderParameter("original_line", held || _view != View.Both);
            right.SetShaderParameter("original_line", held);
        }

        Slider("浓度", "opacity", -906, 0, 1);
        Slider("焦心半径", "core_radius", -600, 0, .45);
        Slider("放射强度", "ray_strength", -294, 0, 1);
        Slider("放射宽度", "ray_width", 12, .4, 2);
        Slider("收笔长度", "tip_length", 318, 0, 1, true);
        Slider("干刷强度", "dry_tip", 624, 0, 1, true);

        void Slider(string title, StringName parameter, int x, double min, double max, bool percent = false)
        {
            Caption(title, x, 419, 22, Paper);
            var value = Caption("", x + 202, 419, 22, Gold);
            double initial = left.GetShaderParameter(parameter).AsDouble();
            var slider = new HSlider
            {
                Position = new Vector2(x, 468), Size = new Vector2(270, 38),
                MinValue = min, MaxValue = max, Step = .005, Value = initial
            };
            slider.AddThemeStyleboxOverride("slider", Rounded(new Color("#55474e"), 8));
            slider.AddThemeStyleboxOverride("grabber_area", Rounded(Gold, 8));
            slider.AddThemeStyleboxOverride("grabber_area_highlight", Rounded(Gold.Lightened(.2f), 8));
            AddChild(slider);
            value.Text = initial.ToString(percent ? "0%" : "0.000");
            slider.ValueChanged += v =>
            {
                value.Text = v.ToString(percent ? "0%" : "0.000");
                left.SetShaderParameter(parameter, (float)v);
                right.SetShaderParameter(parameter, (float)v);
            };
            reset.Pressed += () => slider.Value = initial;
        }
    }

    private void SetSeed(int seed)
    {
        LeftMark.Seed = RightMark.Seed = seed;
        ((ShaderMaterial)LeftMark.Material).SetShaderParameter("seed", seed);
        ((ShaderMaterial)RightMark.Material).SetShaderParameter("seed", seed);
        _seedLabel.Text = $"种子   {seed:D6}";
    }

    public override void _Draw()
    {
        DrawRect(new Rect2(-960, -540, 1920, 1080), Panel);
        for (int i = 0; i < 2; i++)
        {
            var area = new Rect2(-960 + i * 960, -404, 960, 752);
            if (_view == View.Dark || (_view == View.Both && i == 0))
                Tiles(area, new(136, -37), new(95, 87), new("#151519"), new("#262b34"));
            else
                Tiles(area, new(136, -136), new(136, 136), new("#d7d0c1"), new("#b8b2a9"));
        }
        DrawLine(new(0, -404), new(0, 348), Panel, 3);
        DrawLine(new(-906, 406), new(906, 406), new Color("#51414a"), 2);
    }

    private void Tiles(Rect2 area, Vector2 x, Vector2 y, Color floor, Color tile)
    {
        DrawRect(area, floor);
        var clip = new[] { area.Position, new Vector2(area.End.X, area.Position.Y),
            area.End, new Vector2(area.Position.X, area.End.Y) };
        for (int i = -7; i <= 7; i++)
        for (int j = -7; j <= 7; j++)
        {
            if ((i + j) % 2 != 0) continue;
            var p = area.GetCenter() + (i - .5f) * x + (j - .5f) * y;
            foreach (var part in Geometry2D.IntersectPolygons(new[] { p, p + x, p + x + y, p + y }, clip))
                if (part.Length >= 3) DrawColoredPolygon(part, tile);
        }
    }

    private Label Caption(string text, int x, int y, int size, Color tint)
    {
        var label = new Label { Text = text, Position = new(x, y) };
        label.AddThemeFontSizeOverride("font_size", size);
        label.AddThemeColorOverride("font_color", tint);
        AddChild(label);
        return label;
    }

    private static StyleBoxFlat Rounded(Color color, int thickness = 0)
    {
        var style = new StyleBoxFlat { BgColor = color, ContentMarginTop = thickness };
        style.SetCornerRadiusAll(9);
        return style;
    }

    private Button ButtonAt(string text, int x, bool primary = false)
    {
        var button = new Button { Text = text, Position = new(x, -504), Size = new(194, 64) };
        button.AddThemeFontSizeOverride("font_size", 24);
        foreach (string state in new[] { "normal", "hover", "pressed", "hover_pressed" })
        {
            var bg = primary ? Gold : new Color("#493e41");
            button.AddThemeStyleboxOverride(state, Rounded(state == "normal" ? bg : bg.Lightened(.12f)));
            button.AddThemeColorOverride(state == "normal" ? "font_color" : $"font_{state}_color", primary ? Panel : Paper);
        }
        AddChild(button);
        return button;
    }
}
