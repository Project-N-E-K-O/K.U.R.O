using Godot;
using System;
using System.Collections.Generic;
using Kuros.Core.Interactions;
using Kuros.Scenes;

namespace Kuros.Companions;

// 菜单按下时保留技能、方向与具体选项。外部决策不能传入确认回调。
internal sealed record P2SkillChoice(P2SupportSkillDefinition Skill, string Text, Vector2 Aim,
    string Preview = "", Func<bool>? Confirm = null);

internal enum P2SkillEnd { Completed, Command, Cancelled }

public partial class P2SupportExecutor
{
    private sealed record Lifetime(P2SupportSkillDefinition Skill, double Until, SamplePlayer Owner,
        RoomScope2D? Room, bool Interruptible, Func<bool> Keep, Action<P2SkillEnd> End);
    internal double SkillTime => _clock;
    private readonly List<Lifetime> _active = new();

    internal bool InRoom(Node2D target) => WorldInteractionFocus.Valid(target) && target.GetWorld2D() == Actor.GetWorld2D()
        && RoomScope2D.TryResolve(Actor, out var here) && RoomScope2D.TryResolve(target, out var there) && here == there;

    private bool Available() => WorldInteractionFocus.Valid(_companionController) && Actor.IsCompanionAvailable && Actor.StationAllowsSkills
        && _player is { IsDeadOrDying: false, IsDowned: false, IsFalling: false } && Player.CanProcess() && Player.IsVisibleInTree()
        && !WorldInteractionFocus.Suspended(this) && InRoom(Player);

    private bool InRange(P2SupportSkillDefinition skill) =>
        (skill.AllowWhileMovingTask || Actor.Tasks is not { BlocksSupport: true }) &&
        (skill.CastRange == 0 || Actor.GlobalPosition.DistanceTo(Player.GlobalPosition) <= skill.CastRange);

    internal IEnumerable<P2SkillChoice> ManualChoices(Vector2 aim)
    {
        ResolveDependencies();
        if (!Available()) yield break;
        foreach (var skill in _slots)
            if (skill?.Handler is { AutomaticOnly: false })
                foreach (var option in skill.Handler.Choices(this, skill, aim)) yield return option;
    }

    internal bool TryManual(P2SkillChoice choice)
    {
        TotalDecisionRequests++;
        if (!Cast(choice, SupportDecision.TriggerSupportSkill("command", "manual", choice.Skill.SkillId))) return false;
        Actor.InterruptDecoyByCommand();
        return true;
    }

    private bool Cast(P2SkillChoice choice, SupportDecision decision, bool automatic = false)
    {
        ResolveDependencies();
        var skill = choice.Skill;
        LastIntent = decision.Intent;
        LastDecisionAtMs = Time.GetTicksMsec();
        if ((!automatic && skill.Handler?.AutomaticOnly == true) || _casting || Array.IndexOf(_slots, skill) < 0 || skill.Handler == null || !Available() || !InRange(skill))
        {
            Reject(decision.Intent, "未装备、同伴忙碌或超出范围");
            return false;
        }
        float remaining = GetSupportSkillCooldownRemainingSeconds(skill);
        if (remaining > 0)
        {
            Reject(decision.Intent, $"冷却中 {remaining:0.0}s");
            return false;
        }
        _casting = true;
        try
        {
            if (!skill.Handler.Apply(this, choice, out string detail))
            {
                Reject(decision.Intent, detail);
                return false;
            }
            _readyAt[skill.SkillId] = _clock + skill.CooldownSeconds;
            LastAppliedDecisionJson = decision.ToJson(pretty: false);
            LastRejectedReason = "";
            LastResult = "applied";
            LastActionDetail = detail;
            TotalDecisionApplied++;
            if (EnableLogging) GD.Print($"[P2] {skill.SkillId} {detail}");
            if (skill.PlayAction && skill.Handler is not P2TreatmentHandler && Actor.Tasks is not { Active: true }) Actor.TriggerAction();
            if (SpawnVisual(skill.CastEffect, skill.EffectOnPlayer ? Player : Actor) is { } fx)
                Track(skill, skill.EffectSeconds, () => WorldInteractionFocus.Valid(fx), () => FreeVisual(fx), false);
            EmitSignal(SignalName.DecisionApplied, LastAppliedDecisionJson);
            return true;
        }
        finally { _casting = false; }
    }

