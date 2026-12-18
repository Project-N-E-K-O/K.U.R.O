using Godot;

namespace Kuros.Companions;

/// <summary>在固定世界落点播放指示器。优先实例化外部场景，缺省时绘制手绘箭头。</summary>
[GlobalClass]
public partial class P2CommandMarker : Node2D
{
    /// <summary>可选的 Node2D 场景。根节点原点对准落点，动画在场景内设置自动播放。</summary>
    [Export] public PackedScene? IndicatorScene { get; set; }
    /// <summary>外部场景与内置箭头共用的显示时长，包含淡入和淡出。</summary>
    [Export(PropertyHint.Range, "0.1,5,0.05,or_greater")] public float Duration { get; set; } = 0.95f;
    /// <summary>淡入占总时长的比例。设为 0 时立即显示。</summary>
    [Export(PropertyHint.Range, "0,1,0.01")] public float FadeInRatio { get; set; }
    /// <summary>淡出占总时长的比例。设为 0 时到期直接消失。</summary>
    [Export(PropertyHint.Range, "0,1,0.01")] public float FadeOutRatio { get; set; } = 0.22f;

    [ExportGroup("Fallback Arrows")]
    [Export] public Color Ink { get; set; } = new("12b652");
    /// <summary>勾选时用笔触颜色填满箭头，关闭时仅绘制轮廓和手绘排线。</summary>
    [Export] public bool SolidFill { get; set; } = true;
    [Export(PropertyHint.Range, "1,500,1,or_greater")] public float Radius { get; set; } = 64;
    [Export(PropertyHint.Range, "0,300,1,or_greater")] public float Travel { get; set; } = 74;
    [Export(PropertyHint.Range, "10,400,1,or_greater")] public float ArrowSize { get; set; } = 106;
    [Export(PropertyHint.Range, "1,25,0.5")] public float Stroke { get; set; } = 8;
    [Export(PropertyHint.Range, "1,6,1")] public int Bounces { get; set; } = 2;
    private float _elapsed;
    private Node2D? _visual;
    private Color _baseModulate;
    private bool _playing;

    public override void _Ready()
    {
        TopLevel = true;
        Clear();
    }

    public void Pulse(Vector2 position)
    {
        Clear();
        GlobalPosition = position;
        _elapsed = 0;
        _baseModulate = Modulate;
        _playing = true;
        ApplyFade(0);
        _visual = CreateVisual();
        if (_visual != null) AddChild(_visual);
        Show();
        SetProcess(true);
        QueueRedraw();
    }

    private Node2D? CreateVisual()
    {
        if (IndicatorScene == null) return null;
        var instance = IndicatorScene.CanInstantiate() ? IndicatorScene.Instantiate() : null;
        if (instance is not Node2D visual || visual is P2CommandMarker)
        {
            instance?.Free();
            GD.PushWarning($"{Name} 的 IndicatorScene 需要独立的 Node2D 视觉场景，已使用内置箭头。");
            return null;
        }
        visual.TopLevel = false;
        visual.Position = Vector2.Zero;
        return visual;
    }

    public void Clear()
    {
        Hide();
        SetProcess(false);
        if (!_playing) return;
        _playing = false;
        Modulate = _baseModulate;
        if (IsInstanceValid(_visual))
        {
            _visual!.Hide();
            _visual.QueueFree();
        }
        _visual = null;
    }

    public override void _ExitTree() => Clear();

    public override void _Process(double delta)
    {
        _elapsed += (float)delta;
        // 自行销毁的特效视为已播完，不能在其后闪回内置箭头。
        if (_elapsed >= Duration || (_visual != null && (!IsInstanceValid(_visual) || _visual.IsQueuedForDeletion())))
        {
            Clear();
            return;
        }
        ApplyFade(_elapsed / Duration);
        if (_visual == null) QueueRedraw();
    }

    private void ApplyFade(float t)
    {
        float fadeIn = Mathf.Clamp(FadeInRatio, 0, 1);
        float fadeOut = Mathf.Clamp(FadeOutRatio, 0, 1);
        float total = Mathf.Max(1, fadeIn + fadeOut);
        float opacity = fadeIn > 0 ? Mathf.SmoothStep(0, fadeIn / total, t) : 1;
        if (fadeOut > 0) opacity *= 1 - Mathf.SmoothStep(1 - fadeOut / total, 1, t);
        // Modulate 传递给子场景，保留美术资源原有的颜色和透明度。
        Modulate = new Color(_baseModulate, _baseModulate.A * opacity);
    }

    public override void _Draw()
    {
        if (!_playing || _visual != null) return;
        float t = Mathf.Clamp(_elapsed / Mathf.Max(Duration, 0.01f), 0, 1);
        float phase = t * Bounces % 1f;
        float jump = phase < 0.62f ? 1 - Mathf.Pow(1 - phase / 0.62f, 2)
            : 1 - Mathf.SmoothStep(0.62f, 1, phase);
        float distance = Radius + Travel * (1 - jump);
        for (int i = 0; i < 4; i++)
        {
            float angle = i * Mathf.Pi / 2;
            float tilt = Mathf.Sin(2.3f * i + jump) * 0.075f;
            DrawSetTransform(Vector2.Up.Rotated(angle) * distance, angle + tilt);
            DrawArrow(i);
        }
    }

    private void DrawArrow(int index)
    {
        // 两边微凹、顶边略弯。排线和轮廓共用左右边界，避免缩放时脱节。
        Vector2 Row(float y, float side)
        {
            float halfWidth = 0.54f * Mathf.Pow(1 - y, 1.42f);
            float lean = Mathf.Sin(index * 4 + y * 3) * 0.038f * (1 - y);
            return new Vector2(lean + side * halfWidth, (y - 1) * 0.64f) * ArrowSize;
        }
        var outline = new Vector2[13];
        for (int j = 0; j <= 5; j++)
        {
            outline[j] = Row(j / 5f, -1);
            outline[10 - j] = Row(j / 5f, 1);
        }
        outline[11] = new Vector2(0.05f, -0.67f) * ArrowSize;
        outline[12] = outline[0];
        if (SolidFill)
        {
            DrawColoredPolygon(outline[..12], Ink);
        }
        else
        {
            for (int j = -3; j <= 3; j++)
            {
                float x = j * 0.235f;
                float depth = 0.94f - Mathf.Pow(Mathf.Abs(x), 0.7f);
                DrawLine(Row(0.01f, x + 0.1f), Row(depth, x), Ink, Stroke * 0.65f, true);
            }
        }
        DrawPolyline(outline, Ink, Stroke, true);
        DrawLine(outline[0] + Vector2.Left * Stroke, outline[11], Ink, Stroke * 0.65f, true);
    }
}
