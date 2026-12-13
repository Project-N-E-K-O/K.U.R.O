using System;
using Godot;
using Kuros.Core;
using Kuros.Core.Effects;
using Kuros.Core.Events;
using Kuros.Fx;
using Kuros.Items.Effects;

namespace Kuros.Environments;

//可复用的墙体受损对象；外层墙面场景负责 WallAnchor 和原尺寸美术。
public partial class DestructibleWall : DestructibleStageController
{
    [Signal] public delegate void PassageOpenedEventHandler();
    public bool IsOpen { get; private set; }

    [ExportGroup("Destroy Effects")]
    //由 destroy 方法轨道统一触发全部条目；使用 EffectScene、PropertyOverrides，不按物品 Trigger 或蓄力帧筛选。
    [Export] public Godot.Collections.Array<ItemEffectEntry> DestroyEffects { get; set; } = new();
    //相对本节点的特效生成点，默认跟随碰撞占地中心。可改为自定义 Marker2D。
    [Export] public NodePath DestroyEffectSpawnPoint { get; set; } = new("HitArea/CollisionShape2D");
    [Export] public Vector2 DestroyEffectOffset { get; set; }

    private GameActor? _destroyAttacker;
    private bool _destroyEffectsPlayed;
    internal Func<bool>? TryClaimDestroyEffects { get; set; }

    public override bool TakeDamage(int damage, Vector2? attackOrigin = null, GameActor? attacker = null,
        DamageSource damageSource = DamageSource.DirectAttack, bool bypassMergeWindow = false)
    {
        var previous = _destroyAttacker;
        _destroyAttacker = attacker;
        bool accepted = base.TakeDamage(damage, attackOrigin, attacker, damageSource, bypassMergeWindow);
        if (!accepted) _destroyAttacker = previous;
        return accepted;
    }

    //供 destroy 动画的方法轨道调用。同一实例只触发一次，特效脱离墙体生命周期。
    public void PlayDestroyEffects()
    {
        if (_destroyEffectsPlayed || !IsInsideTree()) return;
        _destroyEffectsPlayed = true;
        if (TryClaimDestroyEffects?.Invoke() == false) return;
        var anchor = GetNodeOrNull<Node2D>(DestroyEffectSpawnPoint);
        Vector2 position = anchor != null ? anchor.ToGlobal(DestroyEffectOffset)
            : ToGlobal(ToLocal(GetVisualAnchorWorld()) + DestroyEffectOffset);
        var attacker = GodotObject.IsInstanceValid(_destroyAttacker) ? _destroyAttacker : null;
        Node parent = ResolveDestroyEffectParent();

        foreach (var entry in DestroyEffects)
        {
            if (entry?.EffectScene == null) continue;
            Node? instance = null;
            try
            {
                instance = entry.EffectScene.Instantiate();
                entry.ApplyOverrides(instance);
                if (instance is ActorEffect actorEffect)
                {
                    if (attacker?.EffectController != null && attacker.CanBeAffected(actorEffect))
                    {
                        if (actorEffect is IWorldSpawnable worldEffect) worldEffect.WorldSpawnPosition = position;
                        attacker.ApplyEffect(actorEffect);
                    }
                    else
                        actorEffect.Free();
                }
                else if (instance is Node2D effect)
                {
                    if (effect is IAttackerProvider provider) provider.Attacker = attacker;
                    if (attacker != null && effect is IFacingDirectional facing) facing.FacingRight = attacker.FacingRight;
                    // 先设置位置和属性再入树，让烟尘、震屏等 _Ready 读取到最终配置。
                    DestructionVisuals.Configure(effect, this, GetNodeOrNull<Node2D>("Visuals/Wall"));
                    DestructionVisuals.PlaceAndAdd(effect, parent, position);
                }
                else
                {
                    instance.Free();
                    GD.PushWarning($"[DestructibleWall] 不支持的破坏特效：{entry.EffectScene.ResourcePath}");
                }
            }
            catch (Exception exception)
            {
                if (GodotObject.IsInstanceValid(instance) && instance.GetParent() == null) instance.Free();
                GD.PushWarning($"[DestructibleWall] 无法生成破坏特效：{exception.Message}");
            }
        }
    }

    private Node ResolveDestroyEffectParent()
    {
        for (Node? ancestor = GetParent(); ancestor != null; ancestor = ancestor.GetParent())
            if (ancestor is Node2D && ancestor.Name == "World") return ancestor;
        var scene = GetTree().CurrentScene;
        return scene != null && scene != this && !IsAncestorOf(scene) ? scene : GetTree().Root;
    }

    //生成器只调整碰撞占地，不缩放或裁切墙面素材。
    internal void ConfigureFootprint(Rect2 localBounds)
    {
        foreach (string path in new[] { "CollisionShape2D", "HitArea/CollisionShape2D" })
        {
            var shape = GetNode<CollisionShape2D>(path);
            shape.Position = localBounds.GetCenter();
            shape.Shape = new RectangleShape2D { Size = localBounds.Size };
        }
        GetNodeOrNull<CollisionNavigationObstacle2D>("NavigationObstacle2D")?.Synchronize();
    }

    //由 destroy 动画调用；开启只通知通行，不标记隐藏房已探索。
    public void OpenPassage()
    {
        if (IsOpen) return;
        IsOpen = true;
        CollisionLayer = 0;
        CollisionMask = 0;
        GetNode<CollisionShape2D>("CollisionShape2D").SetDeferred(CollisionShape2D.PropertyName.Disabled, true);
        GetNodeOrNull<CollisionNavigationObstacle2D>("NavigationObstacle2D")?.Synchronize();
        NavigationRebakeCoordinator.RequestRebake(this);
        EmitSignal(SignalName.PassageOpened);
    }

    protected override void OnDeathFinalized()
    {
        base.OnDeathFinalized();
        string animation = Stages is { Count: > 0 } ? Stages[Stages.Count - 1].BreakAnimation : "";
        if (!GetNode<AnimationPlayer>(AnimationPlayerPath).HasAnimation(animation))
        {
            PlayDestroyEffects();
            OpenPassage();
        }
    }
}
