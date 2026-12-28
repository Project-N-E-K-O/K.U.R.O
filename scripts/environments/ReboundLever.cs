using Godot;
using Kuros.Audio;
using Kuros.Companions;
using Kuros.Core;
using Kuros.Core.Interactions;

namespace Kuros.Environments;

/// <summary>一次按下开启计时，保持按下时补满，所有操作者松开后回弹。</summary>
[GlobalClass]
public partial class ReboundLever : WorldActionInteractable, IRunControl
{
    [Export(PropertyHint.Range, "0.1,60,0.1,or_greater")] public float ReturnSeconds { get; set; } = 5f;
    [Export] public CompanionInteractable2D? CompanionHandle { get; set; }
    [Export(PropertyHint.Range, "0,5,0.1,or_greater")] public float WarnAtSeconds { get; set; } = 1;
    [Export] public AudioCue? WarningCue { get; set; }
    /// <summary>没有音频管理器或预警素材时，沿用本地播放器。</summary>
    [Export] public AudioStreamPlayer2D? WarningSound { get; set; }
    private AudioPlayback? _warning;
    private AudioStreamPlayer2D? _localWarning;
    private GameActor? _operator;
    // 仅在新一轮放行和自然回弹到零时通知关联的宝箱。退役不属于超时。
    internal event System.Action<bool>? WindowFeedback;
    internal event System.Action? Pressed;
    private bool _pressed;
    public float Remaining { get; private set; }
    public long Cycle { get; private set; }
    public bool WindowOpen => IsEnabled && Remaining > 0;
    bool IRunControl.Available => IsEnabled && IsProcessing();
    bool IRunControl.Active => WindowOpen;
    public bool Held => _operator != null || CompanionHandle?.Holder != null;
    public bool IsWarning => WindowOpen && !Held && Remaining <= WarnAtSeconds;
    public float Fraction => Mathf.Clamp(Remaining / Duration, 0, 1);
    private float Duration => Mathf.Max(0.1f, ReturnSeconds);

    public override void _EnterTree()
    {
        base._EnterTree();
        if (IsInstanceValid(CompanionHandle)) CompanionHandle!.Activated += OnCompanionPress;
    }

    private void OnCompanionPress(P2CompanionController actor) => Press();
    protected override bool CanActivate(GameActor actor) => IsEnabled;
    protected override string GetPrompt(GameActor actor) => "[{KEY}]";
    protected override void PerformAction(GameActor actor)
    {
        _operator = actor;
        Press();
    }

    private void Press()
    {
        if (!IsEnabled) return;
        bool newWindow = !WindowOpen;
        if (newWindow) Cycle++;
        Remaining = Duration;
        Pressed?.Invoke();
        StopWarning();
        // 玩家与同伴都可接手。只有杆座已经开始回弹，下一次压下才会再响。
        if (!_pressed)
        {
            _pressed = true;
            if (AudioManager.Instance is { } audio && audio.Cooperation?.LeverPress is { } cue)
                audio.PlayAt(cue, this);
        }
        if (newWindow) WindowFeedback?.Invoke(true);
    }

    private void PlayWarning()
    {
        StopWarning();
        if (AudioManager.Instance is { } audio && WarningCue is { Stream: not null } cue)
        {
            // 房间过滤或并发限制拒播时，不允许通过本地播放器绕过。
            _warning = audio.PlayAt(cue, this);
            return;
        }
        var fallback = WarningSound;
        if (fallback == null || !WorldInteractionFocus.Valid(fallback) || fallback.Stream == null
            || !AudioManager.IsInListenerRoom(this)) return;
        _localWarning = fallback;
        fallback.Play();
    }

    private void StopWarning()
    {
        _warning?.Stop();
        _warning = null;
        if (IsInstanceValid(_localWarning)) _localWarning!.Stop();
        _localWarning = null;
    }

    public override void _ExitTree()
    {
        if (IsInstanceValid(CompanionHandle)) CompanionHandle!.Activated -= OnCompanionPress;
        _pressed = false;
        StopWarning();
        base._ExitTree();
    }

    public override void _Process(double delta)
    {
        base._Process(delta);
        if (!WindowOpen)
        {
            if (_warning != null || _localWarning != null) StopWarning();
            return;
        }
        if (_localWarning != null && !AudioManager.IsInListenerRoom(this)) StopWarning();
        if (WorldInteractionFocus.Suspended(this)) return;
        if (_operator != null && (!IsInteractionAvailable(_operator) || !Input.IsActionPressed(ActionName)))
            _operator = null;
        float previous = Remaining;
        Remaining = Held ? Duration : Mathf.Max(0, Remaining - (float)delta);
        if (_pressed && !Held)
        {
            _pressed = false;
            if (AudioManager.Instance is { } audio && audio.Cooperation?.LeverRelease is { } cue)
                audio.PlayAt(cue, this);
        }
        if (previous > WarnAtSeconds && IsWarning) PlayWarning();
        else if (!WindowOpen)
        {
            StopWarning();
            WindowFeedback?.Invoke(false);
        }
    }

    public void Retire()
    {
        IsEnabled = false;
        _pressed = false;
        StopWarning();
        _operator = null;
        Remaining = 0;
        if (CompanionHandle == null) return;
        CompanionHandle.Enabled = false;
        CompanionHandle.Holder?.Tasks?.CompleteHold(CompanionHandle);
    }
}
