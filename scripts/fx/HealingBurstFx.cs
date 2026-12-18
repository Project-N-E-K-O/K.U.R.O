using Godot;
using Kuros.Core;

namespace Kuros.Fx;

/// <summary>统一生成 HealingBurst 视觉：挂在目标下、以视觉锚点定位并抵消目标缩放/旋转。</summary>
public static class HealingBurstFx
{
    private const string DefaultPath = "res://resources/effects/HealingBurst.tscn";
    private static PackedScene? _default;

    public static Node2D? Spawn(GameActor? target, PackedScene? scene = null)
    {
        if (target == null || !GodotObject.IsInstanceValid(target) || !target.IsInsideTree()) return null;
        scene ??= _default ??= GD.Load<PackedScene>(DefaultPath);
        if (scene?.CanInstantiate() != true) return null;

        var node = scene.Instantiate();
        if (node is not Node2D visual)
        {
            node?.QueueFree();
            return null;
        }

        target.AddChild(visual);
        // 与 SamplePlayer.ShowHealingFeedback 同语义：跟随目标，并抵消目标自身的缩放/旋转。
        visual.GlobalTransform = new Transform2D(0, target.GetVisualAnchorWorld());
        return visual;
    }
}
