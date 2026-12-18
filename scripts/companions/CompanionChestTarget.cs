using Godot;
using Kuros.Core.Interactions;
using Kuros.Environments;
using Kuros.Items.Pickups;

namespace Kuros.Companions;

/// <summary>共用宝箱的指令入口。房间只配置访问策略，同伴任务不依赖房型或节点名。</summary>
[GlobalClass]
public partial class CompanionChestTarget : CompanionInteractable2D
{
    /// <summary>开箱后的停留位置，相对于此交互点的本地偏移。用于等候掉落表现。</summary>
    [Export] public Vector2 AfterOpenOffset { get; set; }
    [Export(PropertyHint.Range, "0,5,0.05,or_greater")] public float AfterOpenWaitSeconds { get; set; }
    public RewardChest Chest { get; private set; } = null!;
    public override P2TaskKind Kind => P2TaskKind.OpenChest;
    internal long? Window => Chest.IsUnlocked ? 0 : Chest.AccessPolicy?.CompanionWindow;

    public override void _EnterTree()
    {
        base._EnterTree();
        Chest = GetParent<RewardChest>();
        Chest.DropSpawned += EnableRetrieval;
    }

    public override void _ExitTree()
    {
        if (IsInstanceValid(Chest)) Chest.DropSpawned -= EnableRetrieval;
        base._ExitTree();
    }

    // 中途召回后原物仍可单独指定搬运，不把它归入可受伤的家具组。
    private static void EnableRetrieval(Node2D item)
    {
        if (item is RewardPickup) item.AddToGroup(Group);
    }

    internal bool CanAccess(P2CompanionController actor) => base.CanUse(actor) && actor.Tasks?.Cracking != null
        && WorldInteractionFocus.Valid(Chest) && Chest.AllowCompanionOpen && Chest.IsEnabled
        && !Chest.IsOpened && !Chest.IsOpening;

    public override bool CanUse(P2CompanionController actor) => CanAccess(actor)
        && (Chest.RewardProfile != null || Chest.LootTable != null)
        && Window.HasValue;

    internal bool ReadyToOpen(SamplePlayer player) => Chest.IsUnlocked || Chest.AccessPolicy?.CanUnlock(player) == true;
}
