using Godot;
using Kuros.Core;
using Kuros.Core.Effects;
using Kuros.Core.Interactions;
using Kuros.Fx;
using Kuros.Scenes;
using System.Collections.Generic;

namespace Kuros.Companions;

[GlobalClass]
public partial class P2DecoySkillHandler : P2TreatmentHandler
{
    [Export(PropertyHint.Range, "0.1,30,0.1")] public float Duration { get; set; } = 8;
    [Export(PropertyHint.Range, "1,5000,10,or_greater")] public float TriggerRadius { get; set; } = 1200;
    [Export(PropertyHint.Range, "1,5000,10,or_greater")] public float Radius { get; set; } = 900;
    [Export(PropertyHint.Range, "10,1000,10")] public float SampleSpacing { get; set; } = 200;
    [Export(PropertyHint.Range, "10,200,5")] public float GroundProbeSpacing { get; set; } = 40;
    [Export(PropertyHint.Range, "0,10,1")] public int DetourRings { get; set; } = 4;
    [Export(PropertyHint.Range, "0.05,5,0.05")] public float RetrySeconds { get; set; } = .5f;
    // 每个装备槽持有独立的运行时处理器，重试不影响技能冷却。
    private double _retryAt;
    [Export] public EffectSpawnConfig? Hologram { get; set; }
    /// <summary>包含在持续时间内的自然结束预警。0 表示不闪烁。</summary>
    [ExportGroup("Warning")]
    [Export(PropertyHint.Range, "0,10,0.05,or_greater")] public float NaturalWarningSeconds { get; set; }
    /// <summary>首次玩家指令后的最大等待时间，不延长原持续时间。0 表示立即结束。</summary>
    [Export(PropertyHint.Range, "0,5,0.05,or_greater")] public float CommandWarningSeconds { get; set; }
    [ExportGroup("Flash")]
    [Export] public float FlashRadius { get; set; }
    [Export] public float StunSeconds { get; set; }
    [ExportGroup("End Effects")]
    [Export] public EffectSpawnConfig[] EndEffects { get; set; } = System.Array.Empty<EffectSpawnConfig>();

    public override string GetHandlerTypeNormalized() => "decoy";
    internal override bool AutomaticOnly => true;
    internal override void ScalePower(float scale) => Duration *= scale;

    internal override bool Automatic(P2SupportExecutor executor)
    {
        var actor = executor.Actor;
        bool stationary = actor.CanSupportAtStandby;
        if (executor.SkillTime < _retryAt || !(stationary || actor.CanApproachForSupport) || Duration <= 0 ||
            Radius <= 0 || TriggerRadius <= 0 || !WorldInteractionFocus.Valid(actor.SkillHitArea)) return false;
        float trigger = stationary ? Mathf.Min(TriggerRadius, Radius) : TriggerRadius;
        float radiusSq = trigger * trigger;
        foreach (var node in executor.GetTree().GetNodesInGroup("enemies"))
            if (node is SampleEnemy enemy && IsEligible(enemy, executor)
                && enemy.GlobalPosition.DistanceSquaredTo(actor.GlobalPosition) <= radiusSq)
                return true;
        return false;
    }

    internal override void StartAutomatic(P2SupportExecutor executor, P2SupportSkillDefinition skill)
    {
        if (executor.Actor.StandbyOrder.HasValue)
        {
            executor.ApproachForSupport(skill, this, executor.Actor.GlobalPosition);
            return;
        }
        if (!RoomScope2D.TryResolve(executor.Actor, out var room)
            || FindDecoyPoint(executor, room, out var waypoint) is not { } point)
        {
            RetryLater(executor);
            return;
        }

        bool CanMove(Vector2 from, Vector2 to)
        {
            if (RoomScope2D.TryResolve(executor.Actor, out var current) && current == room
                && RoomScope2D.TryResolve(executor.Player, out var patientRoom) && patientRoom == room
                && Path.ClearSegment(executor.Player, room, from, to)) return true;
            return RetryLater(executor);
        }
        executor.ApproachForSupport(skill, this, point, waypoint, CanMove);
    }

    private bool RetryLater(P2SupportExecutor executor)
    {
        _retryAt = executor.SkillTime + RetrySeconds;
        return false;
    }

    internal override bool CanContinue(P2SupportExecutor executor)
    {
        if (executor.Actor.Treatment?.FixedTarget is not { } target) return false;
        foreach (var node in executor.GetTree().GetNodesInGroup("enemies"))
            if (node is SampleEnemy enemy && IsEligible(enemy, executor)
                && enemy.GlobalPosition.DistanceSquaredTo(target) <= Radius * Radius) return true;
        return RetryLater(executor);
    }

