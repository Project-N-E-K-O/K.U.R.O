using Godot;
using Kuros.Audio;
using Kuros.Core.Interactions;
using Kuros.Items.Pickups;
using Kuros.Items.World;
using Kuros.Scenes;
using Kuros.Systems.Loot;
using System.Collections.Generic;

namespace Kuros.Companions;

public enum P2TaskKind { None, MoveTo, HoldPosition, Interact, HoldInteract, Carry, Recall, OpenChest }
public enum P2TaskSource { Player, Local, External }
public enum P2MovementIntent { Autonomous, Dispatch }
public enum P2TaskStage { Accepted, Holding, Returning, Suspended, Completed, Cancelled, Failed, Waiting, Opening, Collecting, Rescuing }

/// <summary>每个同伴只有一个活动任务。位移仍由角色的物理更新统一执行。</summary>
[GlobalClass]
public partial class P2TaskController : Node
{
    [Export] public P2WeaponCarrier? Carrier { get; set; }
    [Export] public P2SupportExecutor? Skills { get; set; }
    internal P2IntrusionSkillHandler? Cracking
    {
        get
        {
            if (WorldInteractionFocus.Valid(Skills) && Skills!.Actor == _actor)
                for (int i=0; i<Skills.AvailableSlots; i++)
                    if (Skills.GetSlot(i)?.Handler is P2IntrusionSkillHandler handler) return handler;
            return null;
        }
    }
    [Export(PropertyHint.Range, "0.1,60,0.1,or_greater")] public float TravelTimeout { get; set; } = 15f;
    [Export(PropertyHint.Range, "1,500,1,or_greater")] public float PickupReach { get; set; } = 60f;
    [Export(PropertyHint.Range, "1,500,1,or_greater")] public float DeliveryReach { get; set; } = 80f;
    [Signal] public delegate void TaskChangedEventHandler(long id, P2TaskKind kind, P2TaskStage stage, string message);

    private P2CompanionController _actor = null!;
    private SamplePlayer? _owner;
    private RoomScope2D? _room;
    private Node2D? _target;
    private Vector2 _point;
    private float _elapsed;
    private bool _ending;
    private bool _allowStandbySupport;
    private bool _reachedStandby;
    private AudioPlayback? _acceptSound;
    private long? _chestWindow;
    private readonly List<Node2D> _drops = new();
    public long TaskId { get; private set; }
    public P2TaskKind Kind { get; private set; }
    internal Vector2 OrderPosition => _target is CompanionInteractable2D use ? use.GlobalPosition
        : _target != null ? TargetPoint(_target) : _point;
    internal string? OrderHint => (_target as CompanionInteractable2D)?.OrderHint;
    internal bool IsOpeningChest(CompanionChestTarget target) => Active && Kind == P2TaskKind.OpenChest && _target == target;
    public P2TaskStage Stage { get; private set; } = P2TaskStage.Completed;
    public P2TaskSource Source { get; private set; } = P2TaskSource.Local;
    public P2MovementIntent Intent { get; private set; }
    public bool Active { get; private set; }
    public bool HasPlayerOrder => Active && Intent == P2MovementIntent.Dispatch;
    internal bool IsHoldingMechanism => Active && Kind == P2TaskKind.HoldInteract && Stage == P2TaskStage.Holding
        && _target is CompanionInteractable2D use && IsInstanceValid(use) && use.Holder == _actor;
    internal bool TracksMovingHold => Active && Kind == P2TaskKind.HoldInteract
        && _target is CompanionInteractable2D { FollowWhileHolding: true };
    internal bool IsReturningCargo => Active && Stage == P2TaskStage.Returning
        && IsInstanceValid(Carrier) && Carrier!.IsCarrying;
    public bool BlocksSupport => Active && Stage != P2TaskStage.Holding;
    // 待命、持续压杆和挑战箱确认都能进入 Holding，只有普通前往可授权原地支援。
    internal bool CanSupportInPlace => Active && _allowStandbySupport && Stage == P2TaskStage.Holding
        && _actor.GlobalPosition.DistanceTo(_point) <= _actor.ArriveDistance && ValidStandby();
    internal bool IsRescuing => Active && Stage == P2TaskStage.Rescuing;
    internal bool CanPauseForPickup => CanSupportInPlace || (HasPlayerOrder
        && Stage == P2TaskStage.Accepted && (Kind == P2TaskKind.MoveTo || _allowStandbySupport)
        && ValidMoveOrder());
    private bool ValidStandby() => Kind == P2TaskKind.HoldPosition && ValidMoveOrder();
    private bool ValidMoveOrder() => _actor.Player is { } player
        && player == _owner && Inside(_room, _point) && RoomScope2D.TryResolve(player, out var room) && room == _room;

