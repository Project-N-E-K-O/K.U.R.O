using Godot;
using Kuros.Core;
using Kuros.Core.Interactions;

namespace Kuros.Environments;

/// <summary>灯随家具一同移动。隔断投下的阴影同时裁剪可见光束和检测区。</summary>
[Tool, GlobalClass]
public partial class BeltSearchlight : Node2D
{
    [Export] public CollisionShape2D? Shield { get; set; }
    [Export] public Polygon2D Beam { get; set; } = null!;
    [Export(PropertyHint.Range, "10,5000,1,or_greater")] public float Reach { get; set; } = 1150;
    [Export(PropertyHint.Range, "10,2500,1,or_greater")] public float HalfWidth { get; set; } = 370;

    [ExportGroup("Projection Motion")]
    /// <summary>每盏灯在生成时独立选择笔迹和微闪的起始相位。</summary>
    [Export] public bool RandomizeStrokeSeed { get; set; } = true;
    /// <summary>三种笔触依次轮换，设为 0 保留静态描边。</summary>
    [Export(PropertyHint.Range, "0,1,0.01,or_greater,suffix:s")] public float StrokeFrameSeconds { get; set; } = .1f;
    [Export(PropertyHint.Range, "0,10.0,0.05,suffix:px")] public float StrokeMotionPixels { get; set; } = 2.5f;
    [Export(PropertyHint.Range, "0,18,0.5,suffix:Hz")] public float FlickerHz { get; set; } = 11;
    [Export(PropertyHint.Range, "0,0.15,0.005")] public float FlickerStrength { get; set; } = 0.08f;

    private static readonly StringName BeamSize = "beam_size";
    private static readonly StringName BeamMotion = "beam_motion";
    private static readonly System.Random StrokeRandom = new();
    private float _start;
    private double _elapsed;
    private Vector4 _motion;
    private Vector2[] _visible = [];
    private Transform2D? _lastShield;
    private Vector2 _lastSize, _lastBeam;

    public override void _Ready()
    {
        if (Engine.IsEditorHint()) SetProcess(false);
        else if (RandomizeStrokeSeed) _start = StrokeRandom.NextSingle();
    }

    public override void _Process(double delta)
    {
        if (!WorldInteractionFocus.Valid(Beam) || !IsAncestorOf(Beam) || !Beam.IsVisibleInTree()) return;
        _elapsed += delta;
        var ink = Vector2.Zero;
        if (StrokeFrameSeconds > 0 && StrokeMotionPixels > 0)
        {
            int frame = (int)((_elapsed / StrokeFrameSeconds + _start) % 3);
            ink = Vector2.FromAngle((_start + frame / 3f) * Mathf.Tau) * Mathf.Min(StrokeMotionPixels, 2.5f);
        }

        // 用渲染帧间隔衰减微闪，避免低帧率下出现慢速明暗跳变。
        var pulse = Vector2.Zero;
        if (FlickerHz > 0 && FlickerStrength > 0)
        {
            float gain = 1 - Mathf.SmoothStep(.32f, .5f, (float)delta * FlickerHz);
            float phase = (float)((_elapsed * FlickerHz + _start) % 1);
            pulse = Vector2.FromAngle(phase * Mathf.Tau) * (gain * Mathf.Min(FlickerStrength, .15f));
        }
        var motion = new Vector4(ink.X, ink.Y, pulse.X, pulse.Y);
        if (_motion == motion) return;
        _motion = motion;
        Beam.SetInstanceShaderParameter(BeamMotion, motion);
    }

    public override void _PhysicsProcess(double delta)
    {
        if (!WorldInteractionFocus.Valid(Beam) || !IsAncestorOf(Beam)) return;
        Transform2D? frame = null;
        Vector2 size = default;
        if (WorldInteractionFocus.Valid(Shield) && Shield is { Disabled: false, Shape: RectangleShape2D rect }
            && AttackContext.SameRoom(this, Shield))
        {
            frame = Beam.GlobalTransform.AffineInverse() * Shield.GlobalTransform;
            size = rect.Size;
        }
        var bounds = new Vector2(HalfWidth, Reach);
        if (_lastShield == frame && size == _lastSize && _lastBeam == bounds) return;
        // 以完整光锥为渐变基准，隔断移动时只裁切几何，不拉伸亮边。
        if (_lastBeam != bounds) Beam.SetInstanceShaderParameter(BeamSize, bounds);
        _lastShield = frame;
        _lastSize = size;
        _lastBeam = bounds;
        _visible = [Vector2.Zero, new(-HalfWidth, Reach), new(HalfWidth, Reach)];
        if (frame is { } pose)
        {
            // 把隔断四角沿光线向远端延伸，凸包覆盖隔断及其背光区。
            var points = new Vector2[8];
            for (int i = 0; i < 4; i++)
            {
                var p = pose * (new Vector2((i & 1) - .5f, (i >> 1) - .5f) * size);
                points[i] = p;
                points[i + 4] = p * (1 + Reach / Mathf.Max(1, p.Y));
            }
            var pieces = Geometry2D.ClipPolygons(_visible, Geometry2D.ConvexHull(points));
            _visible = pieces.Count > 0 ? pieces[0] : [];
        }
        Beam.Polygon = _visible;
    }

    public bool Illuminates(Vector2 feet) => IsVisibleInTree() && IsInstanceValid(Beam)
        && Beam.IsVisibleInTree() && _visible.Length >= 3 && Geometry2D.IsPointInPolygon(Beam.ToLocal(feet), _visible);
}
