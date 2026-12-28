using Godot;
using Kuros.Companions;
using Kuros.Environments;
using Kuros.Scenes;
using Kuros.Systems.Puzzles;
using System;
using System.Linq;

namespace Kuros.Tests;

// 红灯房的附加工具。离开该房型就撤销连接和指令上下文。
public partial class ChallengeRoomPreview
{
    internal SearchlightAlarm Alarm => ((SearchlightRoom)Trial.Room).Alarm;
    internal Button InkToggle { get; private set; } = null!;
    private bool? _inkOverride;
    private Button _link = null!, _confirm = null!, _reject = null!;
    private Node2D _overlay = null!;
    private string _feedback = "", _shownRequest = "";
    private bool _dispatch;
    private float _feedbackSeconds;
    private Vector2 _previousPosition;
    private readonly System.Collections.Generic.Queue<Vector2> _trail = new();

    private void BindLights()
    {
        Bridge.Companion = Companion;
        Bridge.Scope = Alarm.Scope;
        Bridge.ObserveHazards = Observe;
        if (GetTree().CurrentScene == this) GD.Seed(unchecked((ulong)SearchlightSeed));
        if (Entrance != null)
        {
            Player.GlobalPosition = Entrance.GlobalPosition;
            Companion.SnapToPlayer();
        }
        _confirm.Visible = _reject.Visible = false;
        _feedbackSeconds = 0;
        _shownRequest = "";
        _previousPosition = Companion.GlobalPosition;
        _overlay.Visible = true;
        _overlay.QueueRedraw();
        var choice = ((SearchlightRoom)Trial.Room).Selection;
        if (choice == null) { Details.Text = "配置无效，请检查输出"; return; }
        int count = Alarm.Beams.Count(b => b.Enabled);
        float speed = choice.GetValue(PuzzleVariable.LightSpeedScale, 1f);
        float radius = choice.GetValue(PuzzleVariable.LightRadiusScale, 1f);
        Details.Text = $"{count} 盏   ·   速度 ×{speed:0.##}   ·   半径 ×{radius:0.##}";
    }

    private void UnbindLights(bool leaveRoom)
    {
        if (leaveRoom) Socket.StopListening();
        Bridge.InvalidateContext();
        Bridge.ObserveHazards = null;
        Bridge.Companion = null;
        Bridge.Scope = null;
        _overlay.Visible = false;
        _trail.Clear();
    }

    private void SetInk(bool enabled)
    {
        _inkOverride = enabled;
        foreach (var beam in Alarm.Beams) beam.HandDrawn = enabled;
        InkToggle.Text = enabled ? "描边 · 手绘" : "描边 · 平滑";
    }

    private object? Observe(RoomScope2D room)
    {
        if (!IsInstanceValid(Alarm) || Alarm.Scope != room) return null;
        float[] Point(Vector2 world) { var p = room.ToLocal(world); return [p.X, p.Y]; }
        return new
        {
            active = Alarm.Active, completed = Alarm.Completed, alarm_seconds = Alarm.Remaining,
            spots = Alarm.Beams.Where(b => Alarm.Active && IsInstanceValid(b) && b.Enabled && b.IsVisibleInTree() && b.CanProcess())
                .Select(b => new {
                    center = Point(b.SpotGlobalPosition),
                    start = Point(b.GlobalPosition),
                    end = Point(b.ToGlobal(b.TravelOffset)),
                    axis_x = Point(b.SpotGlobalPosition + b.GlobalTransform.X * b.SpotRadii.X),
                    axis_y = Point(b.SpotGlobalPosition + b.GlobalTransform.Y * b.SpotRadii.Y)
                }).ToArray(),
            avoid = Companion.ActiveRoamExclusions.Where(z => z.IsActive)
                .Select(z => Corners(z).Select(Point).ToArray()).ToArray()
        };
    }

    private static Vector2[] Corners(RoamExclusion2D area)
    {
        var h = area.Size / 2;
        return [area.ToGlobal(-h), area.ToGlobal(new(h.X, -h.Y)), area.ToGlobal(h), area.ToGlobal(new(-h.X, h.Y))];
    }

