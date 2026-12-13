using System;
using System.Collections.Generic;
using Godot;
using Kuros.Fx;
using Kuros.Items;

/// <summary>独立尺寸对照预览；直接运行对应场景，空格重播。</summary>
public partial class DestroySmokePreview : Node2D
{
    private readonly List<Sprite2D> _subjects = new();
    private readonly Dictionary<Sprite2D, ThrowableTier> _tiers = new();
    private PackedScene _effect = null!;
    private double _elapsed;
    private bool _emitted;
    private bool _sparksOnly;

    public override void _EnterTree()
    {
        // 仅这个独立工具进程不扫描/预热整套敌人，不改动正式预热配置。
        var root = GetTree().Root;
        if (root.GetNodeOrNull<EnemyStageWarmer>("EnemyStageWarmer") is { } enemies)
            enemies.EnemySceneDirs = new Godot.Collections.Array<string>();
        if (root.GetNodeOrNull<ParticleEffectWarmer>("ParticleEffectWarmer") is { } particles)
            particles.ScenesToWarm = new Godot.Collections.Array<PackedScene>();
        if (root.GetNodeOrNull<CanvasLayer>("CrtOverlay") is { } crt) crt.Visible = false;
    }

    public override async void _Ready()
    {
        _sparksOnly = Array.Exists(OS.GetCmdlineUserArgs(), arg => arg == "--sparks-only");
        var background = new ColorRect { Color = new Color(.25f, .28f, .3f), Size = new Vector2(1280, 720), ZIndex = -10 };
        AddChild(background);
        _effect = GD.Load<PackedScene>("res://shaders/destroy_somke.tscn");
        AddSubject(GD.Load<ItemDefinition>("res://resources/items/Furniture_B_GarbageCanA.tres").Icon!, new Vector2(180, 535), 130, "Small: 3 debris / 3 smoke", ThrowableTier.Small);
        AddSubject(GD.Load<Texture2D>("res://assets/furnitures/hotel_scene3/TableSquareA.png"), new Vector2(490, 535), 260, "Medium: 5 debris / 4 smoke", ThrowableTier.Medium);
        AddSubject(GD.Load<Texture2D>("res://assets/furnitures/hotel_scene2/PlantPartitionA_breakable.png"), new Vector2(960, 535), 570, "Large: 7 debris / 5 smoke", ThrowableTier.Large);
        var warm = _effect.Instantiate<DestroySmokeEffect>();
        warm.Modulate = new Color(1, 1, 1, 0);
        AddChild(warm);
        if (!Array.Exists(OS.GetCmdlineUserArgs(), arg => arg == "--capture")) return;
        // Capture after the three source objects have been removed, at several
        // distinct times so particle appearance and timing can be inspected.
        await ToSignal(GetTree().CreateTimer(.60), SceneTreeTimer.SignalName.Timeout);
        for (int i = 0; i < 8; i++)
        {
            await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
            var image = GetViewport().GetTexture().GetImage();
            image.SavePng($"res://.godot/destroy-smoke-check/{(_sparksOnly ? "sparks" : "preview")}_{i}.png");
            await ToSignal(GetTree().CreateTimer(.15), SceneTreeTimer.SignalName.Timeout);
        }
        GD.Print("[DestroySmokePreview] captured 8 render frames");
        GetTree().Quit();
    }

    private void AddSubject(Texture2D texture, Vector2 feet, float width, string title, ThrowableTier tier)
    {
        var source = new Sprite2D { Texture = texture, Position = feet, Offset = new Vector2(0, -texture.GetHeight() * .5f), Scale = Vector2.One * (width / texture.GetWidth()), ZIndex = 2 };
        AddChild(source); _subjects.Add(source); _tiers[source] = tier;
        AddChild(new Label { Text = _sparksOnly ? $"{tier}: {(int)tier * 2 + 1} sparks" : title,
            Position = new Vector2(feet.X - 95, 580), ZIndex = 5 });
    }

    public override void _Process(double delta)
    {
        _elapsed += delta;
        if (_elapsed >= .55 && !_emitted)
        {
            _emitted = true;
            foreach (var source in _subjects)
            {
                var effect = _effect.Instantiate<DestroySmokeEffect>();
                if (_sparksOnly)
                {
                    effect.ShowDebris = false; effect.ShowLargeSmoke = false; effect.ShowImpactFlash = false;
                }
                DestructionVisuals.Configure(effect, source, source, _tiers[source]);
                DestructionVisuals.PlaceAndAdd(effect, this, source.GlobalPosition);
                source.Hide();
            }
        }
        if (_elapsed < 2) return;
        _elapsed = 0; _emitted = false;
        foreach (var source in _subjects) source.Show();
    }

    public override void _UnhandledKeyInput(InputEvent @event)
    {
        if (@event is InputEventKey { Pressed: true, Echo: false, Keycode: Key.Space })
        {
            _elapsed = .54; _emitted = false;
        }
    }
}
