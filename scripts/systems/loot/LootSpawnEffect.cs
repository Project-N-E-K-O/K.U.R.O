using Godot;
using Kuros.Items.World;

namespace Kuros.Systems.Loot;

/// <summary>出生点的独立视觉特效；生命周期不依赖已死亡的来源或已拾取的掉落物。</summary>
[Tool, GlobalClass]
public partial class LootSpawnEffect : Resource
{
    [Export] public PackedScene? Scene { get; set; }
    [Export] public Vector2 PositionOffset { get; set; }
    [Export] public Vector2 Scale { get; set; } = Vector2.One;
    /// <summary>防止没有自销毁脚本的视觉特效残留；0 由场景自身负责结束。</summary>
    [Export(PropertyHint.Range, "0,30,0.1")] public float Lifetime { get; set; } = 2;

    internal void Spawn(Node parent, Vector2 origin)
    {
        if (Scene == null) return;
        var instance = Scene.Instantiate();
        if (instance is not Node2D effect) { instance.Free(); GD.PushWarning("[LootSpawnEffect] 出生特效根节点须为 Node2D。"); return; }
        effect.Position = !effect.TopLevel && parent is CanvasItem canvas
            ? canvas.GetGlobalTransform().AffineInverse() * (origin + PositionOffset) : origin + PositionOffset;
        effect.Scale *= Scale;
        effect.AddToGroup(WorldItemSpawner.StageWorldItemsGroup);
        if (Lifetime > 0)
        {
            var lifetime = new Timer { Name = "LootEffectLifetime", WaitTime = Mathf.Max(0.01f, Lifetime), OneShot = true, Autostart = true };
            lifetime.Timeout += effect.QueueFree;
            effect.AddChild(lifetime);
        }
        parent.AddChild(effect);
    }
}
