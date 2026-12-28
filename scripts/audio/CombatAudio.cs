using System.Collections.Generic;
using Godot;
using Kuros.Core;
using Kuros.Core.Events;

namespace Kuros.Audio;

/// <summary>一次伤害只取一个结算音。护盾与预热使用各自的实际触发事件。</summary>
public partial class CombatAudio : Node
{
    [Export] public AudioCue? BattleStart { get; set; }
    [Export] public AudioCue? BattleEnd { get; set; }
    [Export] public AudioCue? Spawn { get; set; }
    [Export] public AudioCue? EnemyHit { get; set; }
    [Export] public AudioCue? PlayerHurt { get; set; }
    [Export] public AudioCue? EnemyDefeat { get; set; }
    [Export] public AudioCue? PlayerDefeat { get; set; }
    [Export] public AudioCue? Counter { get; set; }
    [Export] public AudioCue? Shield { get; set; }
    [Export] public AudioCue? Warning { get; set; }

    private readonly record struct PendingHit(GameActor Target, GameActor Attacker, AudioCue? Cue,
        World2D World, Vector2 Position);
    private readonly List<PendingHit> _hits = new();
    private readonly Dictionary<Node, AudioPlayback> _warnings = new();

    public override void _EnterTree()
    {
        CombatFeedbackEvents.BattleChanged += OnBattleChanged;
        CombatFeedbackEvents.EnemySpawned += OnSpawn;
        GameActor.AnyDamageTaken += OnDamage;
        DamageEventBus.PublicationEnded += OnDamageSettled;
        CombatChallengeEvents.CounterSucceeded += OnCounter;
        CombatFeedbackEvents.ShieldBlocked += OnShieldBlocked;
        CombatFeedbackEvents.WarningChanged += OnWarning;
    }

    public override void _ExitTree()
    {
        CombatFeedbackEvents.BattleChanged -= OnBattleChanged;
        CombatFeedbackEvents.EnemySpawned -= OnSpawn;
        GameActor.AnyDamageTaken -= OnDamage;
        DamageEventBus.PublicationEnded -= OnDamageSettled;
        CombatChallengeEvents.CounterSucceeded -= OnCounter;
        CombatFeedbackEvents.ShieldBlocked -= OnShieldBlocked;
        CombatFeedbackEvents.WarningChanged -= OnWarning;
        foreach (var playback in _warnings.Values) playback.Stop();
        _warnings.Clear();
        _hits.Clear();
    }

    private void OnDamage(GameActor target, GameActor? attacker, int damage)
    {
        // 非角色物件也会广播 AnyDamageTaken，且受击方为空，交给物件自身的材质反馈。
        if (damage <= 0 || !IsInstanceValid(target) || !target.IsInsideTree()) return;
        bool defeated = target.CurrentHealth <= 0 && !target.IsDowned;
        if (target is SamplePlayer)
        {
            Play(defeated ? PlayerDefeat ?? PlayerHurt : PlayerHurt, target);
            return;
        }
        if (target is not SampleEnemy) return;
        var cue = defeated ? EnemyDefeat ?? EnemyHit : EnemyHit;
        if (attacker == null)
        {
            Play(cue, target);
            return;
        }

        // 扣血通知在本次 DamageEventBus.Publish 之前。等同步打断结果到达后才请求播放，
        // 防止普通音先占用通道或消耗合并间隔。保留受击瞬间的位置，致死后目标可以已释放。
        _hits.Add(new(target, attacker, cue, target.GetWorld2D(), target.GlobalPosition));
    }

    private void OnCounter(GameActor target, GameActor? attacker)
    {
        if (Counter?.Stream == null || target is not SampleEnemy) return;
        int i = FindHit(target, attacker);
        if (i >= 0) _hits[i] = _hits[i] with { Cue = Counter };
        else Play(Counter, target);
    }

    private int FindHit(GameActor target, GameActor? attacker)
    {
        for (int i = _hits.Count - 1; i >= 0; --i)
            if (_hits[i].Target == target && _hits[i].Attacker == attacker) return i;
        return -1;
    }

    private void OnDamageSettled(GameActor attacker, GameActor target, int damage)
    {
        int i = FindHit(target, attacker);
        if (i < 0) return;
        var hit = _hits[i];
        _hits.RemoveAt(i);
        if (hit.Cue?.Stream != null)
            AudioManager.Instance?.PlayOneShotAt(hit.Cue, hit.World, hit.Position);
    }

    private static AudioPlayback? Play(AudioCue? cue, Node2D source) =>
        cue?.Stream == null ? null : AudioManager.Instance?.PlayAt(cue, source);

    private void OnBattleChanged(Node2D source, bool active) => Play(active ? BattleStart : BattleEnd, source);
    private void OnSpawn(SampleEnemy enemy)
    {
        if (enemy.PlaySpawnSound) Play(Spawn, enemy);
    }
    private void OnShieldBlocked(GameActor actor) => Play(Shield, actor);

    private void OnWarning(Node attack, Node2D? source)
    {
        if (_warnings.Remove(attack, out var previous)) previous.Stop();
        if (source != null && Play(Warning, source) is { } playback)
            _warnings.Add(attack, playback);
    }
}
