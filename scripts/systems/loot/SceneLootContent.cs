using Godot;
using Kuros.Utils;

namespace Kuros.Systems.Loot;

/// <summary>独立世界场景掉落。场景根节点须为 Node2D，交互、领取和生命周期由该场景自身负责。</summary>
[GlobalClass]
public partial class SceneLootContent : LootDropContent
{
    /// <summary>每份内容生成的场景；不要求继承 WorldItem，也不自动套用背包物品或刚体冲量。</summary>
    [Export] public PackedScene? Scene { get; set; }

    public override bool IsValid => Scene != null;

    public override bool Spawn(LootSpawnContext context)
    {
        if (!IsValid) return false;
        var instance = Scene!.Instantiate();
        if (instance is not Node2D node || !ConfigureInstance(node))
        {
            GameLogger.Warn(nameof(SceneLootContent), $"掉落场景 {Scene.ResourcePath} 的根节点或内容类型不符合要求，未生成。 ");
            instance.Free();
            return false;
        }
        context.AddToWorld(node);
        return true;
    }

    /// <summary>入树前设置具体场景参数；新类型可覆写此方法。</summary>
    protected virtual bool ConfigureInstance(Node2D node) => true;
}
