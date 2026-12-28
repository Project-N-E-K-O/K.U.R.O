using Godot;

namespace Kuros.Builds.Replica;

/// <summary>倒地位置的独立标记。核心维护样本寿命和扫描锁定，标记只控制显示。</summary>
internal partial class ReplicaScanMarker : Sprite2D
{
    [ExportGroup("Projection")]
    [Export(PropertyHint.Range, "0.25,1,0.01")] public float RingAspect { get; set; } = .7f;
    [Export(PropertyHint.Range, "0,1.5,0.05")] public float JitterPower { get; set; } = 1f;
    [Export(PropertyHint.Range, "0.6,3,0.1")] public float WaveWarningSeconds { get; set; } = 1.6f;
    [Export(PropertyHint.Range, "1,2,0.01")] public float FocusScale { get; set; } = 1.35f;
    [Export(PropertyHint.Range, "0,0.5,0.01")] public float FocusSeconds { get; set; } = .16f;
    [Export(PropertyHint.Range, "0,1,0.01")] public float FinishSeconds { get; set; } = .24f;

    internal ReplicaModel Model { get; set; } = null!;
    internal float Remaining { get; set; }
    internal float Radius { get; set; }
    internal Color Tint { get; set; }

    private static readonly StringName ScanState = "scan_state";
    private static readonly StringName Finish = "finish";
    private ShaderMaterial _shader = null!;
    private Vector2 _baseScale;
    private float _previousRemaining;
    private float _focus;
    private float _finishTime;

    public override void _Ready()
    {
        SetProcess(false);
        _shader = (ShaderMaterial)Material;
        // 独立打开场景时沿用材质中的示意样本。
        if (Model == null) return;

        // 四周留出波动、取景框以及椭圆的空间，中心仍是核心记录的世界坐标。
        _baseScale = new Vector2(3.18f, 3.12f) * Radius / Texture.GetSize().Max(Vector2.One);
        Scale = _baseScale;
        _previousRemaining = Remaining;
        int index = Model.PortraitIndex;
        if (index is < 0 or > 15) index = 0;
        _shader.SetShaderParameter("cell", new Vector2(index % 4, index / 4));
        _shader.SetShaderParameter("ring_tint", Tint);
        _shader.SetShaderParameter("height_ratio", RingAspect);
        _shader.SetShaderParameter("warn_at", WaveWarningSeconds);
        _shader.SetShaderParameter("power", JitterPower);
        _shader.SetShaderParameter("lifetime", Remaining);
        _shader.SetShaderParameter(Finish, -1f);
        Refresh(false, 1f);
    }

    internal void Refresh(bool focused, float remainingRatio, float scanProgress = -1f)
    {
        float dt = Mathf.Max(0, _previousRemaining - Remaining);
        _previousRemaining = Remaining;
        float target = focused ? 1f : 0f;
        if (_focus != target)
        {
            _focus = FocusSeconds <= 0 ? target : Mathf.MoveToward(_focus, target, dt / FocusSeconds);
            Scale = _baseScale * Mathf.Lerp(1f, FocusScale, Mathf.SmoothStep(0, 1, _focus));
        }

        // 负的剩余时间允许已锁定的扫描继续；未扫描时只按原有寿命消散。
        _shader.SetShaderParameter(ScanState, new Vector4(Remaining, Mathf.Clamp(remainingRatio, 0, 1), scanProgress, _focus));
    }

    /// <summary>此时核心已移除样本。收束期间不再参与选中和输入。</summary>
    internal void FinishScan()
    {
        if (FinishSeconds <= 0)
        {
            QueueFree();
            return;
        }
        _shader.SetShaderParameter(Finish, 0f);
        SetProcess(true);
    }

    public override void _Process(double delta)
    {
        _finishTime += (float)delta;
        if (_finishTime >= FinishSeconds) QueueFree();
        else _shader.SetShaderParameter(Finish, _finishTime / FinishSeconds);
    }
}
