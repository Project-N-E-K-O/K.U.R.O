using System;
using Godot;

namespace Kuros.Fx;

/// <summary>原点为爆心。仅控制画面，伤害、地痕和其他衍生效果由调用方负责。</summary>
public partial class InkBlast : Node2D
{
    [Signal] public delegate void FinishedEventHandler();

    [ExportGroup("Playback")]
    [Export(PropertyHint.Range, "0.01,5,0.01,or_greater,suffix:s")]
    public double Duration { get; set; } = 20.0 / 30.0;
    [Export] public bool AutoPlay { get; set; } = true;
    [Export] public bool AutoFree { get; set; } = true;

    [ExportGroup("Appearance")]
    /// <summary>绘制基准边长，碎片可飞出此范围。与伤害半径无关。</summary>
    [Export(PropertyHint.Range, "1,1600,1,or_greater,suffix:px")]
    public float Diameter { get; set; } = 580;
    [Export(PropertyHint.Range, "0,2,0.01")] public float InkWidth { get; set; } = 1;
    [Export(PropertyHint.Range, "0,100,0.1")] public float Variation { get; set; } = 2;
    [Export] public bool ShowSmoke { get; set; } = true;
    [Export] public bool ShowFlare { get; set; } = true;
    [Export] public bool ShowDebris { get; set; } = true;

    [ExportGroup("Resources")]
    [Export] public Shader? FlareShader { get; set; }
    [Export] public Shader? SmokeShader { get; set; }
    [Export] public Texture2D? Contour { get; set; }

    public float Progress { get; private set; } = 1;
    private double _elapsed;
    private const float DesignSize = 1000;
    private static readonly StringName TimeParam = "progress";
    private static readonly StringName WidthParam = "ink_width";
    private static readonly StringName VariationParam = "variation";

    // 在统一设计尺寸内排布。相位错开，让每团烟单独展开、翻卷和消散。
    private static readonly (float Angle, float Radius, Vector2 Size, double Delay, bool Curl)[] Clouds =
    {
        (-109, 303, new(512, 452), .01, true),
        (  -7, 305, new(442, 406), .04, true),
        (  79, 296, new(486, 365), .055, false),
        ( 171, 317, new(368, 351), 0, true),
        ( 128, 238, new(310, 314), .04, false)
    };

    // Shader 和轮廓纹理共享，材质按烟团、按实例独立。
    private readonly (ColorRect Quad, ShaderMaterial Material)[] _puffs = new (ColorRect, ShaderMaterial)[Clouds.Length];
    private (ColorRect Quad, ShaderMaterial Material) _flare;
    private bool _initialized;

    public override void _Ready()
    {
        if (!_initialized)
        {
            if (SmokeShader != null)
            {
                for (int i = 0; i < Clouds.Length; i++)
                {
                    _puffs[i] = MakeLayer(SmokeShader, Clouds[i].Size);
                    _puffs[i].Material.SetShaderParameter("has_curl", Clouds[i].Curl);
                }
            }
            if (FlareShader != null && Contour != null)
            {
                _flare = MakeLayer(FlareShader, Vector2.One * DesignSize);
                _flare.Material.SetShaderParameter("contour", Contour);
            }
            _initialized = true;
        }
        if (AutoPlay) Play();
        else Seek(Progress);
    }

    private (ColorRect, ShaderMaterial) MakeLayer(Shader shader, Vector2 size)
    {
        var material = new ShaderMaterial { Shader = shader };
        var quad = new ColorRect
        {
            Size = size,
            PivotOffset = size / 2,
            Position = -size / 2,
            Material = material,
            ShowBehindParent = true, // 烟、火依次在父节点绘制的碎片下方
            MouseFilter = Control.MouseFilterEnum.Ignore
        };
        AddChild(quad);
        return (quad, material);
    }

    public void Play()
    {
        _elapsed = 0;
        SetProcess(true);
        RenderAt(0);
    }

    /// <summary>停止内部计时，直接定位画面。允许反向拖动，定位到 1 不发送完成信号或回收。</summary>
    public void Seek(float normalized)
    {
        SetProcess(false);
        RenderAt(Math.Clamp(normalized, 0, 1));
    }

    public override void _Process(double delta)
    {
        _elapsed += delta;
        if (_elapsed < Duration)
        {
            RenderAt((float)(_elapsed / Duration));
            return;
        }

        Seek(1);
        EmitSignal(SignalName.Finished);
        if (AutoFree && !IsProcessing()) QueueFree();
    }

