using Godot;

namespace Kuros.Fx;

/// <summary>局部光束和全屏白闪共用播放时钟。原点即光心，不处理技能判定。</summary>
public partial class NakamuraFlash : Node2D
{
    [Signal] public delegate void FinishedEventHandler();

    [Export] public ColorRect Visual { get; set; } = null!;
    [Export(PropertyHint.Range, "0.01,2,0.001,or_greater,suffix:s")]
    public double Duration { get; set; } = 8.0 / 60.0;
    [Export] public bool AutoPlay { get; set; } = true;
    [Export] public bool AutoFree { get; set; } = true;

    [ExportGroup("Screen Flash")]
    [Export] public ColorRect? ScreenRect { get; set; }
    [Export] public Color FlashColor { get; set; } = new(1, 1, 1, .55f);
    [Export(PropertyHint.Range, "0,2,0.001,or_greater,suffix:s")] public double FadeIn { get; set; } = .016;
    [Export(PropertyHint.Range, "0,2,0.001,or_greater,suffix:s")] public double Hold { get; set; } = .017;
    [Export(PropertyHint.Range, "0,2,0.001,or_greater,suffix:s")] public double FadeOut { get; set; } = .1;

    public double PlaybackSpeed { get; set; } = 1;
    public double TotalDuration => System.Math.Max(Duration, ScreenRect == null ? 0 : FadeIn + Hold + FadeOut);
    public float Progress { get; private set; }
    private static readonly StringName ProgressParam = "progress";
    private ShaderMaterial _material = null!;
    private double _elapsed;

    public override void _Ready()
    {
        if (Visual?.Material is not ShaderMaterial { Shader: not null } material)
        {
            GD.PushError("NakamuraFlash 需要绑定带 ShaderMaterial 的绘制区域。");
            QueueFree();
            return;
        }

        // 场景材质按实例独立；Inspector 换成共享材质时也不能串改进度。
        _material = material.ResourceLocalToScene ? material : (ShaderMaterial)material.Duplicate();
        Visual.Material = _material;
        _material.SetShaderParameter("aspect", Visual.Size.Aspect());
        // CanvasLayer 不继承世界节点的显隐，切换预览页或隐藏房间时同步遮罩。
        VisibilityChanged += UpdateScreen;
        if (AutoPlay) Play();
        else Seek(1);
    }

    public void Play()
    {
        _elapsed = 0;
        DrawAt(0);
        SetProcess(true);
    }

    // 手动定位不触发完成或销毁，可用于逐帧预览和中断。
    public void Seek(float progress)
    {
        SetProcess(false);
        DrawAt(Mathf.Clamp(progress, 0, 1));
    }

    public override void _Process(double delta)
    {
        _elapsed += delta * PlaybackSpeed;
        if (_elapsed < TotalDuration)
        {
            DrawAt((float)(_elapsed / TotalDuration));
            return;
        }

        Seek(1);
        EmitSignal(SignalName.Finished);
        if (AutoFree && !IsProcessing()) QueueFree();
    }

    private void DrawAt(float progress)
    {
        Progress = progress;
        float local = Duration > 0 ? (float)System.Math.Min(1, progress * TotalDuration / Duration) : 1;
        Visual.Visible = local < 1;
        _material.SetShaderParameter(ProgressParam, local);
        UpdateScreen();
    }

    private void UpdateScreen()
    {
        if (!IsInstanceValid(ScreenRect)) return;
        double time = Progress * TotalDuration;
        double release = time - FadeIn - Hold;
        double weight = time < FadeIn ? time / FadeIn
            : release < 0 ? 1 : FadeOut > 0 ? System.Math.Max(0, 1 - release / FadeOut) : 0;
        float alpha = FlashColor.A * (float)weight * Modulate.A;
        ScreenRect!.Visible = IsVisibleInTree() && Progress < 1 && alpha > 0;
        ScreenRect.Color = new Color(FlashColor, alpha);
    }
}
