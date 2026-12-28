using Godot;
using System.Collections.Generic;
using System.Linq;
using Kuros.Core;
using Kuros.Core.Interactions;
using Kuros.Items.World;
using Kuros.Scenes;
using Kuros.Systems.InputTracking;
using Kuros.UI;

namespace Kuros.Companions;

/// <summary>按下时锁定对象与落点，松开时只提交一次。菜单只接收方向，不占用角色移动键。</summary>
[GlobalClass]
public partial class P2CommandController : CanvasLayer
{
    [Export] public P2CompanionController Companion { get; set; } = null!;
    [Export] public P2SupportExecutor? Skills { get; set; }
    [Export] public string ActionName { get; set; } = InputActions.CompanionCommand;
    /// <summary>前往到点后允许原地自动支援。挑战箱确认等专用驻留不使用这项授权。</summary>
    [Export] public bool AllowStandbySupport { get; set; } = true;
    [Export(PropertyHint.Range, "0.1,1.5,0.05")] public float LongPressSeconds { get; set; } = 0.35f;
    [Export(PropertyHint.Range, "1,100,1")] public float CancelRadiusPixels { get; set; } = 32;
    [Export] public Color SelectionColor { get; set; } = new("ffe084");

    /// <summary>可选的虚拟指针，使用视口坐标。未提供时读取鼠标，选取和移动落点使用同一次采样。</summary>
    public Vector2? VirtualCursor { get; set; }

    [ExportGroup("Presentation")]
    [Export] public Control Menu { get; set; } = null!;
    [Export] public InteractionKeyHint? KeyHint { get; set; }
    [Export] public P2CommandMarker? Marker { get; set; }
    [Export] public Label Recall { get; set; } = null!;
    [Export] public Label Move { get; set; } = null!;
    [Export] public Label Skill { get; set; } = null!;

    private readonly InputHoldTracker _press = new();
    private P2TaskController _tasks = null!;
    [Export] public float WheelRadius { get; set; } = 168;
    [Export] public float PointerGain { get; set; } = 1;
    [Export] public float SwitchHintSeconds { get; set; } = .8f;
    [Export(PropertyHint.Range, "0,400,1,or_greater")] public float SwitchHintGap { get; set; } = 64;
    [Export] public float DefaultTargetRadius { get; set; } = 72;
    [Export] public Color WheelBackground { get; set; } = new("181829");
    [Export] public Color WheelSegment { get; set; } = new("383951");
    [Export] public Color HoverTint { get; set; } = new("45ee9d");
    [Export(PropertyHint.Range, "2,10,0.5")] public float DefaultDotRadius { get; set; } = 5;
    [Export(PropertyHint.Range, "0,16,0.5")] public float DefaultDotGap { get; set; } = 4;
    [Export] public Label Notice { get; set; } = null!;
    private readonly List<Label> _options = new();
    private readonly List<Label> _skillLabels = new();
    private readonly Dictionary<Label,P2SupportSkillDefinition> _skills = new();
    private Node2D? _target;
    private bool _refresh;
    private RoomScope2D? _room;
    private Vector2 _point, _origin, _offset;
    private bool _pending, _captured;
    private Input.MouseModeEnum _previousMode;
    private long _lastOrderId;
    private Label? _hover;
    private float _hintTime;
    private bool _recall;
    private P2SupportSkillDefinition? _selectedSkill;
    private Node? _highlightReceiver;
    private static readonly Dictionary<Viewport, P2CommandController> Captures = new();

    internal static Vector2 AimWorld(Node2D player) =>
        Captures.TryGetValue(player.GetViewport(), out var wheel) && wheel.Companion.Player == player
            ? player.GetCanvasTransform().AffineInverse() * wheel._origin : player.GetGlobalMousePosition();

    public override void _Ready()
    {
        ProcessMode = ProcessModeEnum.Always;
        Menu.Hide();
        Notice.Hide();
        Skill.Hide();
        if (!IsInstanceValid(Companion) || Companion.Tasks == null || !InputMap.HasAction(ActionName))
        {
            SetProcess(false);
            return;
        }
        _tasks = Companion.Tasks;
        _tasks.TaskChanged += OnTaskChanged;
        _skillLabels.Add(Skill);
        _press.Register(ActionName, LongPressSeconds);
        if (KeyHint != null) KeyHint.ActionName = ActionName;
        Menu.Draw += DrawWheel;
        PrepareChallengeBubble();
    }