    // 复活和自动坠落救援可以暂离已到达的待命点。原任务继续持有房间与落点，不补发指令。
    internal void BeginRescue()
    {
        if (!Active) return;
        // 受击或眩晕会暂时改写 Stage，已经到达的待命点仍应在复活后恢复。
        if (!_allowStandbySupport || !_reachedStandby || !ValidStandby())
        {
            Cancel();
            return;
        }
        _elapsed = 0;
        Report(P2TaskStage.Rescuing, "正在救援");
    }

    public float? Speed => Carrier is { IsCarrying: true, CarrySpeed: > 0 }
        ? Carrier.CarrySpeed : null;

    internal void Bind(P2CompanionController actor) => _actor = actor;
    public override void _ExitTree()
    {
        Cancel();
        _acceptSound?.Stop();
    }

    public bool CanCommand => WorldInteractionFocus.Valid(_actor) && _actor.IsCompanionAvailable
        && _actor.Home is not { InStationRoom: true, AllowCommandsWhileStationed: false }
        && _actor.Player is { IsDeadOrDying: false, IsDowned: false, IsFalling: false } player
        && player.IsVisibleInTree() && player.CanProcess() && !WorldInteractionFocus.Suspended(this);

    internal bool CanTarget(Node2D? target, RoomScope2D? room)
    {
        if (!WorldInteractionFocus.Valid(target) || !target!.IsVisibleInTree() || !target.CanProcess()
            || target.GetWorld2D() != _actor.GetWorld2D() || target.GetViewport() != _actor.GetViewport()) return false;
        bool allowed = target switch {
            CompanionInteractable2D interaction => interaction.CanUse(_actor) && ValidMovingHold(interaction, room),
            ICompanionCarryable => WorldInteractionFocus.Valid(Carrier) && P2WeaponCarrier.CanTake(target),
            Coin coin => coin.CanBeFetchedBy(_actor, _actor.Player!),
            _ => false
        };
        return allowed && Inside(room, TargetPoint(target));
    }

    private static bool ValidMovingHold(CompanionInteractable2D handle, RoomScope2D? room)
    {
        if (!handle.FollowWhileHolding || handle.Kind != P2TaskKind.HoldInteract) return true;
        // 重叠房间的坐标可能相同，机关与可选操作点必须都属于接令时的房间。
        if (!RoomScope2D.TryResolveMember(handle, out var owner) || owner != room) return false;
        return handle.ActionPoint is not { } point || point.GetViewport() == handle.GetViewport()
            && RoomScope2D.TryResolveMember(point, out var pointRoom) && pointRoom == room;
    }

    internal static Vector2 TargetPoint(Node2D node) => node switch {
        CompanionInteractable2D interaction => interaction.Point,
        ICompanionCarryable cargo => cargo.CarryPoint,
        _ => node.GlobalPosition
    };

    private static bool Inside(RoomScope2D? room, Vector2 point) =>
        point.IsFinite() && (room == null || WorldInteractionFocus.Valid(room) && room.Contains(point));

    // 短按、菜单及脚本指令只走这一个入口，先验证再替换正在执行的任务。
    public bool TryCommand(P2TaskKind kind, Vector2 point = default, Node2D? target = null, bool allowStandbySupport = false)
        => TryDispatch(P2TaskSource.Player, kind, point, target, allowStandbySupport);

