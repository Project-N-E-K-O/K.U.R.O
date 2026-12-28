using Godot;

namespace Kuros.Fx;

/// <summary>投影可选的命中表现，不能消费攻击或改变诱饵持续时间。</summary>
public interface IDecoyHitFeedback
{
    void PlayHit();
}

/// <summary>技能提供剩余时间和预警阶段，表现不负责结算或延长技能。</summary>
public interface IDecoyWarning
{
    void UpdateWarning(float remaining, float duration, bool urgent);
}

public partial class YuiHologram : CanvasGroup, IDecoyHitFeedback, IDecoyWarning
{
    [Export] public Node2D? Projection { get; set; }
    [Export] public string AnimationName { get; set; } = "idle";
    [Export] public HologramProfile Profile { get; set; } = new();
    [Export] public float ScanBottom { get; set; } = 55;
    [Export] public float ScanTop { get; set; } = -1350;
    [Export(PropertyHint.Range, "0,2000,1,or_greater")] public float BeamHalfWidth { get; set; } = 470;
    // 各诱饵分支仍通过 EffectSpawnConfig 独立覆盖预警颜色。
    [Export] public Color WarningColor { get; set; } = new(.55f, .98f, 1f, 1f);
    // 保留已有技能的根属性覆盖入口。只有写入覆盖值的实例才复制共享配置。
    private HologramProfile? _overrides;
    private HologramProfile Settings => _overrides ?? Profile;
    private HologramProfile Edit() => _overrides ??= (HologramProfile)Profile.Duplicate();

    [ExportGroup("Instance Overrides")]
    [Export(PropertyHint.Range, "0,2,0.01")] public float RevealSeconds { get => Settings.RevealSeconds; set => Edit().RevealSeconds = value; }
    [Export(PropertyHint.Range, "0,2,0.01")] public float HitSeconds { get => Settings.HitSeconds; set => Edit().HitSeconds = value; }
    [Export(PropertyHint.Range, "0,3,0.01")] public float HitInterval { get => Settings.HitInterval; set => Edit().HitInterval = value; }
    [Export(PropertyHint.Range, "0,64,0.5")] public float SeparationPixels { get => Settings.SeparationPixels; set => Edit().SeparationPixels = value; }
    [Export(PropertyHint.Range, "0.1,12,0.1")] public float WarningStartHz { get => Settings.WarningStartHz; set => Edit().WarningStartHz = value; }
    [Export(PropertyHint.Range, "0.1,12,0.1")] public float WarningEndHz { get => Settings.WarningEndHz; set => Edit().WarningEndHz = value; }
    [Export(PropertyHint.Range, "0.1,12,0.1")] public float UrgentStartHz { get => Settings.UrgentStartHz; set => Edit().UrgentStartHz = value; }
    [Export(PropertyHint.Range, "0.1,12,0.1")] public float UrgentEndHz { get => Settings.UrgentEndHz; set => Edit().UrgentEndHz = value; }

    private HologramVisualEffect? _effect;
    internal bool IsWarning => _effect?.IsWarning == true;
    internal bool IsUrgent => _effect?.IsUrgent == true;

    public override void _Ready()
    {
        if (!IsInstanceValid(Projection) || !IsAncestorOf(Projection) || Settings?.Surface == null || Settings.Composite == null)
        {
            SetProcess(false);
            return;
        }
        if (Projection!.HasMethod("play")) Projection.Call("play", AnimationName, true);
        _effect = new HologramVisualEffect(this, Projection, Settings, new(ScanBottom, ScanTop), BeamHalfWidth, WarningColor);
    }

    public void PlayHit()
    {
        _effect?.PlayHit();
        SetProcess(true);
    }

    public void UpdateWarning(float remaining, float duration, bool urgent) =>
        _effect?.UpdateWarning(remaining, duration, urgent);

    public override void _Process(double delta) => SetProcess(_effect?.Tick(delta) == true);
}
