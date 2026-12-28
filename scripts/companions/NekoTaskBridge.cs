using Godot;
using Kuros.Core.Interactions;
using Kuros.Scenes;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

namespace Kuros.Companions;

/// <summary>
/// 在主线程处理本机与模拟请求。外部只能提议任务，明确派遣的授权只来自游戏 UI。
/// 每次进入房间都有独立的请求记录。传输断开不会清除已经接令的任务。
/// </summary>
[GlobalClass]
public partial class NekoTaskBridge : Node
{
    [Export] public P2CompanionController? Companion { get; set; }
    /// <summary>独立房间可限制为一个显式范围。留空时使用玩家当前房间。</summary>
    [Export] public RoomScope2D? Scope { get; set; }
    [Export(PropertyHint.Range, "1,120,1,or_greater")] public float ApprovalSeconds { get; set; } = 15;
    public Func<RoomScope2D, object?>? ObserveHazards { get; set; }

    public string SessionId { get; private set; } = "";
    public string RoomId => _room == null ? "" : Id(_room);
    public int ContextVersion { get; private set; }
    public string LastResponse { get; private set; } = "";
    public string PendingId => _pending?.Id ?? "";
    public string PendingDescription => _pending?.Description ?? "";
    public string ActiveId => _active?.Id ?? "";

    private RoomScope2D? _room;
    private P2TaskController? _tasks;
    private SamplePlayer? _player;
    private Pending? _pending;
    private Result? _active;
    // 不能逐出旧编号后让重发变成新任务。满额时只允许查询或重复请求，切换上下文再清空。
    private const int MaxRequestsPerContext = 4096;
    private readonly Dictionary<string, Result> _results = new(StringComparer.Ordinal);

    private sealed class Result(string id)
    {
        public string Id { get; } = id;
        public string Status { get; private set; } = "pending";
        public string Reason { get; private set; } = "";
        public long TaskId { get; set; }
        public void Set(string status, string reason)
        {
            Status = status;
            Reason = reason;
        }
        public object Response => new { ok = Status != "failed", id = Id, status = Status, reason = Reason };
    }

    private sealed record Pending(Result Result, P2TaskKind Kind, Vector2 LocalPoint, CompanionInteractable2D? Target,
        long? ChestWindow, ulong Deadline, string Description)
    {
        public string Id => Result.Id;
    }

    private static string Id(Node node) => node.GetInstanceId().ToString(System.Globalization.CultureInfo.InvariantCulture);
    private static float[] XY(Vector2 v) => [v.X, v.Y];
    private static bool Valid(Node? node) => WorldInteractionFocus.Valid(node);

    public override void _EnterTree() => SessionId = Guid.NewGuid().ToString("N");
    public override void _ExitTree() => InvalidateContext();
    public override void _PhysicsProcess(double delta)
    {
        RefreshContext();
        if (_active is { Status: "accepted" }) _active.Set("moving", _active.Reason);
    }

    public void InvalidateContext()
    {
        if (IsInstanceValid(_tasks))
        {
            _tasks!.TaskChanged -= OnTaskChanged;
            if (OwnsActiveTask()) _tasks.Cancel();
        }
        if (IsInstanceValid(_room)) _room!.TreeExiting -= InvalidateContext;
        _tasks = null;
        _player = null;
        _room = null;
        _pending = null;
        _active = null;
        _results.Clear();
        ContextVersion++;
    }

    private bool RefreshContext()
    {
        if (!Valid(this) || !Valid(Companion) || Companion!.Player is not { } player
            || !Valid(Companion.Tasks) || !RoomScope2D.TryResolve(player, out var room) || room == null
            || Scope != null && room != Scope || !RoomScope2D.TryResolve(Companion, out var other) || room != other)
        {
            if (_room != null) InvalidateContext();
            return false;
        }
        if (_room != room || _tasks != Companion.Tasks || _player != player)
        {
            InvalidateContext();
            _room = room;
            _player = player;
            _tasks = Companion.Tasks!;
            _room.TreeExiting += InvalidateContext;
            _tasks.TaskChanged += OnTaskChanged;
        }
        if (_pending is { } pending && Time.GetTicksMsec() >= pending.Deadline)
            EndPending("cancelled", "approval_expired");
        return true;
    }

    public void Disconnected() => EndPending("cancelled", "disconnected");

    private void EndPending(string status, string reason)
    {
        _pending?.Result.Set(status, reason);
        _pending = null;
    }

    private bool OwnsActiveTask() => _active != null && _tasks is { Active: true, Source: P2TaskSource.External }
        && _tasks.TaskId == _active.TaskId;

