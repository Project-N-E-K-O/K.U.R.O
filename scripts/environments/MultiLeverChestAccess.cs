using Godot;
using Kuros.Audio;
using Kuros.Core;
using Kuros.Core.Interactions;
using Kuros.Scenes;
using System.Collections.Generic;

namespace Kuros.Environments;

/// <summary>所有指定拉杆同时有效才放行。每次全开只消费一轮委托，补满单根杆不会刷新委托。</summary>
[GlobalClass]
public partial class MultiLeverChestAccess : ChestAccessPolicy
{
    [Export] public RoomScope2D? Scope { get; set; }
    /// <summary>使用装配方提供的房间范围。未启用时仍要求显式指定 Scope。</summary>
    [Export] public bool UseOwningRoomScope { get; set; }
    /// <summary>只填写本次布局所需的拉杆。缺失、重复或停用的引用不能降级成更少的条件。</summary>
    [Export] public Godot.Collections.Array<ReboundLever> Levers { get; set; } = new();
    private readonly List<ReboundLever> _bound = new();
    private RoomScope2D? _boundScope;
    private RewardChest? _chest;
    private bool _validLayout, _available, _open, _retired;
    private long _ticket = 1;
    private int _openCount;
    private ReboundLever? _urgent;

    public long Cycle { get; private set; }
    public bool WindowOpen { get { Refresh(); return _open; } }
    public int OpenCount { get { Refresh(); return _openCount; } }
    public ReboundLever? UrgentLever { get { Refresh(); return _urgent; } }
    public override long? CompanionWindow { get { Refresh(); return _available ? _ticket : null; } }

    public override void _EnterTree()
    {
        _chest = GetParent() as RewardChest;
        // 只接受包含本箱的祖先房间，不能按世界坐标借用另一实例的范围。
        if (UseOwningRoomScope)
            Scope = _chest != null && RoomScope2D.TryResolveMember(_chest, out var room)
                && room != null && room.GetParent().IsAncestorOf(_chest) ? room : null;
        if (_chest != null) _chest.OpeningStarted += OnOpening;
        Bind();
    }

    public override void _ExitTree()
    {
        Unbind();
        if (IsInstanceValid(_chest)) _chest!.OpeningStarted -= OnOpening;
        _chest = null;
        if (UseOwningRoomScope) Scope = null;
    }

    private bool SameLayout()
    {
        if (Levers == null) return _bound.Count == 0 && _boundScope == Scope;
        if (_boundScope != Scope || _bound.Count != Levers.Count) return false;
        for (int i = 0; i < _bound.Count; i++)
            if (_bound[i] != Levers[i]) return false;
        return true;
    }

    private void Bind()
    {
        _boundScope = Scope;
        if (Levers == null || Levers.Count == 0) return;
        _validLayout = true;
        foreach (var lever in Levers)
        {
            if (!IsInstanceValid(lever) || _bound.Contains(lever)) _validLayout = false;
            _bound.Add(lever);
        }
        // 配置错误时不重复连接同一个 Godot 信号。
        if (!_validLayout) return;
        foreach (var lever in _bound)
        {
            lever.WindowFeedback += OnLeverChanged;
            lever.TreeExiting += Invalidate;
        }
    }

    private void Unbind()
    {
        Invalidate();
        if (_validLayout)
        {
            foreach (var lever in _bound)
            {
                if (!IsInstanceValid(lever)) continue;
                lever.WindowFeedback -= OnLeverChanged;
                lever.TreeExiting -= Invalidate;
            }
        }
        _validLayout = false;
        _bound.Clear();
        _boundScope = null;
    }

    private void Invalidate()
    {
        // 连下一轮都不能再等的情况（换布局、成员离房或失效）也废弃尚未兑现的委托。
        if (_available) _ticket++;
        _open = _available = false;
        _openCount = 0;
        _urgent = null;
    }

    private bool InRoom(Node2D? node) => WorldInteractionFocus.Valid(node) && node!.GetWorld2D() == Scope!.GetWorld2D()
        && Scope.Contains(node.GlobalPosition);

    private bool Member(Node2D? node) => InRoom(node) && Scope!.GetParent().IsAncestorOf(node)
        && node!.IsVisibleInTree() && node.CanProcess();

    // 事件捕获同帧回正又重新压下的边沿。读取时再检查引用与当前状态，避免使用上帧缓存放行。
    private void OnLeverChanged(bool _) => Refresh();
    public override void _Process(double delta) => Refresh();

    private void Refresh()
    {
        if (_retired) return;
        if (!WorldInteractionFocus.Valid(this)) { Invalidate(); return; }
        if (GetTree().Paused) return;
        if (!SameLayout()) { Unbind(); Bind(); }
        if (!_validLayout || !WorldInteractionFocus.Valid(Scope) || !Member(_chest)
            || _chest!.AccessPolicy != this || !_chest.IsEnabled || _chest.IsUnlocked
            || _chest.IsOpened || _chest.IsOpening || !CanProcess())
        {
            Invalidate();
            return;
        }
        _urgent = null;
        _openCount = 0;
        foreach (var lever in _bound)
        {
            if (!Member(lever) || !lever.IsEnabled || !lever.IsProcessing())
            {
                Invalidate();
                return;
            }
            if (!lever.WindowOpen) continue;
            _openCount++;
            if (!lever.Held && (_urgent == null || lever.Remaining < _urgent.Remaining)) _urgent = lever;
        }
        _available = true;
        bool allOpen = _openCount == _bound.Count;
        if (allOpen == _open) return;
        _open = allOpen;
        if (_open) Cycle++;
        else _ticket++;
        if (AudioManager.Instance is not { } audio || audio.Cooperation is not { } sounds) return;
        var cue = _open ? sounds.ChestReady : sounds.ChestExpire;
        if (cue != null) audio.PlayAt(cue, _chest);
    }

    private void OnOpening(GameActor actor)
    {
        // 开箱受理后即交给宝箱完成动画和掉落重试，撤销持杆任务不会反过来关箱。
        if (_retired || _chest?.AccessPolicy != this || !WorldInteractionFocus.Valid(Scope)) return;
        _retired = true;
        Invalidate();
        foreach (var lever in _bound)
            if (Member(lever)) lever.Retire();
    }

    public override bool CanUnlock(GameActor actor) => WindowOpen && !GetTree().Paused && WorldInteractionFocus.Valid(Scope) && InRoom(actor)
        && !actor.IsDeadOrDying && !actor.IsDowned && RoomScope2D.TryResolveMember(actor, out var room) && room == Scope;
    public override bool CanActivateLocked(GameActor actor) => CanUnlock(actor);
    public override string GetLockedPrompt(GameActor actor) => CanUnlock(actor) ? "[{KEY}]" : "";
    public override void ActivateLocked(GameActor actor)
    {
        if (CanUnlock(actor)) _chest!.TryUnlockAndOpen(actor);
    }
}
