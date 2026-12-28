using Godot;
using Kuros.Core;

namespace Kuros.Fx;

/// <summary>退场只保留无逻辑、无子碰撞体的骨架姿态和武器贴图。禁止复制整个角色视觉子树。</summary>
public partial class HologramAfterimage : CanvasGroup
{
    [Export] public Node2D Pose { get; set; } = null!;
    [Export] public Sprite2D Weapon { get; set; } = null!;

    internal void ShowPose(GameActor actor, Sprite2D? weapon, float seconds)
    {
        var group = actor.VisualGroup!;
        var source = actor.ResolveSpineSprite()!;
        var material = (ShaderMaterial)group.Material.Duplicate();
        material.SetShaderParameter("warning_pulse", 0f);
        material.SetShaderParameter("disruption", 1f);
        Material = material;
        SelfModulate = group.SelfModulate;
        FitMargin = group.FitMargin;
        ClearMargin = group.ClearMargin;
        ZIndex = actor.ZIndex + group.ZIndex;
        actor.GetParent().AddChild(this);
        GlobalTransform = group.GlobalTransform;
        Pose.GlobalTransform = source.GlobalTransform;
        Pose.Call("sync_pose", source);
        Pose.Set("normal_material", source.Get("normal_material"));
        if (weapon is { Visible: true })
        {
            Weapon.Material = weapon.Material;
            Weapon.Texture = weapon.Texture;
            Weapon.GlobalTransform = weapon.GlobalTransform;
            Weapon.Show();
        }

        var tween = CreateTween().SetParallel();
        tween.TweenProperty(material, "shader_parameter/reveal", 0f, seconds);
        tween.TweenProperty(this, "self_modulate:a", 0f, seconds);
        tween.Chain().TweenCallback(Callable.From(QueueFree));
    }
}
