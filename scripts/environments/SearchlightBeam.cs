using Godot;
using Kuros.Fx;

namespace Kuros.Environments;

/// <summary>节点是路径起点。光锥、暗幕和连续接触判定共用光斑中心与局部半轴。</summary>
[Tool, GlobalClass]
public partial class SearchlightBeam : Node2D
{
    private Vector2 _travelOffset;
    private float _radius = 160;
    private float _depthRatio = 1;
    private float _phase;
    private float _cycle;
    private bool _enabled = true;
    private bool _running;
    private bool _occupied;
    private float _untilShot;
    internal float AlarmRemaining { get; private set; }
    private Node2D? _projection;
    private Node2D? _warning;
    private Vector2? _previousPlayer;
    private Vector2? _previousCompanion;

    [Export] public Vector2 TravelOffset
    {
        get => _travelOffset;
        set { _travelOffset = value; QueueRedraw(); }
    }
    [Export(PropertyHint.Range, "0,2500,10,or_greater")] public float Speed { get; set; } = 330;
    /// <summary>完整往返一轮。0 在起点，0.5 在终点，1 回到起点。</summary>
    [Export(PropertyHint.Range, "0,1,0.01")] public float Phase
    {
        get => _phase;
        set { _phase = _cycle = Mathf.Clamp(value, 0, 1); QueueRedraw(); }
    }
    [Export(PropertyHint.Range, "1,600,1,or_greater")] public float Radius
    {
        get => _radius;
        set { _radius = Mathf.Max(1, value); QueueRedraw(); }
    }
    [Export(PropertyHint.Range, "0.1,1,0.01")] public float DepthRatio
    {
        get => _depthRatio;
        set { _depthRatio = Mathf.Clamp(value, .1f, 1); QueueRedraw(); }
    }
    [Export] public bool Enabled
    {
        get => _enabled;
        set { if (_enabled != value) { _enabled = value; Stop(); QueueRedraw(); } }
    }
    [Export] public PackedScene? ProjectionScene { get; set; }
    private int _strokeSeed;
    private int? _strokeOffset;
    /// <summary>在投影场景的基础种子上增加单灯偏移，巡逻相位和触警边界保持不变。</summary>
    [Export] public int StrokeSeed
    {
        get => _strokeSeed;
        set
        {
            if (_projection is SearchlightProjection ink) ink.StrokeSeed += value - _strokeSeed;
            _strokeSeed = value;
        }
    }
    private bool _handDrawn = true;
    [Export] public bool HandDrawn
    {
        get => _handDrawn;
        set
        {
            _handDrawn = value;
            if (_projection is SearchlightProjection ink) ink.HandDrawn = value;
        }
    }
    [Export] public PackedScene? WarningScene { get; set; }
    [Export] public Color LightColor { get; set; } = new("ff203c");
    [Export] public Color EdgeColor { get; set; } = new("ffe5ba");
    [Export] public bool ShowTrack { get; set; } = true;

    public Vector2 SpotGlobalPosition => ToGlobal(Spot(_cycle));
    public Vector2 SpotRadii => new(Radius, Radius * DepthRatio);
    private Vector2 Spot(float cycle) => TravelOffset * Mathf.PingPong(cycle * 2f, 1f);
    private Vector2 Relative(Vector2 local, float cycle) => (local - Spot(cycle)) / SpotRadii;
    public bool ContainsSpot(Vector2 world) => Enabled && Relative(ToLocal(world), _cycle).LengthSquared() <= 1;

    // 与绘制光锥共用切点。暗幕已将椭圆纵深展开，切点在单位圆上就是锥边的外法线。
    internal Vector2 ConeNormal => IsInstanceValid(_projection) && _projection is HealingParticles area
        && area.IsVisibleInTree() && area.TryGetTangentAngle(out float angle)
        ? Vector2.FromAngle(angle) : Vector2.Zero;

    // 仅用于脚点在光斑外的角色，判断其身体是否可能挡住后面的灯。
    internal bool BehindOutsideActor(Vector2 feet, Rect2 visualBounds)
    {
        if (feet.Y <= SpotGlobalPosition.Y) return false;
        var radii = SpotRadii;
        float height = _projection is IProjectedArea area ? Mathf.Max(radii.Y, area.ProjectionHeight) : radii.Y;
        var bounds = new Rect2(Spot(_cycle) - new Vector2(radii.X, height), new Vector2(radii.X * 2, height + radii.Y));
        if (_projection is SearchlightProjection ink) bounds = bounds.Grow(ink.OutlinePadding);
        return (GlobalTransform * bounds).Intersects(visualBounds);
    }
    internal ShaderMaterial? ProjectionMaterial => IsInstanceValid(_projection)
        && _projection!.Material is ShaderMaterial { ResourceLocalToScene: true } material ? material : null;

    public override void _Ready()
    {
        // 离房会释放投影，单灯偏移随房间实例保留，重新进房时沿用。
        if (!Engine.IsEditorHint()) _strokeOffset ??= InkProjection.RollStrokeOffset();
    }

    private Node2D? CreateVisual(PackedScene? scene)
    {
        if (scene == null) return null;
        var instance = scene.Instantiate();
        if (instance is not Node2D visual)
        {
            instance?.Free();
            GD.PushWarning($"{Name}: 探灯表现需要 Node2D 根节点");
            return null;
        }
        visual.Position = Spot(_cycle);
        if (visual is SearchlightProjection ink)
        {
            ink.StrokeOffset = _strokeOffset;
            ink.StrokeSeed += StrokeSeed;
            ink.HandDrawn = HandDrawn;
        }
        AddChild(visual, @internal: InternalMode.Back);
        return visual;
    }