    // 外部桥先核验派遣依据。自主请求只有移动权限，不能抢占任务或擅自换一个目的地。
    internal bool TryExternalCommand(P2MovementIntent intent, P2TaskKind kind, Vector2 point, Node2D? target,
        out string reason, bool allowStandbySupport = false)
    {
        reason = "同伴当前无法接令";
        if (_ending || !CanCommand) return false;
        if (intent == P2MovementIntent.Dispatch)
        {
            reason = "派遣目标或操作已失效";
            if (!TryDispatch(P2TaskSource.External, kind, point, target, allowStandbySupport)) return false;
        }
        else
        {
            reason = "自主移动仅允许指定位置";
            if (intent != P2MovementIntent.Autonomous || kind != P2TaskKind.MoveTo || target != null) return false;
            reason = "同伴正在执行任务";
            if (Active || _actor.IsDecoyActive || _actor.Flight != null || _actor.Treatment != null) return false;
            reason = "自主目标不在当前房间";
            if (!RoomScope2D.TryResolve(_actor.Player!, out var room) || !Inside(room, point)
                || !Inside(room, _actor.GlobalPosition)) return false;
            reason = "自主目标或路线经过禁入区";
            if (!_actor.TryPlanRoam(point, out _)) return false;
            Start(kind, P2TaskSource.External, room, point, null, intent: P2MovementIntent.Autonomous);
        }
        reason = "";
        return true;
    }

    private bool TryDispatch(P2TaskSource source, P2TaskKind kind, Vector2 point, Node2D? target, bool allowStandbySupport)
    {
        if (_ending || !CanCommand) return false;
        if (kind == P2TaskKind.Recall)
        {
            // 锁定接令时的房间和锚点实例。离房或卸载时沿用任务取消流程。
            if (_actor.Home?.StationFor(_actor.Player!) is { } anchor &&
                RoomScope2D.TryResolve(_actor.Player!, out var stationRoom))
                return Start(kind, source, stationRoom, anchor.GlobalPosition, anchor);
            return Start(kind, source, null, default, null);
        }
        if (!RoomScope2D.TryResolve(_actor.Player!, out var room)) return false;
        if (kind == P2TaskKind.OpenChest && target is CompanionChestTarget chest && IsOpeningChest(chest))
            return false; // 同一指令不能续期或打断已经开始的取回。
        bool valid = kind switch {
            P2TaskKind.OpenChest => target is CompanionChestTarget && WorldInteractionFocus.Valid(Carrier)
                && CanTarget(target, room),
            P2TaskKind.MoveTo or P2TaskKind.HoldPosition => target == null && Inside(room, point),
            P2TaskKind.Interact or P2TaskKind.HoldInteract => target is CompanionInteractable2D use
                && CanTarget(target, room) && use.Kind == kind,
            P2TaskKind.Carry => target is ICompanionCarryable && CanTarget(target, room),
            _ => false
        };
        return valid && Start(kind, source, room, point, target, allowStandbySupport);
    }

    internal bool TryFetchCoin(Coin coin, RoomScope2D? room) =>
        !_ending && !Active && CanCommand && !_actor.IsDecoyActive && _actor.Flight == null && Inside(room, _actor.Player!.GlobalPosition)
        && CanTarget(coin, room) && _actor.TryPlanRoam(coin.GlobalPosition, out _)
        && Start(P2TaskKind.Interact, P2TaskSource.Local, room, default, coin, intent: P2MovementIntent.Autonomous);

    private bool Start(P2TaskKind kind, P2TaskSource source, RoomScope2D? room, Vector2 point, Node2D? target,
        bool allowStandbySupport = false, P2MovementIntent intent = P2MovementIntent.Dispatch)
    {
        Cancel();
        _actor.ResetMovement();
        TaskId++;
        Kind = kind;
        Source = source;
        Intent = intent;
        _owner = _actor.Player;
        _room = room;
        _point = point;
        _allowStandbySupport = kind == P2TaskKind.HoldPosition && allowStandbySupport;
        _reachedStandby = false;
        _target = target;
        _chestWindow = (target as CompanionChestTarget)?.Window;
        _elapsed = 0;
        Active = true;
        if (target != null) target.TreeExiting += TargetExiting;
        if (room != null) room.TreeExiting += Cancel;
        if (intent == P2MovementIntent.Dispatch)
        {
            _actor.InterruptDecoyByCommand();
            // 每个新 TaskId 只走一次 Start。恢复行动和重新就位也会报 Accepted，不重复接令。
            _acceptSound?.Stop();
            _acceptSound = AudioManager.Instance is { } audio && audio.Cooperation?.YuiAccept is { Loop: false } cue
                ? audio.PlayAt(cue, _actor) : null;
        }
        Report(P2TaskStage.Accepted, source == P2TaskSource.Local ? "" : kind switch
        {
            P2TaskKind.Recall => target is Marker2D ? "正在返回驻点" : "正在归队",
            P2TaskKind.MoveTo => "正在前往指定位置",
            P2TaskKind.HoldPosition => "正在前往待命点",
            P2TaskKind.OpenChest => "正在前往宝箱",
            P2TaskKind.Carry => "正在去取物品",
            _ => "正在前往机关"
        });
        return true;
    }

