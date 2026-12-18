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
    [Export] public PackedScene? HologramScene { get; set; }
    [ExportGroup("Flash")]
    [Export] public float FlashRadius { get; set; }
    [Export] public float StunSeconds { get; set; }
    [Export] public PackedScene? FlashEffect { get; set; }
    [ExportGroup("Explosion")]
    [Export] public int ExplosionDamage { get; set; }
    [Export] public float ExplosionRadius { get; set; } = 600;
    [Export(PropertyHint.Range, "0.1,1,0.01")] public float ExplosionVerticalSquash { get; set; } = .8f;
    [Export] public float ExplosionKnockback { get; set; } = 300;
    [Export(PropertyHint.Range, "0.01,2,0.01")] public float ExplosionKnockbackDuration { get; set; } = .35f;
    [Export] public PackedScene? ExplosionEffect { get; set; }
    [Export] public PackedScene? ExplosionVisual { get; set; }

    public override string GetHandlerTypeNormalized() => "decoy";
    internal override bool AutomaticOnly => true;
    internal override void ScalePower(float scale) => Duration *= scale;

    internal override bool Automatic(P2SupportExecutor executor)
    {
        if (!executor.Actor.CanApproachForSupport || Duration <= 0 || Radius <= 0 || TriggerRadius <= 0
            || !WorldInteractionFocus.Valid(executor.Actor.SkillHitArea)) return false;
        var actor = executor.Actor;
        float radiusSq = TriggerRadius * TriggerRadius;
        foreach (var node in executor.GetTree().GetNodesInGroup("enemies"))
            if (node is SampleEnemy enemy && IsEligible(enemy, executor)
                && enemy.GlobalPosition.DistanceSquaredTo(actor.GlobalPosition) <= radiusSq)
                return true;
        return false;
    }

    internal override void StartAutomatic(P2SupportExecutor executor, P2SupportSkillDefinition skill)
    {
        if (FindDecoyPoint(executor, out int covered) is { } point && covered > 0)
            executor.ApproachForSupport(skill, this, point);
    }

    internal override bool Apply(P2SupportExecutor executor, P2SkillChoice choice, out string detail)
    {
        detail = "附近没有可吸引的敌人";
        var actor = executor.Actor;
        if (!WorldInteractionFocus.Valid(actor.SkillHitArea) || Duration <= 0 || Radius <= 0) return false;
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
        if (affected.Count == 0) return false;

        var hologram = P2SupportExecutor.SpawnVisual(HologramScene, actor);
        if (hologram != null && hologram.FindChild("Projection", true, false) is { } projection
            && projection.HasMethod("play"))
            projection.Call("play", "idle", true);
        var decoyOrigin = actor.GlobalPosition;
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
        bool KeepDecoy()
        {
            if (!actor.IsDecoyActive || actor.Tasks is { Active: true } || actor.Flight != null || actor.Guard != null)
                return false;
            Keep();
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
            actor.EndDecoy();
            if (reason is P2SkillEnd.Completed or P2SkillEnd.Command) ApplyEndEffects(executor, actor, decoyOrigin);
        }
        var interrupt = executor.TrackCommandInterruptible(choice.Skill, Duration, KeepDecoy, End);
        actor.BeginDecoy(hologram, interrupt);
        FaceNearest(actor, affected);
        detail = $"诱饵吸引 ×{affected.Count}";
        return true;
    }

    private void ApplyEndEffects(P2SupportExecutor executor, P2CompanionController actor, Vector2 origin)
    {
        if (StunSeconds > 0 && FlashRadius > 0) ApplyFlash(executor, actor, origin);
        if (ExplosionDamage > 0 && ExplosionRadius > 0) ApplyExplosion(executor, actor, origin);
    }

    private void ApplyFlash(P2SupportExecutor executor, P2CompanionController actor, Vector2 origin)
    {
        SpawnWorldVisual(FlashEffect, actor, origin);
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

    private void ApplyExplosion(P2SupportExecutor executor, P2CompanionController actor, Vector2 origin)
    {
        if (ExplosionEffect?.CanInstantiate() == true)
        {
            var node = ExplosionEffect.Instantiate();
            if (node is BoomDmgEffect boom)
            {
                boom.Attacker = executor.Player;
                boom.Damage = ExplosionDamage;
                boom.Radius = ExplosionRadius;
                boom.VerticalSquash = Mathf.Clamp(ExplosionVerticalSquash, .1f, 1);
                boom.KnockbackDistance = ExplosionKnockback;
                boom.KnockbackDuration = ExplosionKnockbackDuration;
                boom.TargetableFactions = TargetableFactions.Enemy;
                boom.AllowSelfDamage = false;
                boom.SameRoomOnly = true;
                AttachWorldNode(boom, actor, origin);
            }
            else node?.Free();
        }
        if (ExplosionVisual?.CanInstantiate() == true)
        {
            var node = ExplosionVisual.Instantiate();
            if (node is not Node2D visual)
            {
                node?.Free();
                return;
            }
            if (visual is PulseRingVisual ring) ring.Radius = ExplosionRadius;
            AttachWorldNode(visual, actor, origin);
        }
    }

    private static void SpawnWorldVisual(PackedScene? scene, P2CompanionController actor, Vector2 origin)
    {
        if (scene?.CanInstantiate() != true) return;
        var node = scene.Instantiate();
        if (node is not Node2D visual)
        {
            node?.Free();
            return;
        }
        AttachWorldNode(visual, actor, origin);
    }

    private static void AttachWorldNode(Node2D node, P2CompanionController actor, Vector2 origin)
    {
        var parent = actor.GetParent();
        if (parent != null) parent.AddChild(node);
        else actor.AddChild(node);
        node.GlobalPosition = origin;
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
        WorldInteractionFocus.Valid(enemy) && enemy!.AllowDistraction && !enemy.Distracted && !enemy.IsDeadOrDying
        && enemy.IsVisibleInTree() && enemy.CanProcess() && executor.InRoom(enemy);

    private Vector2? FindDecoyPoint(P2SupportExecutor executor, out int covered)
    {
        covered = 0;
        var player = executor.Player;
        var actor = executor.Actor;
        var enemies = new List<SampleEnemy>();
        foreach (var node in executor.GetTree().GetNodesInGroup("enemies"))
            if (node is SampleEnemy enemy && IsEligible(enemy, executor)) enemies.Add(enemy);
        if (enemies.Count == 0) return null;

        bool scoped = RoomScope2D.TryResolve(player, out var room);
        Rect2 bounds;
        if (scoped && room != null && room.Bounds.Size.X > 0 && room.Bounds.Size.Y > 0)
        {
            var min = room.ToGlobal(room.Bounds.Position);
            var max = room.ToGlobal(room.Bounds.End);
            bounds = new Rect2(new Vector2(Mathf.Min(min.X, max.X), Mathf.Min(min.Y, max.Y)),
                new Vector2(Mathf.Abs(max.X - min.X), Mathf.Abs(max.Y - min.Y)));
        }
        else
        {
            scoped = false;
            float half = Mathf.Max(TriggerRadius, Radius);
            bounds = new Rect2(actor.GlobalPosition - new Vector2(half, half), new Vector2(half, half) * 2);
        }

        float step = Mathf.Max(10, SampleSpacing);
        float radiusSq = Radius * Radius;
        Vector2? best = null;
        int bestScore = 0;
        float bestDistance = float.MaxValue;
        for (float y = bounds.Position.Y + step * .5f; y < bounds.End.Y; y += step)
        for (float x = bounds.Position.X + step * .5f; x < bounds.End.X; x += step)
        {
            var point = new Vector2(x, y);
            int score = 0;
            foreach (var enemy in enemies)
                if (enemy.GlobalPosition.DistanceSquaredTo(point) <= radiusSq) score++;
            if (score == 0 || score < bestScore) continue;
            float distance = actor.GlobalPosition.DistanceSquaredTo(point);
            if (score == bestScore && distance >= bestDistance) continue;
            if (scoped && !room!.Contains(point)) continue;
            if (!IsPointClear(player, point)) continue;
            best = point;
            bestScore = score;
            bestDistance = distance;
        }
        covered = bestScore;
        return best;
    }

    private static bool IsPointClear(SamplePlayer player, Vector2 point)
    {
        var space = player.GetWorld2D()?.DirectSpaceState;
        if (space == null) return true;
        var transform = player.GlobalTransform;
        transform.Origin = point;
        using var query = new PhysicsShapeQueryParameters2D {
            CollisionMask = player.CollisionMask, Exclude = new() { player.GetRid() }
        };
        foreach (uint owner in player.GetShapeOwners())
        {
            if (player.IsShapeOwnerDisabled(owner)) continue;
            query.Transform = transform * player.ShapeOwnerGetTransform(owner);
            for (int i = 0; i < player.ShapeOwnerGetShapeCount(owner); i++)
            {
                query.Shape = player.ShapeOwnerGetShape(owner, i);
                if (space.IntersectShape(query, 1).Count > 0) return false;
            }
        }
        return true;
    }
}