    private static void Release(ref Node2D? visual)
    {
        if (IsInstanceValid(visual))
        {
            visual!.Hide();
            visual.QueueFree();
        }
        visual = null;
    }

    // 每盏灯单独检测进入边沿。穿越整片光斑也算进入，但持续站在同一盏灯内不会反复报警。
    internal (bool started, int shots) TickAlarm(float dt, bool contact, bool occupied, float duration, float interval)
    {
        bool start = contact && !_occupied && AlarmRemaining <= 0;
        _occupied = occupied;
        if (start)
        {
            AlarmRemaining = Mathf.Max(.01f, duration);
            _untilShot = 0;
            SetWarning(true);
        }
        if (AlarmRemaining <= 0) return (false, 0);
        int shots = 0;
        float elapsed = Mathf.Min(dt, AlarmRemaining);
        while (_untilShot < elapsed)
        {
            shots++;
            _untilShot += Mathf.Max(.05f, interval);
        }
        _untilShot -= elapsed;
        AlarmRemaining = Mathf.Max(0, AlarmRemaining - elapsed);
        if (AlarmRemaining <= 0) SetWarning(false);
        return (start, shots);
    }

    private void SetWarning(bool active)
    {
        if (!active) Release(ref _warning);
        else if (_running && !IsInstanceValid(_warning)) _warning = CreateVisual(WarningScene);
    }

    public override void _ExitTree() => Stop();

    internal void Stop()
    {
        _previousPlayer = _previousCompanion = null;
        _occupied = false;
        _untilShot = AlarmRemaining = 0;
        if (!_running) return;
        _running = false;
        Release(ref _projection);
        Release(ref _warning);
        QueueRedraw();
    }

    // 由所属警报统一在角色位移后采样。同灯内的玩家和同伴共用一次触警。
    internal (bool player, bool companion) Advance(float delta, Vector2 player, Vector2? companion)
    {
        if (!_running) _projection = CreateVisual(ProjectionScene);
        _running = true;
        var here = ToLocal(player);
        Vector2? partner = companion.HasValue ? ToLocal(companion.Value) : null;
        float length = TravelOffset.Length();
        // 极短轨道下限制单帧折返次数，避免无效的场景参数阻塞物理帧。
        float step = length > .001f ? Mathf.Min(8, Mathf.Max(0, Speed) * delta / (2 * length)) : 0;
        bool playerHit = Crossed(_previousPlayer, here, step);
        bool companionHit = partner.HasValue && Crossed(_previousCompanion, partner.Value, step);
        _previousPlayer = here;
        _previousCompanion = partner;
        _cycle = Mathf.PosMod(_cycle + step, 1f);
        if (IsInstanceValid(_projection))
        {
            _projection!.Position = Spot(_cycle);
            if (_projection is IProjectedArea area && (area.Radius != Radius || area.DepthRatio != DepthRatio))
            {
                area.Radius = Radius;
                area.DepthRatio = DepthRatio;
                _projection.QueueRedraw();
            }
        }
        else QueueRedraw();
        if (IsInstanceValid(_warning)) _warning!.Position = Spot(_cycle);
        return (playerHit, companionHit);
    }

    private bool Crossed(Vector2? previous, Vector2 current, float step)
    {
        float end = _cycle + step;
        if (!previous.HasValue) return Relative(current, end).LengthSquared() <= 1;

        // 在每次折返处分段。先按椭圆的两条半轴归一化，再检查相对位移与单位圆的交集。
        Vector2 from = Relative(previous.Value, _cycle);
        float turn = (Mathf.Floor(_cycle * 2f) + 1f) * .5f;
        while (turn < end)
        {
            Vector2 to = Relative(previous.Value.Lerp(current, (turn - _cycle) / step), turn);
            if (NearOrigin(from, to)) return true;
            from = to;
            turn += .5f;
        }
        return NearOrigin(from, Relative(current, end));
    }

    private static bool NearOrigin(Vector2 from, Vector2 to)
    {
        var segment = to - from;
        float lengthSquared = segment.LengthSquared();
        float t = lengthSquared > 0 ? Mathf.Clamp(-from.Dot(segment) / lengthSquared, 0, 1) : 0;
        return (from + segment * t).LengthSquared() <= 1;
    }

    public override void _Draw()
    {
        bool editor = Engine.IsEditorHint();
        if (!Enabled || !editor && (!_running || IsInstanceValid(_projection))) return;
        var center = Spot(_cycle);
        float r = Radius;
        var red = LightColor;
        if (editor && ShowTrack && TravelOffset.LengthSquared() > 0)
        {
            DrawDashedLine(Vector2.Zero, TravelOffset, new Color(red, .6f), r * .028f, r * .2f);
            DrawCircle(Vector2.Zero, r * .08f, red, false, r * .03f, true);
            DrawCircle(TravelOffset, r * .08f, red, false, r * .03f, true);
        }
        // 编辑器预览及未配置光锥的旧实例。运行中的光锥场景自行绘制地面灯环。
        DrawSetTransform(center, 0, new Vector2(1, DepthRatio));
        DrawCircle(Vector2.Zero, r, new Color(red, .32f), true, -1, true);
        DrawCircle(Vector2.Zero, r, red, false, r * .045f, true);
        DrawCircle(Vector2.Zero, r, EdgeColor, false, r * .01f, true);
        DrawSetTransformMatrix(Transform2D.Identity);
    }
}