    public void Cancel() => Finish(P2TaskStage.Cancelled, "已取消");

    internal void OnActorHidden()
    {
        if (!Active) return;
        if (_actor.Thrown == null || !CanPauseForPickup)
        {
            Cancel();
            return;
        }
        // 举起和飞行期间同伴暂停 Tick。放下或眩晕结束后沿用原指令，从新落点重新计时。
        _elapsed = 0;
        Report(P2TaskStage.Suspended, "同伴被拾起");
    }

    internal void CompleteHold(CompanionInteractable2D handle)
    {
        if (Kind == P2TaskKind.HoldInteract && _target == handle && handle.Holder == _actor)
            Finish(P2TaskStage.Completed, "机关操作完成");
    }
    private void TargetExiting() => Finish(P2TaskStage.Failed, "目标已离开");
    private void Report(P2TaskStage stage, string message)
    {
        Stage = stage;
        if (Intent == P2MovementIntent.Dispatch && stage is P2TaskStage.Cancelled or P2TaskStage.Failed or P2TaskStage.Suspended)
            _acceptSound?.Stop();
        if (IsInstanceValid(_actor)) _actor.TaskPoseChanged();
        EmitSignal(SignalName.TaskChanged, TaskId, (int)Kind, (int)stage, message);
    }

    private void Finish(P2TaskStage stage, string message)
    {
        if (!Active || _ending) return;
        _ending = true;
        Active = false;
        if (IsInstanceValid(_target))
        {
            _target!.TreeExiting -= TargetExiting;
            if (_target is CompanionInteractable2D use) use.Release(_actor);
        }
        if (IsInstanceValid(_room)) _room!.TreeExiting -= Cancel;
        if (_target is CompanionChestTarget chest && IsInstanceValid(chest) && IsInstanceValid(chest.Chest))
            chest.Chest.DropSpawned -= TrackDrop;
        _drops.Clear();
        if (IsInstanceValid(Carrier)) Carrier!.Cancel();
        _target = null;
        _room = null;
        _owner = null;
        _actor.ResetMovement();
        Report(stage, message);
        _ending = false;
    }

    internal void Interrupt()
    {
        if (!Active) return;
        string reason = _actor.IsStunned ? "眩晕" : "受击";
        if (Kind is P2TaskKind.MoveTo or P2TaskKind.HoldPosition or P2TaskKind.Recall
            || _target is CompanionInteractable2D { ResumeHoldAfterStun: true } && Kind == P2TaskKind.HoldInteract)
        {
            if (_target is CompanionInteractable2D use) use.Release(_actor);
            if (Active) Report(P2TaskStage.Suspended, reason + "中");
        }
        else Finish(P2TaskStage.Cancelled, reason + "，任务中断");
    }

