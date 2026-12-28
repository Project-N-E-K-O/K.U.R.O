using Godot;
using Kuros.Builds.BuildCore;

namespace Kuros.UI;

/// <summary>投影头像、电量和强化进度。扫描进度环留在地面。</summary>
[GlobalClass]
public partial class ReplicaGauge : Control
{
    [Export] public Node2D Art { get; set; } = null!;
    [Export] public ColorRect Disk { get; set; } = null!;
    [Export] public Label Percent { get; set; } = null!;
    [Export] public Color WarningColor { get; set; } = new("ffbd6b");
    [Export] public Color LockedColor { get; set; } = new("e1545b");
    [Export(PropertyHint.Range, "0,8,0.5,suffix:px")] public float LockShakePixels { get; set; } = 4f;
    [Export(PropertyHint.Range, "0.1,0.5,0.01,suffix:s")] public float LockShakeSeconds { get; set; } = .24f;

    private static readonly StringName ScanParameter = "scan_progress";
    private static readonly StringName OverloadParameter = "overload";
    private readonly record struct Indicators(int Portrait, bool Deployed, Vector2 Optimization,
        int Calibration, bool Exhausted, bool LowBattery, bool Focused);
    private Indicators? _indicators;
    private int _percent = -1;
    private float _scan = -2f, _overload = -1f;

    private uint _seenAttempts;
    private float _shakeRemaining;
    private Vector2 _shakeOrigin;

    private void UpdateLockShake(ReplicaCoreEffect core, float delta, bool snap)
    {
        bool rejected = _seenAttempts != core.LockedDeployAttempts;
        _seenAttempts = core.LockedDeployAttempts;
        if (snap || !core.Exhausted || core.Scanning || _seenAttempts == 0 || LockShakePixels <= 0 || LockShakeSeconds <= 0)
        {
            if (_shakeRemaining > 0) Art.Position = _shakeOrigin;
            _shakeRemaining = 0;
            return;
        }

        // 只移动整组画面，保留面板的跟随位置。连按从原点重新播放，偏移不累加。
        if (rejected)
        {
            if (_shakeRemaining <= 0) _shakeOrigin = Art.Position;
            _shakeRemaining = LockShakeSeconds;
        }
        else if (_shakeRemaining > 0) _shakeRemaining = Mathf.Max(0, _shakeRemaining - delta);
        else return;

        float t = 1f - _shakeRemaining / LockShakeSeconds;
        float x = LockShakePixels * (1f - t) * Mathf.Cos(Mathf.Tau * 2.5f * t);
        Art.Position = _shakeOrigin + Vector2.Right * Mathf.Round(x);
    }

    internal void UpdateReplica(ReplicaCoreEffect core, float delta, bool snap = false)
    {
        UpdateLockShake(core, delta, snap);
        int percent = Mathf.CeilToInt(core.Battery * 100f);
        if (percent != _percent)
        {
            _percent = percent;
            Percent.Text = $"{percent}%";
        }

        var material = (ShaderMaterial)Disk.Material;
        float limit = core.ScanSavingsLimit;
        var optimization = new Vector2(Mathf.Min(core.ScanSavings, limit), limit);
        var state = new Indicators(core.PortraitIndex, core.Deployed, optimization, core.Calibrations,
            core.Exhausted, core.Battery <= core.WarningAt, core.CanScan);
        if (_indicators != state)
        {
            _indicators = state;
            var alert = state.Exhausted ? LockedColor : WarningColor;
            Percent.SelfModulate = state.Exhausted || state.LowBattery ? alert : Colors.White;
            material.SetShaderParameter("portrait_index", state.Portrait);
            material.SetShaderParameter("deployed", state.Deployed);
            material.SetShaderParameter("optimization", state.Optimization);
            material.SetShaderParameter("calibrations", state.Calibration);
            material.SetShaderParameter("exhausted", state.Exhausted);
            material.SetShaderParameter("low_battery", state.LowBattery);
            material.SetShaderParameter("alert_color", alert);
            material.SetShaderParameter("focused", state.Focused);
        }

        float scan = core.Scanning ? core.ScanProgress : -1f;
        if (_scan != scan)
        {
            _scan = scan;
            material.SetShaderParameter(ScanParameter, scan);
        }
        // 过载是重开加价窗口，不是部署冷却。只在下沿显示逐渐缩短的橙色刻度。
        float overload = core.OverloadSeconds > 0 && core.NextSinglePercent > 0
            ? Mathf.Clamp((float)core.OverloadRemaining / core.OverloadSeconds, 0f, 1f) : 0f;
        if (_overload != overload)
        {
            _overload = overload;
            material.SetShaderParameter(OverloadParameter, overload);
        }
    }
}
