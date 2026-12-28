using Godot;
using Kuros.Environments;
using Kuros.Fx;

namespace Kuros.UI;

/// <summary>跟随宝箱或指向屏外宝箱，显示拉杆剩余时间或本房踏板完成度。</summary>
[Tool]
public partial class TimedChestIndicator : EdgeProgressIndicator
{
    [Export] public ChestAccessPolicy? Access { get; set; }
    [Export] public Vector2 ChestOffset { get; set; } = new(84, -68);
    [Export(PropertyHint.Range, "0,3,0.05")] public float ExpirySeconds { get; set; } = 1;
    internal static readonly Color OpenColor = new("57baff");
    internal static readonly Color WarningColor = new("ffdb83");
    internal static readonly Color LockedColor = new("ff7362");
    public enum Sample { Countdown, Unlocked, Locked, Warning }
    private Sample _sample;
    [ExportGroup("Preview")]
    [Export] public Sample EditorSample
    {
        get => _sample;
        set { _sample = value; QueueRedraw(); }
    }
    private double _expiry;
    private bool _active;
    internal bool Preview { get; set; }
    private enum LockState { Locked, Warning, Open }
    private LockState _state;
    internal bool ShowsOpenLock => _state != LockState.Locked;

    private Color StateColor => _state switch
    {
        LockState.Open => OpenColor,
        LockState.Warning => WarningColor,
        _ => LockedColor
    };

    public override void _EnterTree()
    {
        // 编辑器重存场景可能丢失实例上的 Access。只接受所属踏板房指定的宝箱策略。
        if (Engine.IsEditorHint() || Access != null || Owner is not PressurePlateRoom room
            || !IsInstanceValid(room.Chest) || !room.IsAncestorOf(room.Chest)
            || room.Chest.AccessPolicyPath.IsEmpty) return;
        if (room.Chest.GetNodeOrNull<PressurePlateChestAccess>(room.Chest.AccessPolicyPath) is { } policy
            && policy.Room == room && policy.GetParent() == room.Chest)
            Access = policy;
    }

    public override void _ExitTree()
    {
        _active = Preview = false;
        _expiry = 0;
    }

    public override void _Process(double delta)
    {
        if (Engine.IsEditorHint()) return;
        if (IsInstanceValid(Access) && Access is PressurePlateChestAccess plates)
        {
            if (plates.IndicatorTarget() is not { } target)
            {
                _active = false;
                _expiry = 0;
                Hide();
                return;
            }
            if (!UpdateVisibility(plates.Room.LitCount > 0, delta)) return;
            float fraction = (float)plates.Room.LitCount / plates.Room.PlateCount;
            _state = plates.Room.AllLit ? LockState.Open : LockState.Locked;
            Present(target, fraction, StateColor, ChestOffset);
            return;
        }
        var timed = Access as TimedChestAccess;
        if (!_active && _expiry <= 0 && !Preview &&
            (!IsInstanceValid(timed) || !IsInstanceValid(timed!.Lever) || !timed.Lever!.WindowOpen))
        {
            Hide();
            return;
        }
        if (!IsInstanceValid(timed) || !timed!.IsInsideTree() || timed.IsQueuedForDeletion()
            || timed.IndicatorTarget() is not { } chest || timed.Lever is not { } lever)
        {
            _active = false;
            _expiry = 0;
            Hide();
            return;
        }
        if (!UpdateVisibility(lever.WindowOpen, delta)) return;
        bool preview = Preview && _expiry <= 0;
        _state = preview ? LockState.Open : !lever.WindowOpen ? LockState.Locked :
            lever.IsWarning ? LockState.Warning : LockState.Open;
        Present(chest, preview ? .65f : lever.Fraction, StateColor, ChestOffset);
    }

    private bool UpdateVisibility(bool active, double delta)
    {
        if (active)
        {
            _expiry = 0;
            Preview = false;
        }
        else
        {
            _expiry = _active ? ExpirySeconds : Mathf.Max(0, _expiry - delta);
        }
        _active = active;
        if (_active || _expiry > 0 || Preview) return true;
        Hide();
        return false;
    }

    protected override (float Fraction, Color Color) PreviewStyle()
    {
        (float fraction, _state) = _sample switch
        {
            Sample.Locked => (0f, LockState.Locked),
            Sample.Warning => (.125f, LockState.Warning),
            Sample.Unlocked => (1f, LockState.Open),
            _ => (.65f, LockState.Open)
        };
        return (fraction, StateColor);
    }

    protected override void DrawSymbol() => DrawLock(ShowsOpenLock, Background);

    private void DrawLock(bool open, Color ink)
    {
        float k = Stroke;
        // 开锁时保留右侧铰链，把左端提起，给缺口留出清晰的负空间。
        var bow = new Vector2[23];
        bow[0] = new(-8 - k, open ? -8 : 0);
        for (int i = 0; i <= 20; i++)
        {
            float angle = Mathf.Pi + i * Mathf.Pi / 20;
            bow[i + 1] = new Vector2(0, open ? -8 : -5)
                + Vector2.FromAngle(angle) * (8 + k * InkProjection.Drift(angle, 2));
        }
        bow[^1] = new(8 - k, 1);
        DrawPolyline(bow, Accent, 4, true);
        DrawColoredPolygon([
            new(-12, -1), new(-10, -3 - k), new(1, -3 + .6f*k), new(10, -3 - k),
            new(12, -1), new(12 + k, 7), new(12, 12), new(10, 14), new(-3, 14 + k),
            new(-10, 14), new(-12, 12), new(-12 - k, 5)
        ], Accent);
        DrawCircle(new(0, 4), 3.1f, ink, true, -1, true);
        DrawLine(new(0, 5), new(-.8f*k, 10), ink, 2.6f, true);
    }

}