    // 返回 null 交还自由移动，返回当前位置表示原地驻留。
    internal Vector2? Tick(float delta)
    {
        if (!Active) return null;
        var player = _actor.Player;
        if (player == null || player != _owner || player.IsDeadOrDying || !_actor.IsVisibleInTree()
            || !player.IsVisibleInTree() || !Inside(_room, player.GlobalPosition))
        {
            Cancel();
            return null;
        }
        var here = _actor.GlobalPosition;
        if (_actor.IsIncapacitated || WorldInteractionFocus.Suspended(this)) return here;
        if (Stage == P2TaskStage.Suspended) Report(P2TaskStage.Accepted, "恢复行动");
        if (IsRescuing)
        {
            if (!ValidStandby()) { Cancel(); return null; }
            if (_actor.Flight != null || _actor.Treatment?.Downed != null) return null;
            _elapsed = 0;
            Report(P2TaskStage.Returning, "正在返回待命点");
        }
        if (Kind == P2TaskKind.Recall)
        {
            if (_target is Marker2D anchor)
            {
                if (_actor.Home?.StationFor(player) != anchor || !Inside(_room, anchor.GlobalPosition))
                {
                    Cancel();
                    return null;
                }
                // 新任务编号会使飞行会话走统一的落地清理，之后再移动到驻点。
                if (_actor.Flight != null) return here;
                if (here.DistanceTo(anchor.GlobalPosition) > _actor.ArriveDistance) return anchor.GlobalPosition;
                _actor.Home.Recalled();
                Finish(P2TaskStage.Completed, "已返回驻点");
                return anchor.GlobalPosition;
            }
            if (here.DistanceTo(player.GlobalPosition) > _actor.FollowRangeMax) return player.GlobalPosition;
            Finish(P2TaskStage.Completed, "已归队，恢复自由行动");
            return here;
        }

        if (Stage is not (P2TaskStage.Holding or P2TaskStage.Waiting or P2TaskStage.Opening)
            && (_elapsed += delta) > TravelTimeout)
        {
            Finish(P2TaskStage.Failed, "未能及时到达");
            return here;
        }
        if (Kind is P2TaskKind.HoldPosition or P2TaskKind.MoveTo)
        {
            if (!Inside(_room, _point)) { Cancel(); return here; }
            if (Intent == P2MovementIntent.Autonomous && !CanReachDirectly(_point, out var next)) return next;
            if (here.DistanceTo(_point) > _actor.ArriveDistance) return _point;
            if (Kind == P2TaskKind.MoveTo) Finish(P2TaskStage.Completed, "已到达，恢复自由行动");
            else if (Stage != P2TaskStage.Holding)
            {
                _reachedStandby = true;
                Report(P2TaskStage.Holding, "正在待命");
            }
            return here;
        }

        if (Stage == P2TaskStage.Returning)
        {
            if (!WorldInteractionFocus.Valid(_target) || !WorldInteractionFocus.Valid(Carrier) || !Carrier!.IsCarrying)
            {
                Finish(P2TaskStage.Failed, "物件已失效");
                return here;
            }
            if (here.DistanceTo(player.GlobalPosition) > DeliveryReach) return player.GlobalPosition;
            var drop = player.GlobalPosition + Carrier.DropOffset;
            Carrier.Deliver(Inside(_room, drop) ? drop : player.GlobalPosition);
            if (_drops.Count > 0)
            {
                _elapsed = 0;
                Report(P2TaskStage.Collecting, "继续取回");
                return here;
            }
            Finish(P2TaskStage.Completed, "已放到身边");
            return here;
        }

        if (Kind == P2TaskKind.OpenChest && _target is CompanionChestTarget chest)
            return TickChest(chest, player, here);

        if (Source == P2TaskSource.Local && _target is Coin { IsCollected: true })
        {
            Finish(P2TaskStage.Completed, "");
            return here;
        }

        if (!CanTarget(_target, _room))
        {
            Finish(P2TaskStage.Failed, "目标已不可用");
            return here;
        }
        var target = _target!;
        var point = TargetPoint(target);
        if (Intent == P2MovementIntent.Autonomous && !CanReachDirectly(point, out var waypoint)) return waypoint;
        var reach = target switch {
            CompanionInteractable2D mechanism => mechanism.Reach,
            Coin coin => coin.CollectionDistance,
            _ => PickupReach
        };
        if (here.DistanceTo(point) > reach || !Inside(_room, here))
        {
            if (Stage == P2TaskStage.Holding) Cancel();
            return Active ? point : here;
        }

        if (target is CompanionInteractable2D use && use.Kind == Kind)
        {
            long id = TaskId;
            if (Stage == P2TaskStage.Holding)
            {
                if (use.Holder != _actor) Cancel();
                else use.TickHold(_actor, delta);
            }
            else
            {
                bool applied = use.TryActivate(_actor);
                if (!Active || id != TaskId) return here;
                if (!applied) Finish(P2TaskStage.Failed, "机关未响应");
                else if (Kind == P2TaskKind.HoldInteract)
                {
                    // 仅在到位并激活的这一刻随机关运动。后续仍按 Reach 判断外力脱离。
                    if (use.FollowWhileHolding)
                    {
                        if (use.Holder != _actor || !CanTarget(use, _room)
                            || _actor.GlobalPosition.DistanceTo(point) > reach)
                        {
                            Cancel();
                            return _actor.GlobalPosition;
                        }
                        point = use.Point;
                    }
                    Report(P2TaskStage.Holding, "持续操作中");
                }
                else
                {
                    Finish(P2TaskStage.Completed, "操作完成");
                    if (TaskId == id) _actor.TriggerAction();
                }
            }
            // 激活和持续操作均可能同步结束任务或触发新指令，旧操作点不能继续驱动位移。
            if (id == TaskId && IsHoldingMechanism && use.FollowWhileHolding) return point;
        }
        else if (target is Coin gold && Source == P2TaskSource.Local && gold.TryCollectBy(_actor, player))
            Finish(P2TaskStage.Completed, "");
        else if (Kind == P2TaskKind.Carry && Carrier!.TryTake(target))
        {
            _elapsed = 0;
            Report(P2TaskStage.Returning, "正在送回");
        }
        else Finish(P2TaskStage.Failed, "目标已不可用");
        return here;
    }