    public override void _ExitTree()
    {
        ResetGesture();
        EndChallengePrompt();
        if (IsInstanceValid(_tasks)) _tasks.TaskChanged -= OnTaskChanged;
    }

    public override void _Notification(int what)
    {
        if (what == NotificationApplicationFocusOut && _pending) ResetGesture();
    }

    public override void _Input(InputEvent e)
    {
        if (_captured && e is InputEventMouseMotion motion)
        {
            _offset += motion.Relative * PointerGain;
            GetViewport().SetInputAsHandled();
        }
    }

    public override void _Process(double delta)
    {
        if (Notice.Visible && (_hintTime -= (float)delta) <= 0) Notice.Hide();
        var viewport = GetViewport();
        if (!IsInstanceValid(_tasks) || !_tasks.CanCommand || viewport.GuiGetFocusOwner() is LineEdit or TextEdit
            || !RoomScope2D.TryResolve(Companion.Player!, out var room) || (_pending && room != _room))
        {
            ResetGesture();
            EndChallengePrompt();
            return;
        }
        UpdateChallengePrompt(room);
        if (_selectedSkill != null && !Equipped(_selectedSkill)) _selectedSkill = null;
        var mouse = VirtualCursor ?? viewport.GetMousePosition();
        if (!_pending)
        {
            var pointed = PickTarget(mouse, room);
            SetHighlight(pointed);
            if (!Input.IsActionJustPressed(ActionName)) return;
            _pending = true;
            _room = room;
            _point = Companion.GetCanvasTransform().AffineInverse() * mouse;
            _target = pointed;
            _refresh = _target is CompanionChestTarget chest && CanRefresh(chest);
        }
        _press.Process((float)delta);
        if (_press.WasLongPressTriggered(ActionName)) OpenWheel(mouse);
        if (Menu.Visible)
        {
            if (VirtualCursor.HasValue) _offset = (mouse - _origin) * PointerGain;
            _hover = SelectOption(_offset);
            Menu.QueueRedraw();
        }
        if (!Input.IsActionJustReleased(ActionName))
        {
            if (!Input.IsActionPressed(ActionName)) ResetGesture();
            return;
        }
        if (Menu.Visible)
        {
            if (_hover != null && (!_skills.TryGetValue(_hover,out var selected) || Equipped(selected)))
            {
                _recall = _hover == Recall;
                _selectedSkill = _skills.GetValueOrDefault(_hover);
                Notice.Text = _hover.Text;
                Notice.Size = Notice.GetCombinedMinimumSize().Max(new Vector2(150,44));
                // 给实际落点指示器留出空间，靠近上边缘时改在下方提示。
                float top = _origin.Y - SwitchHintGap - Notice.Size.Y;
                Notice.Position = new Vector2(_origin.X - Notice.Size.X / 2, top < 0 ? _origin.Y + SwitchHintGap : top).Clamp(Vector2.Zero,
                    (viewport.GetVisibleRect().Size - Notice.Size).Max(Vector2.Zero));
                _hintTime = SwitchHintSeconds;
                Notice.Show();
                // 明确选择扇区时执行该指令，不能被按下时指向的交互物截走。
                if (!DispatchSelected()) Speak("order_failed");
            }
        }
        else if (!DispatchTap()) Speak("order_failed");
        ResetGesture(clearHighlight: Menu.Visible);
    }

    private bool Equipped(P2SupportSkillDefinition skill) => WorldInteractionFocus.Valid(Skills)
        && Skills!.Actor == Companion && Enumerable.Range(0,Skills.AvailableSlots).Any(i=>Skills.GetSlot(i)==skill);

    private bool DispatchTap()
    {
        if (Companion.Flight is { Airborne: true } flight)
        {
            flight.RequestLanding();
            return true;
        }
        if (_target != null)
        {
            if (!WorldInteractionFocus.Valid(_target)) return false;
            if (_refresh) return _target is CompanionChestTarget box && CanRefresh(box) && SendToChest(box);
            if (!_tasks.CanTarget(_target,_room)) return false;
            return _tasks.TryCommand(_target is CompanionInteractable2D use ? use.Kind : P2TaskKind.Carry, target:_target);
        }
        return DispatchSelected();
    }

    private bool DispatchSelected()
    {
        if (_selectedSkill == null)
            return _recall ? _tasks.TryCommand(P2TaskKind.Recall)
                : _tasks.TryCommand(P2TaskKind.HoldPosition, _point, allowStandbySupport: AllowStandbySupport);
        var choice = Skills!.ManualChoices(_point).FirstOrDefault(c=>c.Skill==_selectedSkill && c.Confirm==null);
        return choice != null && Skills.TryManual(choice);
    }