    internal override bool Apply(P2SupportExecutor executor, P2SkillChoice choice, out string detail)
    {
        detail = "诱饵落点已失效";
        var actor = executor.Actor;
        if (!WorldInteractionFocus.Valid(actor.SkillHitArea) || Duration <= 0 || Radius <= 0
            || !RoomScope2D.TryResolve(actor, out var room) || !P2SupportPath.IsPointClear(executor.Player, room, actor.GlobalPosition))
            return RetryLater(executor);
        detail = "附近没有可吸引的敌人";
        var owner = new object();
        var affected = new List<SampleEnemy>();
        void AttractNearby()
        {
            foreach (var node in executor.GetTree().GetNodesInGroup("enemies"))
                if (node is SampleEnemy enemy && !affected.Contains(enemy) && IsEligible(enemy, executor)
                    && enemy.GlobalPosition.DistanceSquaredTo(actor.GlobalPosition) <= Radius * Radius
                    && enemy.TryDistract(owner, actor, actor.SkillHitArea!))
                    affected.Add(enemy);
        }
        AttractNearby();
        if (affected.Count == 0) return RetryLater(executor);

        var hologram = SpawnEffect(Hologram, actor, executor.Player, actor.GlobalPosition);
        var decoyOrigin = actor.GlobalPosition;
        long? standby = actor.StandbyOrder;
        void Keep()
        {
            for (int i = affected.Count - 1; i >= 0; i--)
            {
                var enemy = affected[i];
                if (WorldInteractionFocus.Valid(enemy) && !enemy.IsDeadOrDying && enemy.CombatTarget == actor
                    && executor.InRoom(enemy)) continue;
                if (GodotObject.IsInstanceValid(enemy)) enemy.ReleaseDistraction(owner);
                affected.RemoveAt(i);
            }
            AttractNearby();
            FaceNearest(actor, affected);
        }
        // 预警和到期共用技能时钟。分支只配置两段窗口，基础诱饵默认均为零。
        float Window(float seconds) => float.IsFinite(seconds) ? Mathf.Clamp(seconds, 0, Duration) : 0;
        float natural = Window(NaturalWarningSeconds);
        float urgent = Window(CommandWarningSeconds);
        void Warn(double remaining, bool commanded)
        {
            float window = commanded ? urgent : natural;
            if (window > 0 && (float)remaining <= window && hologram is IDecoyWarning warning && WorldInteractionFocus.Valid(hologram))
                warning.UpdateWarning((float)remaining, window, commanded);
        }
        bool KeepDecoy(double remaining, bool commanded)
        {
            if (!actor.IsDecoyActive || (!commanded && !actor.MatchesSupportOrder(standby))
                || actor.Flight != null) return false;
            Keep();
            Warn(remaining, commanded);
            return true;
        }
        void End(P2SkillEnd reason)
        {
            foreach (var enemy in affected)
                if (GodotObject.IsInstanceValid(enemy)) enemy.ReleaseDistraction(owner);
            affected.Clear();
            if (WorldInteractionFocus.Valid(hologram))
            {
                hologram!.Visible = false;
                P2SupportExecutor.FreeVisual(hologram);
            }
            if (!GodotObject.IsInstanceValid(actor)) return;
            var next = actor.EndDecoy(reason);
            if (reason == P2SkillEnd.Cancelled) return;
            ApplyEndEffects(executor, actor, decoyOrigin);
            next?.Invoke();
        }
        var interrupt = executor.TrackCommandInterruptible(choice.Skill, Duration, urgent, KeepDecoy, End);
        actor.BeginDecoy(hologram, interrupt, urgent > 0);
        Warn(Duration, false);
        FaceNearest(actor, affected);
        detail = $"诱饵吸引 ×{affected.Count}";
        return true;
    }

    private void ApplyEndEffects(P2SupportExecutor executor, P2CompanionController actor, Vector2 origin)
    {
        if (StunSeconds > 0 && FlashRadius > 0) ApplyFlash(executor, actor, origin);
        var parent = actor.GetParent() ?? actor;
        foreach (var entry in EndEffects)
            SpawnEffect(entry, parent, executor.Player, origin);
    }

    private void ApplyFlash(P2SupportExecutor executor, P2CompanionController actor, Vector2 origin)
    {
        float radiusSq = FlashRadius * FlashRadius;
        foreach (var node in executor.GetTree().GetNodesInGroup("enemies"))
        {
            if (node is not SampleEnemy enemy || !WorldInteractionFocus.Valid(enemy) || enemy.IsDeadOrDying
                || !enemy.IsVisibleInTree() || !executor.InRoom(enemy)) continue;
            if (enemy.GlobalPosition.DistanceSquaredTo(origin) > radiusSq) continue;
            if (enemy.ActiveImmunities.HasFlag(ImmunityFlags.Stun)) continue;
            var effects = enemy.EffectController;
            if (effects == null) continue;
            if (effects.GetEffect("yui_decoy_stun") is { } existing) existing.Refresh();
            else enemy.ApplyEffect(new FreezeEffect { EffectId = "yui_decoy_stun", Duration = StunSeconds });
        }
    }