    private bool CanReachDirectly(Vector2 goal, out Vector2 next)
    {
        if (_actor.TryAutonomousStep(goal, out next)) return next == goal;
        Finish(P2TaskStage.Failed, "自主移动已无安全路线");
        return false;
    }

    private void TrackDrop(Node2D drop)
    {
        if (drop is ICompanionCarryable) _drops.Add(drop);
    }

    private Vector2 TickChest(CompanionChestTarget target, SamplePlayer player, Vector2 here)
    {
        var chest = target.Chest;
        if (Stage == P2TaskStage.Collecting)
        {
            // 等待掉落表现时只去场景指定的停留点，不追踪自动领取物。
            if (_elapsed < target.AfterOpenWaitSeconds && (_drops.Count == 0
                || WorldInteractionFocus.Valid(_drops[0]) && LootDropMotion.IsInFlight(_drops[0])))
            {
                var standby = target.ToGlobal(target.AfterOpenOffset);
                if (Inside(_room, standby)) return standby;
            }
            return FetchDrops(here);
        }
        if (Stage == P2TaskStage.Opening)
        {
            if (chest.IsOpening) return here;
            chest.DropSpawned -= TrackDrop;
            if (!chest.IsOpened) Finish(P2TaskStage.Failed, "开箱失败，可重试");
            else
            {
                _elapsed = 0;
                Report(P2TaskStage.Collecting, "正在取回");
            }
            return here;
        }
        // 赶路期间也检查编号，错过一轮后即使下一轮已经开始也不能执行。
        if (!CanTarget(target, _room) || target.Window != _chestWindow)
        {
            Finish(P2TaskStage.Failed, "本次代开已失效");
            return here;
        }
        if (here.DistanceTo(target.Point) > target.Reach || !Inside(_room, here))
        {
            if (Stage == P2TaskStage.Waiting) Report(P2TaskStage.Accepted, "重新就位");
            return target.Point;
        }
        if (!target.ReadyToOpen(player))
        {
            if (Stage != P2TaskStage.Waiting) Report(P2TaskStage.Waiting, "已到箱边，等待解锁");
            return here;
        }
        chest.DropSpawned += TrackDrop;
        long id = TaskId;
        bool accepted = chest.TryUnlockAndOpen(player);
        if (!Active || id != TaskId) return here;
        if (!accepted) Finish(P2TaskStage.Failed, "开箱失败");
        else
        {
            _elapsed = 0;
            Report(P2TaskStage.Opening, "正在开箱");
        }
        return here;
    }

    private Vector2 FetchDrops(Vector2 here)
    {
        _drops.RemoveAll(item => !WorldInteractionFocus.Valid(item)
            || item is RewardPickup { IsClaimed: true } or RewardPickup { IsClaiming: true });
        if (_drops.Count == 0)
        {
            Finish(P2TaskStage.Completed, "开箱完成");
            return here;
        }
        var item = _drops[0];
        if (LootDropMotion.IsInFlight(item)) return here;
        if (item is ICompanionCarryable { CanCompanionCarry: false })
        {
            // 不可搬运的内容留在原地，不影响同一批次的其余奖励。
            _drops.RemoveAt(0);
            return here;
        }
        var point = TargetPoint(item);
        if (!Inside(_room, point))
        {
            Finish(P2TaskStage.Failed, "奖励已离开房间");
            return here;
        }
        if (here.DistanceTo(point) > PickupReach || !Inside(_room, here)) return point;
        if (WorldInteractionFocus.Valid(Carrier) && Carrier!.TryTake(item))
        {
            _drops.Remove(item);
            _elapsed = 0;
            Report(P2TaskStage.Returning, "正在送回");
        }
        else Finish(P2TaskStage.Failed, "奖励暂时无法搬运");
        return here;
    }
}
