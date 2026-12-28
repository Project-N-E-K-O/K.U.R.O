using Godot;

namespace Kuros.Effects;

/// <summary>由角色状态控制的可选眩晕表现。具体场景负责自身的动画和挂点。</summary>
[GlobalClass]
public abstract partial class StunVisualEffect : Node2D
{
    public abstract void Play();
    public abstract void Stop();
}

/// <summary>只停止本次实际播放的实例，避免引用更换后误停其他特效。</summary>
internal sealed class StunVisualPlayback
{
    private StunVisualEffect? _active;

    public void Start(Node actor, StunVisualEffect? effect)
    {
        Stop();
        if (effect == null || !GodotObject.IsInstanceValid(effect) || effect.IsQueuedForDeletion()
            || !effect.IsInsideTree() || !actor.IsAncestorOf(effect)) return;
        _active = effect;
        effect.TreeExiting += Stop;
        effect.Play();
    }

    public void Stop()
    {
        var effect = _active;
        _active = null;
        if (effect == null || !GodotObject.IsInstanceValid(effect)) return;
        effect.TreeExiting -= Stop;
        effect.Stop();
    }
}