    private static Node2D? SpawnEffect(EffectSpawnConfig? entry, Node parent, SamplePlayer player, Vector2 origin)
    {
        if (entry?.Scene?.CanInstantiate() != true) return null;
        var instance = entry.InstantiateNode();
        if (instance is not Node2D effect)
        {
            instance?.Free();
            GD.PushWarning($"诱饵特效需要 Node2D 根节点 {entry.Scene.ResourcePath}");
            return null;
        }
        if (effect is IAttackerProvider provider) provider.Attacker = player;
        // 在入树前定位，确保特效的 _Ready 读到实际施放位置。
        var point = origin + entry.ResolveOffset(Vector2.Zero);
        effect.Position = !effect.TopLevel && parent is Node2D space ? space.ToLocal(point) : point;
        parent.AddChild(effect);
        return effect;
    }

    private static void FaceNearest(P2CompanionController actor, List<SampleEnemy> affected)
    {
        SampleEnemy? nearest = null;
        float best = float.MaxValue;
        foreach (var enemy in affected)
        {
            if (!WorldInteractionFocus.Valid(enemy) || enemy.IsDeadOrDying) continue;
            float distance = enemy.GlobalPosition.DistanceSquaredTo(actor.GlobalPosition);
            if (distance >= best) continue;
            best = distance;
            nearest = enemy;
        }
        if (nearest == null) return;
        float dx = nearest.GlobalPosition.X - actor.GlobalPosition.X;
        if (Mathf.Abs(dx) >= 0.1f) actor.SetVisualFacing(dx > 0f);
    }

    private static bool IsEligible(SampleEnemy? enemy, P2SupportExecutor executor) =>
        WorldInteractionFocus.Valid(enemy) && enemy!.CanBeDistracted && !enemy.Distracted && !enemy.IsDeadOrDying
        && enemy.IsVisibleInTree() && enemy.CanProcess() && executor.InRoom(enemy);

    private Vector2? FindDecoyPoint(P2SupportExecutor executor, RoomScope2D? room, out Vector2? waypoint)
    {
        waypoint = null;
        var player = executor.Player;
        var start = executor.Actor.GlobalPosition;
        float step = Mathf.Max(10, SampleSpacing);
        float half = Mathf.Max(TriggerRadius, Radius);
        var bounds = room != null && room.Bounds.HasArea()
            ? room.GlobalTransform * room.Bounds
            : new Rect2(start - Vector2.One * half, Vector2.One * half * 2);
        var first = bounds.Position + (Vector2.One * step).Min(bounds.Size) * .5f;
        var scores = new Dictionary<Vector2I, int>();
        // 仅枚举每个敌人吸引半径内的网格，重叠点累加一次覆盖数。
        foreach (var node in executor.GetTree().GetNodesInGroup("enemies"))
        {
            if (node is not SampleEnemy enemy || !IsEligible(enemy, executor)) continue;
            var center = enemy.GlobalPosition;
            var min = ((center - Vector2.One * Radius - first) / step).Ceil().Max(Vector2.Zero);
            var max = ((center + Vector2.One * Radius - first) / step).Floor().Min(((bounds.End - first) / step).Floor());
            for (int y = (int)min.Y; y <= max.Y; y++)
            for (int x = (int)min.X; x <= max.X; x++)
            {
                var cell = new Vector2I(x, y);
                var point = first + (Vector2)cell * step;
                if (bounds.HasPoint(point) && center.DistanceSquaredTo(point) <= Radius * Radius)
                    scores[cell] = scores.GetValueOrDefault(cell) + 1;
            }
        }
        var candidates = new List<(int Score, float Distance, Vector2 Point)>(scores.Count);
        foreach (var (cell, score) in scores)
        {
            var point = first + (Vector2)cell * step;
            candidates.Add((score, start.DistanceSquaredTo(point), point));
        }
        candidates.Sort((a, b) => (-a.Score, a.Distance, a.Point.Y, a.Point.X)
            .CompareTo((-b.Score, b.Distance, b.Point.Y, b.Point.X)));

        foreach (var candidate in candidates)
        {
            var point = candidate.Point;
            if (!P2SupportPath.IsPointClear(player, room, point)) continue;
            if (Path.CanTraverse(player, room, start, point)) return point;
            // 绕行限于一个转折点，受阻时继续尝试下一候选，绝不穿墙直达。
            var middle = (start + point) * .5f;
            var side = start.DirectionTo(point).Orthogonal() * step;
            for (int i = 1; i <= DetourRings; i++)
            for (int sign = -1; sign <= 1; sign += 2)
            {
                var bend = middle + side * (i * sign);
                if (!Path.ClearSegment(player, room, start, bend) || !Path.CanTraverse(player, room, bend, point)) continue;
                waypoint = bend;
                return point;
            }
        }
        return null;
    }

    private P2SupportPath Path => new(GroundProbeSpacing);
}