    public bool CancelRequest(string id)
    {
        if (!RefreshContext()) return false;
        if (_pending?.Id == id)
        {
            EndPending("cancelled", "player_cancelled");
            return true;
        }
        if (_active?.Id != id || !OwnsActiveTask()) return false;
        _tasks!.Cancel();
        return true;
    }

    // 这里是唯一会提交 Dispatch 的入口。UI 必须传入此前展示给玩家的那条请求的编号。
    public bool ApprovePending(string id)
    {
        if (!RefreshContext() || _pending is not { } order || order.Id != id) return false;
        _pending = null;
        if (order.Target != null && (!Available(order.Target) || order.Target.Kind != order.Kind
            || (order.Target as CompanionChestTarget)?.Window != order.ChestWindow))
        {
            order.Result.Set("failed", "target_expired");
            return false;
        }
        return Submit(order.Result, P2MovementIntent.Dispatch, order.Kind, order.LocalPoint, order.Target);
    }

    private bool Submit(Result result, P2MovementIntent intent, P2TaskKind kind, Vector2 local, CompanionInteractable2D? target)
    {
        var world = target?.Point ?? _room!.ToGlobal(local);
        if (!_tasks!.TryExternalCommand(intent, kind, world, target, out string reason))
        {
            result.Set("failed", reason);
            return false;
        }
        _active = result;
        result.TaskId = _tasks.TaskId;
        result.Set("accepted", "");
        return true;
    }

    private void OnTaskChanged(long id, P2TaskKind kind, P2TaskStage stage, string message)
    {
        if (stage == P2TaskStage.Accepted && _tasks!.Source == P2TaskSource.Player)
            EndPending("cancelled", "player_command");
        if (_active == null || id != _active.TaskId) return;
        string status = stage switch
        {
            P2TaskStage.Completed => "completed",
            P2TaskStage.Cancelled => "cancelled",
            P2TaskStage.Failed => "failed",
            P2TaskStage.Holding or P2TaskStage.Waiting or P2TaskStage.Opening or P2TaskStage.Suspended => "waiting",
            _ => "moving"
        };
        _active.Set(status, message);
        if (stage is P2TaskStage.Completed or P2TaskStage.Cancelled or P2TaskStage.Failed) _active = null;
    }

    private bool Available(CompanionInteractable2D target) =>
        Valid(target) && target.IsInGroup(CompanionInteractable2D.Group)
        && RoomScope2D.TryResolve(target, out var room) && room == _room
        && (target is not CompanionChestTarget || Valid(_tasks!.Carrier))
        && _tasks!.CanTarget(target, room);

    private IEnumerable<CompanionInteractable2D> Targets() =>
        GetTree().GetNodesInGroup(CompanionInteractable2D.Group).OfType<CompanionInteractable2D>().Where(Available);

    private static string ActionName(P2TaskKind kind) => kind switch
    {
        P2TaskKind.MoveTo => "move_to",
        P2TaskKind.HoldPosition => "hold_position",
        P2TaskKind.Interact => "interact",
        P2TaskKind.HoldInteract => "hold_interact",
        P2TaskKind.OpenChest => "open_chest",
        _ => ""
    };

    private object Observe()
    {
        var room = _room!;
        var tasks = _tasks!;
        var bounds = room.Bounds;
        return new
        {
            ok = true, session = SessionId, room = RoomId, version = ContextVersion,
            sample_ms = Time.GetTicksMsec(),
            bounds = new[] { bounds.Position.X, bounds.Position.Y, bounds.Size.X, bounds.Size.Y },
            player = XY(room.ToLocal(_player!.GlobalPosition)), yui = XY(room.ToLocal(Companion!.GlobalPosition)),
            can_command = tasks.CanCommand,
            targets = Targets().Select(t => new { id = Id(t), action = ActionName(t.Kind), point = XY(room.ToLocal(t.Point)) }),
            task = tasks.Active ? new
            {
                id = ActiveId, action = ActionName(tasks.Kind), source = tasks.Source.ToString().ToLowerInvariant(),
                stage = tasks.Stage.ToString().ToLowerInvariant(), status = _active?.Status
            } : null,
            pending = PendingId,
            hazards = ObserveHazards?.Invoke(room)
        };
    }

