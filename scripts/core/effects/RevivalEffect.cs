using Godot;
using Kuros.Managers;

namespace Kuros.Core.Effects;

/// <summary>在死亡裁决前使用。相同 EffectId 的实例共用本局的一次机会。</summary>
[GlobalClass]
public partial class RevivalEffect : ActorEffect
{
    [ExportGroup("Revival")]
    [Export(PropertyHint.Range, "0.01,1,0.01")] public float HealthRatio { get; set; } = .5f;
    [Export] public PackedScene? HealEffect { get; set; }

    internal int TryRevive(SamplePlayer target)
    {
        if (target.CurrentHealth != 0 || target.IsDowned || target.IsDeadOrDying || target.IsQueuedForDeletion()
            || (Actor != null && Actor != target) || IsQueuedForDeletion()
            || string.IsNullOrWhiteSpace(EffectId) || !float.IsFinite(HealthRatio) || HealthRatio <= 0) return 0;
        var saves = SaveManager.Instance;
        var run = saves?.ActiveRun;
        if (run == null && saves?.HasRunToFinish == true) return 0;
        var used = run?.UsedRevivals ?? target.StandaloneRevivals;
        if (!used.Add(EffectId)) return 0;
        return Mathf.Clamp(Mathf.RoundToInt(target.MaxHealth * Mathf.Min(HealthRatio, 1)), 1, target.MaxHealth);
    }

}
