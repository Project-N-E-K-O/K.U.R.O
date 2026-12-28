using System;
using Godot;

namespace Kuros.Environments;

/// <summary>每个实例入场时独立选择一次装饰和挂点，不消耗地图生成器的随机序列。</summary>
[GlobalClass]
public partial class RandomMarkerDecoration : Node2D
{
    [Export] public Marker2D[] Slots { get; set; } = Array.Empty<Marker2D>();
    [Export] public Sprite2D[] Variants { get; set; } = Array.Empty<Sprite2D>();
    [Export(PropertyHint.Range, "0,1,0.01")] public float SpawnChance { get; set; } = 1f;

    public override void _Ready()
    {
        var variants = Array.FindAll(Variants, GodotObject.IsInstanceValid);
        foreach (var variant in variants)
            variant.Hide();

        var slots = Array.FindAll(Slots, GodotObject.IsInstanceValid);
        if (slots.Length == 0 || variants.Length == 0 || Random.Shared.NextSingle() >= SpawnChance)
            return;

        var sprite = variants[Random.Shared.Next(variants.Length)];
        var slot = slots[Random.Shared.Next(slots.Length)];
        // 挂点决定位置和朝向，同时保留素材自身的缩放、旋转和贴图偏移。
        var artwork = sprite.Transform;
        artwork.Origin = Vector2.Zero;
        sprite.GlobalTransform = slot.GlobalTransform * artwork;
        sprite.Show();
    }
}
