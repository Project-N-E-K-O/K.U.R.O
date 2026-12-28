using Godot;
using Kuros.Core;
using Kuros.Fx;
using Kuros.Core.Interactions;
using Kuros.Scenes;

namespace Kuros.Companions;

[GlobalClass]
public partial class P2HealingFieldHandler : P2SupportSkillHandler
{
    [Export(PropertyHint.Range, "1,10,1")] public int ThresholdDivisor { get; set; } = 3;
    [Export(PropertyHint.Range, "1,500,1")] public float ArrivalDistance { get; set; } = 65;
    [Export(PropertyHint.Range, "1,1000,1")] public float Radius { get; set; } = 220;
    [Export(PropertyHint.Range, "0.1,1,0.01")] public float DepthRatio { get; set; } = 1;
    internal float EffectiveDepthRatio => Mathf.Clamp(DepthRatio, .1f, 1);
    [Export(PropertyHint.Range, "0,1500,1,or_greater")] public float HoverHeight { get; set; }
    [Export(PropertyHint.Range, "0.01,2,0.01")] public float LiftSeconds { get; set; } = .35f;
    [Export(PropertyHint.Range, "0.1,1,0.01")] public float ShadowScale { get; set; } = .65f;
    [Export(PropertyHint.Range, "1,60,1")] public int DurationSeconds { get; set; } = 10;
    [Export(PropertyHint.Range, "1,100,1")] public int HealPerSecond { get; set; } = 6;
    [Export] public PackedScene? TickEffect { get; set; }
    [Export] public PackedScene? FieldEffect { get; set; }
    public override string GetHandlerTypeNormalized() => "heal";
    internal override bool AutomaticOnly => true;

    internal bool NeedsField(P2SupportExecutor executor) =>
        !executor.HasHealingField && executor.Player.CurrentHealth > 0 &&
        (long)executor.Player.CurrentHealth * ThresholdDivisor < executor.Player.MaxHealth &&
        executor.Actor.Flight == null;

    internal override bool Automatic(P2SupportExecutor executor)
    {
        if (!NeedsField(executor)) return false;
        var actor = executor.Actor;
        var delta = executor.Player.GlobalPosition - actor.GlobalPosition;
        // 待命时按实际治疗范围开圈，自由行动时仍先贴近玩家。
        if (actor.Tasks is { Active: true })
            return actor.CanSupportAtStandby && ShieldEllipse.Contains(delta, Radius, EffectiveDepthRatio);
        return delta.Length() <= ArrivalDistance;
    }

    internal override bool Apply(P2SupportExecutor executor, P2SkillChoice choice, out string detail)
    {
        detail = "持续治疗圈";
        if (!Automatic(executor) || Radius <= 0 || DurationSeconds <= 0) return false;
        executor.BeginField(this, choice.Skill);
        return true;
    }
}

internal partial class P2HealingField : Node2D
{
    internal float Radius;
    internal float DepthRatio;
    internal bool Contains(Vector2 point) => ShieldEllipse.Contains(point - GlobalPosition, Radius, DepthRatio);
}

public partial class P2SupportExecutor
{
    private P2HealingField? _healingField;
    internal bool HasHealingField => WorldInteractionFocus.Valid(_healingField);
    private VisualElevation2D? _fieldPose;

    private void ReleaseFieldPose()
    {
        _fieldPose?.Restore();
        _fieldPose = null;
    }

    internal bool ShouldFollowForHealing()
    {
        if (_player == null || Actor.Player != _player || Actor.Tasks is { Active: true }) return false;
        if (HasHealingField) return InRoom(Player);
        foreach (var skill in _slots)
            if (skill?.Handler is P2HealingFieldHandler field && GetSupportSkillCooldownRemainingSeconds(skill) <= 0
                && field.NeedsField(this) && Available()) return true;
        return false;
    }

    internal void BeginField(P2HealingFieldHandler settings, P2SupportSkillDefinition skill)
    {
        var field = new P2HealingField { Radius = settings.Radius, DepthRatio = settings.EffectiveDepthRatio };
        Actor.AddChild(field);
        _healingField = field;
        // 圈随同伴移动，抵消父级缩放，保持显示半径与世界距离判定一致。
        field.GlobalTransform = new Transform2D(0, Actor.GlobalPosition);
        var visual = SpawnVisual(settings.FieldEffect, field, field.Radius);
        var projection = visual as IProjectedArea;
        if (projection != null) projection.DepthRatio = field.DepthRatio;
        RoomScope2D.TryResolve(Player, out var room);
        double started = _clock;
        double liftStart = started;
        int tick = 1;
        bool Keep()
        {
            if (!WorldInteractionFocus.Valid(field) || !WorldInteractionFocus.Valid(Player) ||
                !Actor.IsVisibleInTree() || !RoomScope2D.TryResolve(Actor, out var here) || here != room ||
                !RoomScope2D.TryResolve(Player, out var current) || current != room) return false;
            field.GlobalTransform = new Transform2D(0, Actor.GlobalPosition);
            float height = 0;
            if (Actor.Flight == null && settings.HoverHeight > 0)
            {
                _fieldPose ??= new VisualElevation2D(Actor, Actor.FlightVisuals, Actor.FlightShadow);
                float ramp = Mathf.Max(.01f, settings.LiftSeconds);
                float blend = Mathf.SmoothStep(0, ramp, (float)Mathf.Min(_clock - liftStart, started + settings.DurationSeconds - _clock));
                height = settings.HoverHeight * blend;
                _fieldPose.Apply(Vector2.Up * height, Mathf.Lerp(1, settings.ShadowScale, blend));
            }
            else liftStart = _clock;
            if (projection != null && WorldInteractionFocus.Valid(visual)) projection.ProjectionHeight = height;
            // 最后一跳也在持续时间内，离圈错过的治疗不补发。
            while (tick <= settings.DurationSeconds && _clock - started + 1e-6 >= tick)
            {
                tick++;
                if (!Player.IsFalling && field.Contains(Player.GlobalPosition))
                    P2HealSkillHandler.Heal(this, settings.HealPerSecond, false, settings.TickEffect);
            }
            return tick <= settings.DurationSeconds;
        }
        Track(skill, float.PositiveInfinity, Keep, () =>
        {
            if (_healingField == field)
            {
                ReleaseFieldPose();
                _healingField = null;
            }
            FreeVisual(field);
        }, false);
    }
}