    internal void Track(P2SupportSkillDefinition skill, float seconds, Func<bool> keep, Action end, bool interruptible = true)
        => Register(skill, seconds, keep, _ => end(), interruptible);

    private Lifetime Register(P2SupportSkillDefinition skill, float seconds, Func<bool> keep,
        Action<P2SkillEnd> end, bool interruptible)
    {
        RoomScope2D.TryResolve(Actor, out var room);
        var item = new Lifetime(skill, _clock + seconds, Player, room, interruptible, keep, end);
        _active.Add(item);
        return item;
    }

    // 仅持有本次施放的中断入口。到期或卸装已移除记录时，迟到的指令无效。
    internal Action TrackCommandInterruptible(P2SupportSkillDefinition skill, float seconds, Func<bool> keep,
        Action<P2SkillEnd> end)
    {
        var item = Register(skill, seconds, keep, end, true);
        return () => {
            int index = _active.IndexOf(item);
            if (index < 0) return;
            ResolveDependencies();
            EndAt(index, ValidContext(item) ? P2SkillEnd.Command : P2SkillEnd.Cancelled);
        };
    }

    private bool ValidContext(Lifetime item) =>
        WorldInteractionFocus.Valid(_companionController) && WorldInteractionFocus.Valid(_player)
        && _player == item.Owner && !Player.IsDeadOrDying
        && (!item.Interruptible || Available() && RoomScope2D.TryResolve(Actor, out var room) && room == item.Room);

    private void EndAt(int i, P2SkillEnd reason = P2SkillEnd.Cancelled)
    {
        var item = _active[i];
        _active.RemoveAt(i);
        item.End(reason);
    }

    private void ReleaseAll(P2SupportSkillDefinition? only = null)
    {
        for (int i = _active.Count - 1; i >= 0; i--)
            if (only == null || _active[i].Skill == only) EndAt(i);
    }

    public override void _PhysicsProcess(double delta)
    {
        _clock += delta;
        if (_active.Count == 0 && _clock < _nextCheck) return;
        ResolveDependencies();
        for (int i = _active.Count - 1; i >= 0; i--)
        {
            var item = _active[i];
            if (!ValidContext(item)) EndAt(i);
            else if (_clock >= item.Until) EndAt(i, P2SkillEnd.Completed);
            else if (!item.Keep()) EndAt(i);
        }
        if (_clock < _nextCheck) return;
        _nextCheck = _clock + AutoCheckSeconds;
        foreach (var skill in _slots)
        {
            if (skill?.Handler is not { ManualOnly: false } handler || GetSupportSkillCooldownRemainingSeconds(skill) > 0
                || !Available() || !InRange(skill) || !handler.Automatic(this)) continue;
            handler.StartAutomatic(this, skill);
        }
    }

    internal void CastAutomatic(P2SupportSkillDefinition skill) =>
        Cast(new(skill, skill.DisplayName, Actor.GlobalPosition),
            SupportDecision.TriggerSupportSkill("local", "automatic", skill.SkillId), automatic: true);

    // 外部表现仅约定 Node2D 根，不访问子节点、材质、动画名。特效可以自行提前结束。
    internal static Node2D? SpawnVisual(PackedScene? scene, Node2D parent, float? radius = null)
    {
        if (scene == null || !scene.CanInstantiate()) return null;
        var node = scene.Instantiate();
        if (node is not Node2D visual)
        {
            node?.Free();
            GD.PushWarning($"支援特效需要 Node2D 根节点 {scene.ResourcePath}");
            return null;
        }
        if (radius.HasValue && visual is Kuros.Fx.IRadiusEffect area) area.Radius = radius.Value;
        parent.AddChild(visual);
        return visual;
    }

    internal static void FreeVisual(Node2D? fx)
    {
        if (WorldInteractionFocus.Valid(fx)) fx!.QueueFree();
    }
}
