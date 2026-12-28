using Godot;
using Kuros.Core;
using Kuros.Items.World;

namespace Kuros.Items;

/// <summary>与常规物品按距离竞争拾取。由目标复核归属和交互权限。</summary>
internal interface IFallbackPickup
{
    const string Group = "fallback_pickups";
    Node2D? PickupTarget(GameActor player);
    bool TryPickup(GameActor player);
    void HighlightPickup(bool active);
}

/// <summary>临时家具栈对应的原实例。不可写入存档、复制或提取为普通物品。</summary>
internal interface IBoundFurniture
{
    bool TryPlace(GameActor player, Vector2 point);
    bool TryLaunch(GameActor player, RigidBodyWorldItemEntity entity, Vector2 impulse);
    ThrowableModifiers FilterModifiers(ThrowableModifiers modifiers);
}