    private void RenderAt(float t)
    {
        Progress = t;
        if (!_initialized) return;
        float k = Diameter / DesignSize;
        for (int i = 0; i < _puffs.Length; i++)
        {
            var (quad, mat) = _puffs[i];
            if (quad == null) continue;
            var cloud = Clouds[i];
            double u = Math.Max(0, t - cloud.Delay);
            double start = 1 - Math.Pow(1 - Math.Min(u / .22, 1), 2.7);
            double fade = Mathf.SmoothStep(.26, .93, u);
            double size = start * (1 + .12 * Mathf.SmoothStep(.14, .4, u))
                * (1 - .96 * Mathf.SmoothStep(.355, .95, u));
            quad.Visible = ShowSmoke && size > .015 && t < 1;
            if (!quad.Visible) continue;

            double phase = Variation * 3.2 + i * 5.26;
            double angle = Mathf.DegToRad(cloud.Angle + Math.Sin(phase) * 7 + fade * Math.Cos(phase) * 21);
            var offset = Vector2.FromAngle((float)angle) * (float)(cloud.Radius * start + fade * 52);
            offset.Y -= (float)(65 * fade);
            quad.Position = k * offset - cloud.Size / 2;
            quad.Scale = new Vector2(i % 2 == 0 ? 1 : -1, 1) * (float)(k * size);
            quad.Rotation = (float)(angle - Math.PI / 2 + Math.Cos(phase) * (.18 + fade * .55));
            SetInk(mat, (float)phase);
        }

        if (_flare.Quad != null)
        {
            _flare.Quad.Visible = ShowFlare && t < .515f;
            if (_flare.Quad.Visible)
            {
                _flare.Quad.Scale = Vector2.One * k;
                _flare.Quad.Rotation = (float)(.105 * Math.Sin(Variation * 4.0 + .6));
                SetInk(_flare.Material, Variation);
            }
        }
        QueueRedraw();
    }

    private void SetInk(ShaderMaterial material, float variation)
    {
        material.SetShaderParameter(TimeParam, Progress);
        material.SetShaderParameter(VariationParam, variation);
        material.SetShaderParameter(WidthParam, InkWidth);
    }

    private static readonly Color Ink = new("211310");
    private static readonly Color Stone = new("615650");
    private static readonly Color Ember = new("ff6b0d");
    private static readonly int[] Rays =
        { -156, -140, -128, -122, -86, -76, -58, -32, -27, -23, 13, 25, 30, 51, 74, 99, 114, 130, 149, 155, 193 };
    private static readonly Vector2[] Rock = { new(-17, -11), new(8, -20), new(22, -5), new(11, 16), new(-19, 9) };
    private static readonly Vector2[] Streak = { new(-49, 0), new(6, -5), new(47, 0), new(12, 4) };
    private static readonly Vector2[] Spark = MakeSpark();

    private static Vector2[] MakeSpark()
    {
        var shape = new Vector2[16];
        for (int i = 0; i < shape.Length; i++)
        {
            var v = Vector2.FromAngle((float)(Math.Tau * i / shape.Length));
            shape[i] = new Vector2(v.X * 19, v.Y * (11 + 3 * v.X));
        }
        return shape;
    }

    public override void _Draw()
    {
        double t = Progress;
        if (!ShowDebris || t <= .04 || t >= .71) return;
        DrawSetTransform(Vector2.Zero, 0, Vector2.One * (Diameter / DesignSize));
        // 复用顶点缓冲，最后一个点用于闭合描边。所有位置均由当前进度直接求得。
        Span<Vector2> points = stackalloc Vector2[Spark.Length + 1];
        for (int i = 0; i < Rays.Length; i++)
        {
            double h = Math.Sin(Variation * 2.0 + i * 47.63);
            double u = (t - .04) / (.57 + h * .13);
            if (u >= 1) continue;
            double size = (1 - Mathf.SmoothStep(.47, 1, u)) * Mathf.SmoothStep(.04, .12, t) * (1.025 + .26 * h);
            if (size < .16) continue;

            double angle = Mathf.DegToRad(Rays[i] + h * 5);
            double speed = 1 - Math.Pow(1 - Math.Min((t - .04) / (.28 + .035 * h), 1), 3);
            var center = Vector2.FromAngle((float)angle) * (float)((459 + 21 * h) * speed);
            center.Y += (float)(u * u * 98);
            bool rock = i % 4 == 1;
            bool streak = i % 4 == 3;
            var shape = rock ? Rock : streak ? Streak : Spark;
            float turn = (float)(angle + u * (rock ? h * 5 : .25));
            for (int j = 0; j < shape.Length; j++)
                points[j] = center + shape[j].Rotated(turn) * (float)size;

            DrawColoredPolygon(points[..shape.Length], rock ? Stone : streak ? Ink : Ember,
                ReadOnlySpan<Vector2>.Empty, null);
            float width = (float)(size * 5.8 * InkWidth);
            if (width <= .01f) continue;
            points[shape.Length] = points[0];
            DrawPolyline(points[..(shape.Length + 1)], Ink, width, true);
        }
    }
}
