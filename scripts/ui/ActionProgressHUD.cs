using Godot;

namespace Kuros.UI;

/// <summary>显示最近开始的操作。计时和结果由发起方决定。</summary>
[GlobalClass]
public partial class ActionProgressHUD : CanvasLayer
{
    [Export] public ProgressBar Progress { get; set; } = null!;
    [Export] public Label Title { get; set; } = null!;
    [Export] public Label Percent { get; set; } = null!;
    [Export(PropertyHint.Range, "0,1,0.01,or_greater")] public float FadeInSeconds { get; set; } = .12f;
    [Export(PropertyHint.Range, "0,1,0.01,or_greater")] public float FadeOutSeconds { get; set; } = .1f;

    private Node? _source;
    private Tween? _fade;
    internal bool Active => _source != null;

    public override void _Ready() => ResetView();

    public void Begin(Node source, string title)
    {
        if (!IsInsideTree() || !IsInstanceValid(source) || !source.IsInsideTree() || source.IsQueuedForDeletion()) return;
        Detach();
        _source = source;
        source.TreeExiting += EndCurrent;
        Title.Text = title;
        Report(source, 0);
        Progress.Show();
        Progress.Modulate = new Color(Progress.Modulate, 0f);
        FadeTo(1f, FadeInSeconds);
    }

    public void Report(Node source, double fraction)
    {
        if (_source == null || source != _source || !double.IsFinite(fraction)) return;
        fraction = System.Math.Clamp(fraction, 0, 1);
        Progress.Ratio = fraction;
        Percent.Text = $"{(int)(fraction * 100)}%";
    }

    public void End(Node source)
    {
        if (_source != null && source == _source) EndCurrent();
    }

    private void EndCurrent()
    {
        Detach();
        FadeTo(0, FadeOutSeconds);
    }

    private void FadeTo(float alpha, float seconds)
    {
        if (seconds <= 0)
        {
            Progress.Modulate = new Color(Progress.Modulate, alpha);
            if (alpha == 0) ResetView();
            return;
        }
        _fade = CreateTween();
        _fade.TweenProperty(Progress, "modulate:a", alpha, seconds);
        if (alpha == 0) _fade.TweenCallback(Callable.From(ResetView));
    }

    private void ResetView()
    {
        Progress.Hide();
        Progress.Ratio = 0;
        Title.Text = "";
        Percent.Text = "0%";
    }

    private void Detach()
    {
        if (IsInstanceValid(_source)) _source.TreeExiting -= EndCurrent;
        _source = null;
        _fade?.Kill();
        _fade = null;
    }

    public override void _ExitTree()
    {
        Detach();
        ResetView();
    }
}
