using Godot;
using Kuros.Core;

namespace Kuros.Fx;

/// <summary>每个投影独立维护扫描、受击和预警进度。骨架动作和生命周期由调用方维护。</summary>
public sealed class HologramVisualEffect
{
    private readonly HologramProfile _profile;
    private readonly ShaderMaterial _composite;
    private double _age;
    private readonly float _revealSeconds;
    private double _sinceHit = double.PositiveInfinity;
    private float _warningRemaining;
    private float _warningCycles;
    internal bool IsWarning { get; private set; }
    internal bool IsUrgent { get; private set; }

    internal HologramVisualEffect(CanvasGroup group, Node2D spine, HologramProfile profile,
        Vector2 limits, float halfWidth, Color? warningColor = null, float? revealSeconds = null)
    {
        _profile = profile;
        _revealSeconds = revealSeconds ?? profile.RevealSeconds;
        spine.Set("normal_material", profile.Surface);
        _composite = (ShaderMaterial)profile.Composite.Duplicate();
        group.Material = _composite;
        _composite.SetShaderParameter("scan_limits", limits);
        _composite.SetShaderParameter("beam_half_width", halfWidth);
        _composite.SetShaderParameter("separation_px", profile.SeparationPixels);
        if (warningColor is Color color) _composite.SetShaderParameter("warning_color", color);
        float margin = Mathf.Ceil(profile.SeparationPixels * 1.33f + _composite.GetShaderParameter("outline_size").AsSingle()) + 2;
        group.FitMargin = Mathf.Max(group.FitMargin, margin);
        group.ClearMargin = Mathf.Max(group.ClearMargin, margin);
        Tick(0);
    }

    internal static void Attach(GameActor actor, HologramProfile profile, float opacity, Sprite2D? weapon, float revealSeconds)
    {
        if (actor.VisualGroup is not { } group || actor.ResolveSpineSprite() is not { } spine ||
            !group.IsAncestorOf(spine) || profile.Surface == null || profile.Composite == null) return;
        var skeleton = spine.Call("get_skeleton").AsGodotObject();
        if (skeleton == null) return;
        var bounds = group.GlobalTransform.AffineInverse() * spine.GlobalTransform * skeleton.Call("get_bounds").AsRect2();
        bounds = bounds.HasArea() && bounds.IsFinite() ? bounds.Grow(bounds.Size.Y * .04f) : profile.FallbackScanBounds;
        group.SelfModulate = new Color(1, 1, 1, opacity);
        group.Hologram = new HologramVisualEffect(group, spine, profile,
            new Vector2(bounds.End.Y, bounds.Position.Y), Mathf.Max(Mathf.Abs(bounds.Position.X), Mathf.Abs(bounds.End.X)),
            revealSeconds: revealSeconds);
        if (weapon != null) weapon.Material = profile.Surface;
    }

    public static void PlayHit(GameActor actor)
    {
        if (GodotObject.IsInstanceValid(actor) && GodotObject.IsInstanceValid(actor.VisualGroup))
            actor.VisualGroup!.Hologram?.PlayHit();
    }

    internal void PlayHit()
    {
        if (_profile.HitSeconds <= 0 || _sinceHit < Mathf.Max(_profile.HitInterval, _profile.HitSeconds)) return;
        _sinceHit = 0;
        Tick(0);
    }

    internal void UpdateWarning(float remaining, float duration, bool urgent)
    {
        if (duration <= 0 || (IsUrgent && !urgent)) return;
        remaining = Mathf.Clamp(remaining, 0, duration);
        // 缩短倒计时时只切换频率。被跳过的秒数不能算进脉冲相位。
        if (!IsWarning || urgent != IsUrgent)
        {
            IsWarning = true;
            IsUrgent = urgent;
            _warningRemaining = urgent ? remaining : duration;
        }
        if (remaining > _warningRemaining) return;
        float start = urgent ? Mathf.Max(_profile.WarningEndHz, _profile.UrgentStartHz) : _profile.WarningStartHz;
        float end = Mathf.Max(start, urgent ? _profile.UrgentEndHz : _profile.WarningEndHz);
        float progress = 1f - (_warningRemaining + remaining) / (2f * duration);
        _warningCycles += (_warningRemaining - remaining) * Mathf.Lerp(start, end, progress);
        _warningRemaining = remaining;
        float pulse = .5f + .5f * Mathf.Cos(Mathf.Tau * _warningCycles);
        _composite.SetShaderParameter("warning_pulse", pulse * pulse);
    }

    internal bool Tick(double delta)
    {
        if (delta > 0 && _age >= _revealSeconds && _sinceHit >= Mathf.Max(_profile.HitInterval, _profile.HitSeconds))
            return false;
        _age += delta;
        _sinceHit += delta;
        float reveal = _revealSeconds > 0 ? Mathf.Min(1, (float)(_age / _revealSeconds)) : 1;
        float hit = _profile.HitSeconds > 0 ? Mathf.Min(1, (float)(_sinceHit / _profile.HitSeconds)) : 1;
        _composite.SetShaderParameter("reveal", reveal);
        _composite.SetShaderParameter("disruption", hit);
        return reveal < 1 || _sinceHit < Mathf.Max(_profile.HitInterval, _profile.HitSeconds);
    }
}
