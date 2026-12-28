using System;
using Godot;
using Kuros.Core;
using Kuros.Core.Effects;

namespace Kuros.Fx;

/// <summary>视觉结束时回收爆炸，衍生特效独立留在原父节点。</summary>
public partial class ExplosionEffect : Node2D, IAttackContextReceiver
{
    [Export] public InkBlast? Visual { get; set; }
    [Export] public EffectSpawnConfig[] SpawnOnDestroyEntries { get; set; } = Array.Empty<EffectSpawnConfig>();
    [Export] public Vector2 SpawnOffset { get; set; }
    [Export] public bool ScaleSpawnWithSelf { get; set; }
    [Export(PropertyHint.Range, "0,10,0.01")] public float SpawnDelay { get; set; }

    [ExportGroup("Appearance")]
    /// <summary>相对 InkBlast 自身绘制直径的倍率，包含烟、火和碎片。</summary>
    [Export(PropertyHint.Range, "0.01,5,0.001,or_greater")] public float BlastScale { get; set; } = 1f;
    /// <summary>相对地面阴影原始大小的倍率。开启 ScaleSpawnWithSelf 时还会叠加根节点缩放。</summary>
    [Export(PropertyHint.Range, "0.01,5,0.001,or_greater")] public float ShadowScale { get; set; } = 1f;

    public GameActor? Attacker { get; set; }
    public AttackContext? AttackContext { get; set; }

    private double _elapsed;

    public override void _Ready()
    {
        if (Visual == null || !IsAncestorOf(Visual))
        {
            GD.PushWarning($"{GetPath()}: 缺少爆炸视觉子节点");
            QueueFree();
            return;
        }

        Visual.Diameter *= BlastScale;
        Visual.Finished += OnFinished;
        Visual.TreeExiting += OnVisualExiting;
        if (!Visual.AutoPlay) Visual.Play();
        SetProcess(SpawnDelay > 0);
    }

    // 与视觉使用相同的帧时间，随节点暂停或卸载。
    public override void _Process(double delta)
    {
        _elapsed += delta;
        if (_elapsed < SpawnDelay) return;
        SetProcess(false);
        SpawnEffects();
    }

    private void SpawnEffects()
    {
        if (IsQueuedForDeletion()) return;
        SecondaryEffectSpawner.Spawn(this, GetParent(), SpawnOnDestroyEntries,
            SpawnOffset, ScaleSpawnWithSelf, Attacker, ShadowScale);
    }

    private void OnFinished()
    {
        if (SpawnDelay <= 0) SpawnEffects();
        QueueFree();
    }

    private void OnVisualExiting()
    {
        if (!IsQueuedForDeletion()) QueueFree();
    }
}