    private void DrawPaths()
    {
        if (!ShowSweeps || Trial.Room is not SearchlightRoom) return;
        foreach (var zone in Companion.ActiveRoamExclusions)
        {
            var poly = Corners(zone).Select(_overlay.ToLocal).ToArray();
            _overlay.DrawColoredPolygon(poly, new Color(1,.33f,.06f,.15f));
            _overlay.DrawPolyline([..poly, poly[0]], new Color("ffac64"), 4, true);
        }
        if (_trail.Count > 1)
            _overlay.DrawPolyline(_trail.Select(_overlay.ToLocal).ToArray(), new Color("9cf2ff99"), 6, true);
        var from = _overlay.ToLocal(Companion.GlobalPosition);
        foreach (var target in Companion.RoamPath)
        {
            var to = _overlay.ToLocal(target);
            _overlay.DrawDashedLine(from, to, new Color("81ffc1"), 6, 20);
            _overlay.DrawCircle(to, 12, new Color("81ffc1"));
            from = to;
        }
    }

    private void Feedback(string text) { _feedback = text; _feedbackSeconds = 3; }

    private void BuildLightTools()
    {
        _overlay = new Node2D { ZIndex = 15, Visible = false };
        AddChild(_overlay);
        _overlay.Draw += DrawPaths;
        Picker.Pressed += () =>
        {
            Picker.Visible = false;
            Feedback(Bridge.SimulateMove(GetGlobalMousePosition(), _dispatch)
                ? (_dispatch ? "请确认派遣目标" : "自主移动已接收") : "未接令，请检查路径、当前任务和房间范围");
        };
        Button Add(string title, Action click)
        {
            var button = new Button { Text = title, FocusMode = Control.FocusModeEnum.None };
            LightTools.AddChild(button);
            button.Pressed += click;
            return button;
        }
        void Aim(bool dispatch)
        {
            Picker.Visible = !Picker.Visible || dispatch != _dispatch;
            _dispatch = dispatch;
        }
        _confirm = Add("允许", () => Feedback(Bridge.ApprovePending(_shownRequest) ? "已派遣" : "请求已失效"));
        _reject = Add("拒绝", () => Bridge.CancelRequest(_shownRequest));
        Add("巡扫范围", () => { ShowSweeps = !ShowSweeps; _overlay.QueueRedraw(); });
        InkToggle = Add("描边 · 手绘", () => SetInk(!(_inkOverride ?? true)));
        Add("模拟闲逛", () => Aim(false));
        Add("模拟派遣", () => Aim(true));
        Add("召回", () => { Picker.Visible = false; Companion.Tasks?.TryCommand(P2TaskKind.Recall); });
        _link = Add("连接 NEKO", () =>
        {
            if (Socket.Listening) Socket.StopListening();
            else if (Socket.StartListening() != Error.Ok) Feedback("本机端口不可用");
        });
    }

    private void UpdateLights(double delta)
    {
        if (ShowSweeps)
        {
            if (_previousPosition.DistanceTo(Companion.GlobalPosition) > 8)
            {
                _trail.Enqueue(_previousPosition = Companion.GlobalPosition);
                if (_trail.Count > 50) _trail.Dequeue();
            }
            _overlay.QueueRedraw();
        }
        else _trail.Clear();
        if (!ShowControls) return;
        Status.Text = Alarm.Completed ? "开箱成功 · 已停机" : Alarm.IsAlarming ? $"警报 {Alarm.Remaining:F1}s" : "巡逻中";
        Status.Modulate = new Color(Alarm.IsAlarming ? "ff795f" : "89f6ce");
        _feedbackSeconds -= (float)delta;
        _shownRequest = Bridge.PendingId;
        _confirm.Visible = _reject.Visible = _shownRequest != "";
        Hint.Text = _shownRequest != "" ? Bridge.PendingDescription : Picker.Visible
            ? "点击地面指定位置，再按原按钮取消" : _feedbackSeconds > 0 ? _feedback :
            Socket.Listening && !Socket.Paired ? $"本机端口 {Socket.Port}   配对码 {Socket.PairCode}" :
            ShowSweeps ? "橙色为巡扫区，绿线为计划路线，蓝线为足迹" : _instruction;
        _link.Text = Socket.Paired ? "断开 NEKO" : Socket.Listening ? "停止配对" : "连接 NEKO";
    }
}
