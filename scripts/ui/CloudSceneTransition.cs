using Godot;
using Kuros.Systems.Cutscene;
using System.Threading.Tasks;

namespace Kuros.UI;

/// <summary>挂在 SceneTree 根下，覆盖换场空帧；由新楼层就绪信号启动向上退场。</summary>
public partial class CloudSceneTransition : CanvasLayer
{
    private const string NodeName = "CloudSceneTransition";
    private const string ScenePath = "res://scenes/ui/CloudSceneTransition.tscn";
    private bool _revealing;
    private Node? _source;
    private string _destination = "";
    // 此对象仅由本次遮罩和目标场景管理器共享，揭幕早于触发区时仍能传递一次。
    internal sealed class Arrival
    {
        internal bool Skipped;
        internal float HoldProgress;
        internal bool Revealed;
    }
    private Arrival? _arrival;

    internal Arrival? ClaimArrival(CutsceneManager manager)
    {
        var scene = GetTree().CurrentScene;
        if (scene == null || scene == _source || scene.SceneFilePath != _destination
            || !scene.IsAncestorOf(manager) || IsQueuedForDeletion() || _claimed) return null;
        _claimed = true;
        return _arrival;
    }
    private bool _claimed;

    public static CloudSceneTransition? Find(SceneTree tree)
        => tree.Root.GetNodeOrNull<CloudSceneTransition>(NodeName);

    internal static async Task<CloudSceneTransition> CoverAsync(SceneTree tree, string destination,
        CutsceneContext context)
    {
        if (Find(tree) is { } previous)
        {
            tree.Root.RemoveChild(previous);
            previous.QueueFree();
        }
        var cover = GD.Load<PackedScene>(ScenePath).Instantiate<CloudSceneTransition>();
        cover._source = tree.CurrentScene;
        cover._destination = destination;
        tree.Root.AddChild(cover);
        await cover.AnimateAsync("cover", context);
        return cover;
    }

    // 云层盖满后可能还在等待首层资源，换场前才截取最终的长按进度。
    internal void CaptureArrival(CutsceneContext context)
        => _arrival = new Arrival { Skipped = context.IsSkipping, HoldProgress = context.Manager.SkipHoldProgress };

    public override void _Process(double delta)
    {
        // 用户返回菜单或意外进入其他场景时，不遗留跨场景遮罩。
        var current = GetTree().CurrentScene;
        if (_destination.Length > 0 && current != null && current != _source && current.SceneFilePath != _destination)
            QueueFree();
    }

    public async Task RevealAsync()
    {
        if (_revealing || !IsInsideTree()) return;
        _revealing = true;
        await AnimateAsync("reveal");
        if (IsInstanceValid(this)) QueueFree();
    }

    public override void _ExitTree()
    {
        if (_arrival != null) _arrival.Revealed = true;
    }

    private async Task AnimateAsync(StringName animation, CutsceneContext? source = null)
    {
        var player = GetNode<AnimationPlayer>("AnimationPlayer");
        player.Play(animation);
        player.Advance(0);

        // 使用真实时间，过场不受暂停或战斗慢动作影响。
        ulong start = Time.GetTicksMsec();
        double duration = player.CurrentAnimationLength;
        while (IsInsideTree())
        {
            double elapsed = source?.IsSkipping == true || _arrival?.Skipped == true
                ? duration : (Time.GetTicksMsec() - start) / 1000.0;
            player.Seek(System.Math.Min(elapsed, duration), update: true);
            if (elapsed >= duration) return;
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            if (!IsInstanceValid(this)) return;
        }
    }
}