    public bool SimulateMove(Vector2 worldPoint, bool dispatch)
    {
        if (!RefreshContext() || !worldPoint.IsFinite()) return false;
        var request = JsonSerializer.Serialize(new
        {
            op = "kuro_task", session = SessionId, room = RoomId, version = ContextVersion,
            id = Guid.NewGuid().ToString("N"), intent = dispatch ? "dispatch" : "autonomous",
            action = "move_to", point = XY(_room!.ToLocal(worldPoint))
        });
        using var response = JsonDocument.Parse(HandleJson(request));
        return response.RootElement.GetProperty("ok").GetBoolean();
    }

    // 只读取白名单字段。网络消息中的 confirmed、source 等声明均不提供授权。
    public string HandleJson(string json)
    {
        object reply;
        if (string.IsNullOrEmpty(json) || json.Length > 8192) reply = Error("invalid_message");
        else
        {
            try
            {
                using var document = JsonDocument.Parse(json, new JsonDocumentOptions { MaxDepth = 8 });
                reply = Handle(document.RootElement);
            }
            catch (JsonException) { reply = Error("invalid_json"); }
        }
        return LastResponse = JsonSerializer.Serialize(reply);
    }

    private static object Error(string reason, string id = "") => new { ok = false, id, status = "failed", reason };
    private static string Read(JsonElement root, string key) =>
        root.TryGetProperty(key, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString()! : "";

    private object Handle(JsonElement root)
    {
        if (root.ValueKind != JsonValueKind.Object) return Error("invalid_message");
        if (!RefreshContext()) return Error("room_unavailable");
        string op = Read(root, "op");
        if (op == "kuro_observe") return Observe();
        if (op is not ("kuro_task" or "kuro_status")) return Error("unknown_operation");
        string id = Read(root, "id");
        if (id.Length is 0 or > 96 || !id.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_' or '.' or ':'))
            return Error("invalid_id");
        if (Read(root, "session") != SessionId || Read(root, "room") != RoomId
            || !root.TryGetProperty("version", out var version) || version.ValueKind != JsonValueKind.Number
            || !version.TryGetInt32(out int number) || number != ContextVersion)
            return Error("stale_context", id);
        if (_results.TryGetValue(id, out var previous)) return previous.Response;
        if (op == "kuro_status") return Error("unknown_request", id);
        if (_results.Count >= MaxRequestsPerContext) return Error("request_limit", id);
        var result = new Result(id);
        _results.Add(id, result);
        if (Propose(root, result) is { } error) result.Set("failed", error);
        return result.Response;
    }

    private string? Propose(JsonElement root, Result result)
    {
        string intent = Read(root, "intent"), action = Read(root, "action");
        if (intent is not ("autonomous" or "dispatch") || intent == "autonomous" && action != "move_to")
            return "invalid_intent";
        if (_pending != null) return "approval_busy";
        if (!_tasks!.CanCommand) return "cannot_command";
        var room = _room!;
        CompanionInteractable2D? target = null;
        Vector2 local;
        P2TaskKind kind;
        if (action is "move_to" or "hold_position")
        {
            if (root.TryGetProperty("target", out _) || !root.TryGetProperty("point", out var point)
                || point.ValueKind != JsonValueKind.Array || point.GetArrayLength() != 2
                || point[0].ValueKind != JsonValueKind.Number || point[1].ValueKind != JsonValueKind.Number
                || !point[0].TryGetSingle(out float x) || !point[1].TryGetSingle(out float y))
                return "invalid_point";
            local = new Vector2(x, y);
            if (!local.IsFinite() || !room.Contains(room.ToGlobal(local))) return "outside_room";
            kind = action == "move_to" ? P2TaskKind.MoveTo : P2TaskKind.HoldPosition;
        }
        else
        {
            if (action is not ("interact" or "hold_interact" or "open_chest") || root.TryGetProperty("point", out _))
                return "invalid_action";
            string targetId = Read(root, "target");
            target = Targets().FirstOrDefault(t => Id(t) == targetId);
            if (target == null || ActionName(target.Kind) != action) return "target_unavailable";
            kind = target.Kind;
            local = room.ToLocal(target.Point);
        }
        if (intent == "autonomous")
        {
            Submit(result, P2MovementIntent.Autonomous, kind, local, null);
            return null;
        }
        string verb = kind switch
        {
            P2TaskKind.MoveTo => "前往",
            P2TaskKind.HoldPosition => "驻守",
            P2TaskKind.OpenChest => "代开宝箱",
            P2TaskKind.HoldInteract => "持续操作机关",
            _ => "操作机关"
        };
        _pending = new Pending(result, kind, local, target, (target as CompanionChestTarget)?.Window,
            Time.GetTicksMsec() + (ulong)(ApprovalSeconds * 1000), $"{verb} ({local.X:F0}, {local.Y:F0})");
        return null;
    }
}
