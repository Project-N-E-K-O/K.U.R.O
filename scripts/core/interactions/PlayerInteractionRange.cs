using System.Linq;
using System.Collections.Generic;
using Godot;

namespace Kuros.Core.Interactions;

/// <summary>
/// 一个交互区共用一份玩家实体重叠状态。只检测玩家组的 PhysicsBody2D，
/// 不使用 HitArea、GrabArea 或 AttackArea，也不负责提示、描边和按键消费。
/// </summary>
public partial class PlayerInteractionRange : Node
{
    [Signal] public delegate void RangeChangedEventHandler(bool inside);
    public string PlayerGroup { get; private set; } = "player";
    public bool IsPlayerInRange { get; private set; }
    private Area2D _area = null!;
    private readonly HashSet<Node2D> _players = new();
    private bool _bound;

    /// <summary>同一个 Area、同一个玩家组只建立一个检测器，供所有消费者复用。</summary>
    public static PlayerInteractionRange Attach(Area2D area, string playerGroup = "player")
    {
        foreach (var child in area.GetChildren())
            if (child is PlayerInteractionRange existing && existing.PlayerGroup == playerGroup)
                return existing;
        var range = new PlayerInteractionRange { Name = "PlayerInteractionRange", PlayerGroup = playerGroup };
        area.AddChild(range, forceReadableName: true);
        return range;
    }

    public bool ContainsPlayer(Node2D player) => _players.Contains(player);

    public override void _EnterTree()
    {
        if (GodotObject.IsInstanceValid(_area)) Bind();
    }

    public override void _Ready()
    {
        _area = GetParent<Area2D>();
        SetProcess(false);
        Bind();
    }

    private void Bind()
    {
        if (_bound) return;
        _bound = true;
        _area.BodyEntered += OnBodyEntered;
        _area.BodyExited += OnBodyExited;
        // 支持玩家已在范围内时才创建组件；新实例的首轮重叠仍由物理信号补齐。
        RefreshOverlaps();
        Callable.From(RefreshOverlaps).CallDeferred();
    }

    private void RefreshOverlaps()
    {
        if (!_bound || !IsInsideTree() || !GodotObject.IsInstanceValid(_area)) return;
        var bodies = _area.GetOverlappingBodies();
        foreach (var player in _players.ToArray())
            if (!GodotObject.IsInstanceValid(player) || !bodies.Contains(player)) RemovePlayer(player);
        foreach (var body in bodies) OnBodyEntered(body);
        PublishRange();
    }

    private void OnBodyEntered(Node2D body)
    {
        if (body is not PhysicsBody2D || !body.IsInGroup(PlayerGroup) || !_players.Add(body)) return;
        body.TreeExited += OnPlayerTreeExited;
        PublishRange();
    }

    private void OnBodyExited(Node2D body)
    {
        RemovePlayer(body);
        PublishRange();
    }

    private void RemovePlayer(Node2D body)
    {
        if (_players.Remove(body) && GodotObject.IsInstanceValid(body))
            body.TreeExited -= OnPlayerTreeExited;
    }

    private void OnPlayerTreeExited()
    {
        foreach (var player in _players.ToArray())
            if (!GodotObject.IsInstanceValid(player) || !player.IsInsideTree()) RemovePlayer(player);
        PublishRange();
    }

    private void PublishRange()
    {
        bool inside = _players.Count > 0;
        if (IsPlayerInRange == inside) return;
        IsPlayerInRange = inside;
        EmitSignal(SignalName.RangeChanged, inside);
    }

    public override void _ExitTree()
    {
        if (_bound && GodotObject.IsInstanceValid(_area))
        {
            _area.BodyEntered -= OnBodyEntered;
            _area.BodyExited -= OnBodyExited;
        }
        _bound = false;
        foreach (var player in _players.ToArray()) RemovePlayer(player);
        PublishRange();
    }
}
