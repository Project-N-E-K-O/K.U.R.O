using Godot;
using Kuros.Audio;
using Kuros.Items;
using Kuros.Items.World;
using Kuros.Items.Pickups;
using Kuros.Core.Interactions;

namespace Kuros.Companions;

/// <summary>负责保管和搬运同一个世界物件：送达放到玩家身边，任务取消时留在当前位置。
/// 移动目标与任务结束由任务控制器决定。</summary>
[GlobalClass]
public partial class P2WeaponCarrier : Node
{
    /// <summary>原物品中断时的落点。未配置持有模型时也作为跟随点。</summary>
    [Export] public Node2D? CarryAnchor { get; set; }
    [Export] public Node2D? HeldVisualAnchor { get; set; }
    [Export] public Vector2 IconOffset { get; set; }
    internal Node2D? HeldVisual { get; private set; }
    [Export] public Vector2 DropOffset { get; set; }
    [Export(PropertyHint.Range, "0,3000,10,or_greater")] public float CarrySpeed { get; set; } = 450f;
    [Export(PropertyHint.Range, "0,0.5,0.01")] public float RewardDragSeconds { get; set; } = 0.16f;

    private Node2D? _item;
    private Vector2 _pointOffset;
    private ProcessModeEnum _mode;

    public bool IsCarrying => _item != null;
    internal static bool CanTake(Node2D? item) => WorldInteractionFocus.Valid(item)
        && item!.IsVisibleInTree() && item.CanProcess() && item is ICompanionCarryable { CanCompanionCarry: true };

    internal bool TryTake(Node2D item)
    {
        if (IsCarrying || !CanTake(item)) return false;
        var cargo = (ICompanionCarryable)item;
        _pointOffset = cargo.CarryPoint - item.GlobalPosition;
        _mode = item.ProcessMode;
        _item = item;
        cargo.IsBeingCarried = true;
        item.ProcessMode = ProcessModeEnum.Disabled;
        item.TreeExiting += Cancel;
        AttachVisual(item);
        return true;
    }

    private void AttachVisual(Node2D item)
    {
        var definition = item switch
        {
            WorldItemEntity world => world.ItemDefinition,
            RigidBodyWorldItemEntity rigid => rigid.ItemDefinition,
            _ => null
        };
        if (definition == null) return;
        HeldVisual = CreateHeldVisual(definition);
        if (HeldVisual != null) item.Hide();
    }

    // 仅生成手持表现。临时支援动作自行持有返回值，不占用搬运物品或其模型。
    internal Node2D? CreateHeldVisual(ItemDefinition definition)
    {
        if (!WorldInteractionFocus.Valid(HeldVisualAnchor)) return null;
        Node2D? visual = null;
        var path = definition.HoldScenePath;
        if ((!definition.CompanionPreferIcon || definition.Icon == null)
            && !string.IsNullOrWhiteSpace(path) && ResourceLoader.Exists(path)
            && ResourceLoader.Load<PackedScene>(path) is { } scene && scene.CanInstantiate())
        {
            var instance = scene.Instantiate();
            if (instance is Node2D node) visual = node;
            else instance?.Free();
        }
        if (visual != null) visual.Position += definition.CompanionHoldOffset;
        else if (definition.Icon is { } icon)
            visual = new Sprite2D { Texture = icon, Offset = IconOffset + definition.CompanionHoldOffset };
        if (visual != null) HeldVisualAnchor!.AddChild(visual);
        return visual;
    }

    internal static void ReleaseHeldVisual(Node2D? visual)
    {
        if (!IsInstanceValid(visual)) return;
        visual!.Hide();
        if (!visual.IsQueuedForDeletion()) visual.QueueFree();
    }

    private void DetachVisual()
    {
        if (HeldVisual == null) return;
        ReleaseHeldVisual(HeldVisual);
        HeldVisual = null;
        if (IsInstanceValid(_item)) _item!.Show();
    }

    internal void MoveWith(Node2D companion)
    {
        if (!WorldInteractionFocus.Valid(_item)) return;
        if (HeldVisual != null && !WorldInteractionFocus.Valid(HeldVisual)) DetachVisual();
        if (_item is RewardPickup reward && RewardDragSeconds > 0)
        {
            float blend = 1f - Mathf.Exp(-(float)GetPhysicsProcessDeltaTime() / RewardDragSeconds);
            reward.GlobalPosition = reward.GlobalPosition.Lerp(companion.GlobalPosition, blend);
            return;
        }
        _item!.GlobalPosition = (WorldInteractionFocus.Valid(CarryAnchor)
            ? CarryAnchor!.GlobalPosition : companion.GlobalPosition) - _pointOffset;
    }

    internal void Deliver(Vector2 point)
    {
        // 只有主动送达才播放。point 是玩家附近的落地点，物件根节点可能另有偏移。
        var item = _item;
        Release(point - _pointOffset);
        if (item is not Coin && WorldInteractionFocus.Valid(item) &&
            AudioManager.Instance is { } audio && audio.Cooperation?.RewardDeliver is { } cue)
            audio.PlayOneShotAt(cue, item!.GetWorld2D(), point);
    }

    /// <summary>任务取消/召回/眩晕/新指令覆盖：物件留在当前位置，不回拾取点。</summary>
    internal void Cancel() => Release(null);
    public override void _ExitTree() => Cancel();

    private void Release(Vector2? position)
    {
        DetachVisual();
        var item = _item;
        _item = null;
        if (!IsInstanceValid(item)) return;
        item!.TreeExiting -= Cancel;
        if (position.HasValue && item.IsInsideTree()) item.GlobalPosition = position.Value;
        ((ICompanionCarryable)item).IsBeingCarried = false;
        // 眩晕可能由物理信号触发，延迟重新启用碰撞。
        item.SetDeferred(Node.PropertyName.ProcessMode, (int)_mode);
    }
}
