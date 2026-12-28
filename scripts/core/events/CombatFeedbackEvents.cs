using System;
using Godot;

namespace Kuros.Core.Events;

/// <summary>战斗表现只消费已发生的事件，不参与生成、伤害、打断和选招判定。</summary>
internal static class CombatFeedbackEvents
{
    internal static event Action<Node2D, bool>? BattleChanged;
    internal static event Action<SampleEnemy>? EnemySpawned;
    internal static event Action<GameActor>? ShieldBlocked;
    internal static event Action<Node, Node2D?>? WarningChanged;

    internal static void SetBattle(Node2D source, bool active) => BattleChanged?.Invoke(source, active);

    // 仅由实际生成者在定位完成后通知，避免预热、房间预装和重新挂载误报出场。
    internal static void ReportSpawn(Node instance)
    {
        if (!Engine.IsEditorHint() && instance is SampleEnemy enemy)
            EnemySpawned?.Invoke(enemy);
    }

    internal static void ReportShieldBlock(GameActor actor) => ShieldBlocked?.Invoke(actor);

    // 由同一攻击实例结束自己的预警。多个敌人或同一敌人的不同招式互不抢占句柄。
    internal static void SetWarning(Node attack, Node2D? source) => WarningChanged?.Invoke(attack, source);
}
