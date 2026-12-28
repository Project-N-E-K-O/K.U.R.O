using Godot;
using Kuros.Core.Interactions;

namespace Kuros.Companions;

/// <summary>只为允许同伴操作的基础机关挂载。机关自行响应信号或覆写权限检查。</summary>
[GlobalClass]
public partial class CompanionInteractable2D : Node2D
{
    public const string Group = "companion_interactables";
    public enum InteractionMode { Once, Hold }
    [Export] public InteractionMode Mode { get; set; }
    [Export] public bool Enabled { get; set; } = true;
    [Export] public Node2D? ActionPoint { get; set; }
    /// <summary>可选的 ICommandHighlight 表现节点，例如宝箱描边或拉杆绘制节点。</summary>
    [Export] public Node? HighlightReceiver { get; set; }
    /// <summary>本地指向半径，允许点中大型机关外缘。实际操作仍需同伴走到 ActionPoint。</summary>
    [Export(PropertyHint.Range, "0,1000,1,or_greater")] public float AimRadius { get; set; }
    [Export(PropertyHint.Range, "1,1000,1,or_greater")] public float Reach { get; set; } = 65f;
    /// <summary>可选的 Dialogic 接令台词标签，留空时使用动作默认台词。</summary>
    [Export] public string OrderHint { get; set; } = "";
    [Export] public bool ResumeHoldAfterStun { get; set; }
    /// <summary>移动机关可允许同伴在持续操作时跟随操作点。相距超过 Reach 仍会松手。</summary>
    [Export] public bool FollowWhileHolding { get; set; }

    [Signal] public delegate void ActivatedEventHandler(P2CompanionController actor);
    [Signal] public delegate void ReleasedEventHandler(P2CompanionController actor);

    public P2CompanionController? Holder { get; private set; }
    public Vector2 Point => WorldInteractionFocus.Valid(ActionPoint) ? ActionPoint!.GlobalPosition : GlobalPosition;
    public virtual P2TaskKind Kind => Mode == InteractionMode.Hold ? P2TaskKind.HoldInteract : P2TaskKind.Interact;

    public override void _EnterTree() => AddToGroup(Group);
    public override void _ExitTree()
    {
        if (Holder != null) Release(Holder);
    }

    public virtual bool CanUse(P2CompanionController actor) =>
        Enabled && IsInsideTree() && IsVisibleInTree() && CanProcess() && !IsQueuedForDeletion()
        && (ActionPoint == null || WorldInteractionFocus.Valid(ActionPoint))
        && (Holder == null || Holder == actor);

    internal bool TryActivate(P2CompanionController actor)
    {
        if (Holder != null || !actor.IsCompanionAvailable || !CanUse(actor)
            || Point.DistanceTo(actor.GlobalPosition) > Reach) return false;
        if (Mode == InteractionMode.Hold) Holder = actor;
        EmitSignal(SignalName.Activated, actor);
        return true;
    }

    // 只在本次持续操作的目标、操作者、房间与距离均通过复核后推进。
    internal virtual void TickHold(P2CompanionController actor, float delta) { }

    internal void Release(P2CompanionController actor)
    {
        if (Holder != actor) return;
        Holder = null;
        EmitSignal(SignalName.Released, actor);
    }
}