    private Vector2 Direction(int i) => Vector2.Up.Rotated(Mathf.Tau * i / _options.Count);
    private void OpenWheel(Vector2 mouse)
    {
        _origin = mouse;
        _offset = Vector2.Zero;
        SetHighlight(null);
        Notice.Hide();
        _options.Clear();
        _options.Add(Move);
        _options.Add(Recall);
        _skills.Clear();
        foreach (var label in _skillLabels) label.Hide();
        if (WorldInteractionFocus.Valid(Skills) && Skills!.Actor == Companion)
            for (int i = 0; i < Skills.AvailableSlots; i++)
            {
                if (Skills.GetSlot(i) is not { ShowInCommandWheel:true, Handler: { AutomaticOnly: false } } skill) continue;
                if (_skills.Count >= _skillLabels.Count)
                {
                    var copy = (Label)Skill.Duplicate();
                    Menu.AddChild(copy);
                    _skillLabels.Add(copy);
                }
                var label = _skillLabels[_skills.Count];
                label.Text = skill.DisplayName;
                label.Show();
                _options.Add(label);
                _skills.Add(label,skill);
            }
        var extent = GetViewport().GetVisibleRect().Size;
        float radius = Mathf.Min(WheelRadius,Mathf.Min(extent.X,extent.Y)/2);
        Menu.Size = Vector2.One * radius * 2;
        Menu.Position = (mouse - Menu.Size / 2).Clamp(Vector2.Zero, (extent - Menu.Size).Max(Vector2.Zero));
        if (KeyHint != null) KeyHint.Position = Menu.Size/2 - KeyHint.Size/2;
        for (int i=0;i<_options.Count;i++)
        {
            var label = _options[i];
            label.Size = new Vector2(radius*.69f,44);
            label.Position = Menu.Size/2 + Direction(i)*radius*.65f - label.Size/2;
        }
        Menu.Show();
        Captures[GetViewport()] = this;
        if (!VirtualCursor.HasValue)
        {
            _previousMode = Input.MouseMode;
            _captured = true;
            Input.MouseMode = Input.MouseModeEnum.Captured;
        }
    }

    private Label? SelectOption(Vector2 offset)
    {
        if (offset.Length() <= CancelRadiusPixels) return null;
        int index = Mathf.RoundToInt(Vector2.Up.AngleTo(offset) * _options.Count / Mathf.Tau);
        return _options[Mathf.PosMod(index,_options.Count)];
    }

    internal Vector2? DefaultDotCenter
    {
        get
        {
            var label = _selectedSkill == null ? (_recall ? Recall : Move)
                : _options.FirstOrDefault(option => _skills.GetValueOrDefault(option) == _selectedSkill);
            if (label == null || !label.Visible) return null;
            var rect = label.GetRect();
            return new Vector2(rect.GetCenter().X, rect.Position.Y - DefaultDotGap - DefaultDotRadius - 2);
        }
    }

    private void DrawWheel()
    {
        if (_options.Count == 0) return;
        var center = Menu.Size/2;
        float radius = center.X;
        float step = Mathf.Tau / _options.Count;
        Menu.DrawCircle(center,radius,WheelBackground);
        for (int i=0;i<_options.Count;i++)
        {
            var label = _options[i];
            float angle = Direction(i).Angle();
            Menu.DrawArc(center,radius*.64f, angle-step/2+.018f, angle+step/2-.018f,
                64,label==_hover ? SelectionColor : WheelSegment,radius*.65f,true);
            label.Modulate = label==_hover ? SelectionColor : Colors.White;
        }
        Menu.DrawArc(center,radius*.32f,0,Mathf.Tau,64,Colors.White,2,true);
        if (_hover!=null) Menu.DrawCircle(center+_offset.Normalized()*radius*.32f,6,SelectionColor);
        if (DefaultDotCenter is { } dot)
        {
            Menu.DrawCircle(dot, DefaultDotRadius + 2, WheelBackground, true, -1, true);
            Menu.DrawCircle(dot, DefaultDotRadius, HoverTint, true, -1, true);
        }
    }

