using Godot;
using Kuros.Core.Effects;
using Kuros.Fx;
using System;

/// <summary>shader_test 的地痕对照。每列使用独立的 BoomB 实例，保留正式场景的衍生时机。</summary>
public partial class InkScorchPreview : Node2D
{
    [Export] public PackedScene Explosion { get; set; } = null!;
    [Export] public PackedScene Scorch { get; set; } = null!;
    [Export] public Marker2D[] Slots { get; set; } = Array.Empty<Marker2D>();
    [Export] public Texture2D[] Brushes { get; set; } = Array.Empty<Texture2D>();

    private static readonly Color Gold = new("#ffba5c");
    private static readonly Color Paper = new("#f9efe3");
    private static readonly Color Panel = new("#281f26");
    private static readonly (Color Floor, Color Tile)[] Floors =
    {
        (new("#d7d0c1"), new("#b8b2a9")),
        (new("#837882"), new("#726873")),
        (new("#eee9e0"), new("#eee9e0"))
    };
    private int _floor;
    private int _seed;
    private bool _showOriginal;
    private Label _seedLabel = null!;
    private Button _referenceButton = null!;

    public override void _Ready()
    {
        if (Slots.Length != 2 || Brushes.Length != 2)
        {
            GD.PushError("焦痕对比需要两处爆点和两张原图。");
            return;
        }
        Caption("K.U.R.O   /   FX", -906, -497, 24, Gold);
        Caption("焦痕对比", -682, -509, 40, Paper);
        _seedLabel = Caption("", -435, -493, 24, Gold);
        ActionButton("切换地面", -152, -504, () => { _floor = (_floor + 1) % Floors.Length; QueueRedraw(); });
        _referenceButton = ActionButton("查看原图", 63, -504, () =>
        {
            _showOriginal = !_showOriginal;
            ShowPair(explode: false);
        });
        ActionButton("同步重播", 278, -504, () => TriggerAll(false));
        ActionButton("随机引爆", 493, -504, () => TriggerAll(true), true);

        for (int i = 0; i < Slots.Length; i++)
        {
            float x = Slots[i].Position.X;
            Caption(i == 0 ? "A" : "B", x - 111, 414, 40, Gold);
            string name = i == 0 ? "粗线硬边" : "干刷渐变";
            Caption(Brushes[i] == null ? $"{name} · 缺少原图" : name, x - 54, 420, 32, Paper);
        }
    }

    public void Activate()
    {
        if (_seed == 0) TriggerAll(true);
    }

    public void TriggerAll(bool reroll)
    {
        if (reroll)
        {
            int previous = _seed;
            do _seed = Random.Shared.Next(1, 1_000_000);
            while (_seed == previous);
            _showOriginal = false;
        }
        ShowPair(explode: true);
    }

    private void ShowPair(bool explode)
    {
        // 0 直通原图。查看原图期间保留上次的随机种子，方便来回切换。
        int seed = _showOriginal ? 0 : _seed;
        _referenceButton.Text = _showOriginal ? "返回随机" : "查看原图";
        _seedLabel.Text = _showOriginal ? "原图 · 无扰动" : $"种子   {seed:D6}";
        for (int i = 0; i < Slots.Length; i++)
        {
            var slot = Slots[i];
            foreach (var child in slot.GetChildren())
                if (child is InkScorch or ExplosionEffect) child.QueueFree();
            if (Brushes[i] == null) continue;

            // 只替换本次试播的配置，两侧共用同一场景、投影和随机参数。
            var entry = new EffectSpawnConfig { Scene = Scorch };
            entry.PropertyOverrides[Sprite2D.PropertyName.Texture] = Brushes[i];
            entry.PropertyOverrides[nameof(InkScorch.Seed)] = seed;
            entry.PropertyOverrides[nameof(InkScorch.Persistent)] = true;
            if (!explode)
            {
                slot.AddChild(entry.InstantiateNode()!);
                continue;
            }
            var blast = Explosion.Instantiate<ExplosionEffect>();
            blast.SpawnOnDestroyEntries = new[] { entry };
            slot.AddChild(blast);
        }
    }

    public override void _Draw()
    {
        var colors = Floors[_floor];
        DrawRect(new Rect2(-960, -540, 1920, 1080), colors.Floor);
        // 两个爆点相隔四个完整的地砖周期。
        var dx = new Vector2(120, 0);
        var dy = new Vector2(0, 120);
        for (int i = -5; i <= 5; i++)
        for (int j = -2; j <= 2; j++)
        {
            var p = new Vector2(i * 2 * dx.X, j * 2 * dy.Y);
            DrawColoredPolygon(new[] { p - dx, p - dy, p + dx, p + dy }, colors.Tile);
        }
        DrawRect(new Rect2(-960, -540, 1920, 136), Panel);
        DrawRect(new Rect2(-960, 348, 1920, 192), Panel);
        for (int i = 1; i < Slots.Length; i++)
        {
            float x = (Slots[i - 1].Position.X + Slots[i].Position.X) / 2;
            DrawLine(new(x, -404), new(x, 348), new Color("#39212633"), 2);
            DrawLine(new(x, 392), new(x, 496), new Color("#53434c"), 2);
        }
    }

    private Label Caption(string text, float x, float y, int size, Color color)
    {
        var label = new Label { Text = text, Position = new(x, y) };
        label.AddThemeFontSizeOverride("font_size", size);
        label.AddThemeColorOverride("font_color", color);
        AddChild(label);
        return label;
    }

    private Button ActionButton(string text, float x, float y, Action? pressed = null,
        bool primary = false)
    {
        var button = new Button { Text = text, Position = new(x, y), Size = new(194, 64) };
        button.AddThemeFontSizeOverride("font_size", 24);
        foreach (string state in new[] { "normal", "hover", "pressed", "hover_pressed" })
        {
            var bg = primary ? Gold : new Color("#493e41");
            var box = new StyleBoxFlat { BgColor = state == "normal" ? bg : bg.Lightened(.12f) };
            box.SetCornerRadiusAll(9);
            button.AddThemeStyleboxOverride(state, box);
            string key = state == "normal" ? "font_color" : $"font_{state}_color";
            button.AddThemeColorOverride(key, primary ? Panel : Paper);
        }
        if (pressed != null) button.Pressed += pressed;
        AddChild(button);
        return button;
    }
}