    private void SetHighlight(Node2D? target)
    {
        var receiver = target is CompanionInteractable2D handle ? handle.HighlightReceiver : target;
        if (!WorldInteractionFocus.Valid(receiver)) receiver = null;
        if (ReferenceEquals(_highlightReceiver, receiver)) return;
        if (IsInstanceValid(_highlightReceiver) && _highlightReceiver is ICommandHighlight old)
            old.SetCommandHighlighted(false);
        _highlightReceiver = receiver;
        if (receiver is ICommandHighlight next)
            next.SetCommandHighlighted(true);
    }

    private static Vector2 HighlightPoint(Node2D node) => node is ICompanionCarryable cargo
        ? node.GetCanvasTransform()*cargo.CarryPoint : node.GetGlobalTransformWithCanvas().Origin;

    private Node2D? PickTarget(Vector2 cursor, RoomScope2D? room)
    {
        Node2D? closest = null;
        float distance = float.PositiveInfinity;
        foreach (var group in new[] { CompanionInteractable2D.Group, "world_items" })
            foreach (var entry in GetTree().GetNodesInGroup(group))
            {
                if (entry is not Node2D node || node is not (CompanionInteractable2D or ICompanionCarryable)
                    || node.GetViewport()!=GetViewport()) continue;
                if (node is ICompanionCarryable { CanCompanionCarry:false }) continue;
                var world = node.GetCanvasTransform().AffineInverse()*cursor;
                if (node is ICompanionCarryable { CommandArea: { } area })
                {
                    if (!WorldActionInteractable.ContainsPoint(area,world)) continue;
                }
                else if (node is WorldActionInteractable source)
                {
                    if (!source.ContainsInteractionPoint(world)) continue;
                }
                else
                {
                    float radius = node is CompanionInteractable2D { AimRadius: > 0 } use ? use.AimRadius : DefaultTargetRadius;
                    if (node.ToLocal(world).LengthSquared()>radius*radius) continue;
                }
                if (!_tasks.CanTarget(node, room) && !(node is CompanionChestTarget chest && InsideRoom(chest,room) && CanRefresh(chest))) continue;
                float d = HighlightPoint(node).DistanceSquaredTo(cursor);
                if (d >= distance) continue;
                closest = node;
                distance = d;
            }
        return closest;
    }

    private void ResetGesture(bool clearHighlight = true)
    {
        if (_pending && Captures.GetValueOrDefault(GetViewport())==this) Captures.Remove(GetViewport());
        if (_captured)
        {
            _captured = false;
            Input.MouseMode = _previousMode;
            GetViewport().WarpMouse(_origin);
        }
        if (clearHighlight) SetHighlight(null);
        _press.ResetTransientState();
        _pending = false;
        Menu.Hide();
        _target = null;
        _room = null;
        _hover = null;
    }

    private void OnTaskChanged(long id, P2TaskKind kind, P2TaskStage stage, string message)
    {
        if (_box != null && (id != _boxOrder || !_tasks.Active || stage == P2TaskStage.Suspended))
            EndChallengePrompt();
        if (_tasks.Source != P2TaskSource.Player || !IsInsideTree()) return;
        if (stage == P2TaskStage.Accepted && id != _lastOrderId)
        {
            _lastOrderId = id;
            if (WorldInteractionFocus.Valid(Marker))
            {
                if (kind == P2TaskKind.Recall) Marker!.Clear();
                else Marker!.Pulse(_tasks.OrderPosition);
            }
            var hint = _tasks.OrderHint;
            Speak(!string.IsNullOrWhiteSpace(hint) ? hint : kind switch
            {
                P2TaskKind.Recall => "order_recall",
                P2TaskKind.MoveTo => "order_move",
                P2TaskKind.HoldPosition => "order_stay",
                P2TaskKind.OpenChest => "order_chest",
                P2TaskKind.Carry => "order_fetch",
                _ => "order_use"
            });
        }
        else if (stage is P2TaskStage.Cancelled or P2TaskStage.Suspended or P2TaskStage.Failed)
        {
            if (WorldInteractionFocus.Valid(Marker)) Marker!.Clear();
            if (stage == P2TaskStage.Failed) Speak("order_failed");
        }
        else if (stage == P2TaskStage.Waiting) Speak("order_wait_unlock");
        else if (stage == P2TaskStage.Completed && kind == P2TaskKind.Carry) Speak("order_delivered");
    }

    private void Speak(string label)
    {
        if (WorldInteractionFocus.Valid(Companion.Dialogue) && Companion.IsVisibleInTree()
            && Companion.Player is { IsDeadOrDying: false, IsDowned: false } && !WorldInteractionFocus.Suspended(this))
            Companion.Dialogue!.PushHintUrgent(label);
    }
}
