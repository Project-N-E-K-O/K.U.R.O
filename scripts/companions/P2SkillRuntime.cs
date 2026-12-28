using Godot;
using System;
using System.Collections.Generic;
using Kuros.Core.Interactions;
using Kuros.Scenes;

namespace Kuros.Companions;

// 菜单按下时保留技能、方向与具体选项。外部决策不能传入确认回调。
internal sealed record P2SkillChoice(P2SupportSkillDefinition Skill, string Text, Vector2 Aim,
    string Preview = "", Func<bool>? Confirm = null, Func<bool>? CanConfirm = null);

internal enum P2SkillEnd { Completed, Command, Cancelled }

public partial class P2SupportExecutor
{
    private sealed record Lifetime(P2SupportSkillDefinition Skill, double Until, SamplePlayer Owner,
        RoomScope2D? Room, bool Interruptible, Func<double, bool, bool> Keep, Action<P2SkillEnd> End)
    {
        public double? CommandUntil { get; set; }
        public double Deadline => CommandUntil ?? Until;
    }
    internal double SkillTime => _clock;
    private readonly List<Lifetime> _active = new();

    internal bool InRoom(Node2D target) => WorldInteractionFocus.Valid(target) && target.GetWorld2D() == Actor.GetWorld2D()
        && RoomScope2D.TryResolve(Actor, out var here) && RoomScope2D.TryResolve(target, out var there) && here == there;

    private bool Available() => WorldInteractionFocus.Valid(_companionController) && Actor.IsCompanionAvailable && Actor.StationAllowsSkills
        && _player is { IsDeadOrDying: false, IsDowned: false, IsFalling: false } && Player.CanProcess() && Player.IsVisibleInTree()
        && !WorldInteractionFocus.Suspended(this) && InRoom(Player);

    private bool InRange(P2SupportSkillDefinition skill, bool distanceLocked = false, bool replacingOrder = false) =>
        (replacingOrder || skill.AllowWhileMovingTask || Actor.Tasks is not { BlocksSupport: true }) &&
        (distanceLocked || WithinCastRange(skill));

    private bool WithinCastRange(P2SupportSkillDefinition skill) =>
        skill.CastRange == 0 || Actor.GlobalPosition.DistanceTo(Player.GlobalPosition) <= skill.CastRange;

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
        return Cast(choice, SupportDecision.TriggerSupportSkill("command", "manual", choice.Skill.SkillId), manual: true);
    }

    private bool Cast(P2SkillChoice choice, SupportDecision decision, bool automatic = false, bool manual = false)
    {
        ResolveDependencies();
        var skill = choice.Skill;
        LastIntent = decision.Intent;
        LastDecisionAtMs = Time.GetTicksMsec();
        // 治疗和护盾在起手时已确认玩家距离。生效帧仍复核房间、任务、装配和冷却。
        bool distanceLocked = automatic && skill.Handler is P2PlayerSupportHandler;
        bool queue = manual && WorldInteractionFocus.Valid(_companionController) && Actor.DelaysDecoyOrders;
        if ((!automatic && skill.Handler?.AutomaticOnly == true) || _casting || Array.IndexOf(_slots, skill) < 0 ||
            skill.Handler == null || !Available() || !InRange(skill, distanceLocked, queue && Actor.HasPendingDecoyTask))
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
        if (queue)
        {
            // 只预检，保留本次的技能实例与方向。结算后重新验证装配、距离、权限和冷却。
            if (!skill.Handler.CanQueueManual(this, choice))
            {
                Reject(decision.Intent, "当前无法执行该指令");
                return false;
            }
            var actor = Actor;
            actor.InterruptDecoyByCommand(() =>
            {
                if (WorldInteractionFocus.Valid(this) && _companionController == actor && actor.Player == _player)
                    Cast(choice, decision);
            });
            return true;
        }
        _casting = true;
        try
        {
            if (!skill.Handler.Apply(this, choice, out string detail))
            {
                Reject(decision.Intent, detail);
                return false;
            }
            RecordAppliedSkill(skill, decision, detail);
            if (skill.PlayAction && skill.Handler is not P2TreatmentHandler && Actor.Tasks is not { Active: true }) Actor.TriggerAction();
            if (SpawnVisual(skill.CastEffect, skill.EffectOnPlayer ? Player : Actor) is { } fx)
                Track(skill, skill.EffectSeconds, () => WorldInteractionFocus.Valid(fx), () => FreeVisual(fx), false);
            EmitSignal(SignalName.DecisionApplied, LastAppliedDecisionJson);
            if (manual) Actor.InterruptDecoyByCommand();
            return true;
        }
        finally { _casting = false; }
    }

    private void RecordAppliedSkill(P2SupportSkillDefinition skill, SupportDecision decision, string detail)
    {
        _readyAt[skill.SkillId] = _clock + skill.CooldownSeconds;
        LastAppliedDecisionJson = decision.ToJson(pretty: false);
        LastRejectedReason = "";
        LastResult = "applied";
        LastActionDetail = detail;
        TotalDecisionApplied++;
        if (EnableLogging) GD.Print($"[P2] {skill.SkillId} {detail}");
    }

    internal void Track(P2SupportSkillDefinition skill, float seconds, Func<bool> keep, Action end, bool interruptible = true)
        => Register(skill, seconds, (_, _) => keep(), _ => end(), interruptible);

    private Lifetime Register(P2SupportSkillDefinition skill, float seconds, Func<double, bool, bool> keep,
        Action<P2SkillEnd> end, bool interruptible)
    {
        RoomScope2D.TryResolve(Actor, out var room);
        var item = new Lifetime(skill, _clock + seconds, Player, room, interruptible, keep, end);
        _active.Add(item);
        return item;
    }

    // 只有首条有效指令能缩短本次施放。后续指令只替换动作，救援随时可以取消。
    internal Action<P2SkillEnd> TrackCommandInterruptible(P2SupportSkillDefinition skill, float seconds,
        float commandDelay, Func<double, bool, bool> keep, Action<P2SkillEnd> end)
    {
        var item = Register(skill, seconds, keep, end, true);
        return reason =>
        {
            int index = _active.IndexOf(item);
            if (index < 0) return;
            if (reason == P2SkillEnd.Cancelled) { EndAt(index); return; }
            ResolveDependencies();
            item.CommandUntil ??= Math.Min(item.Until, _clock + commandDelay);
            UpdateLifetime(index);
        };
    }

    private void UpdateLifetime(int index)
    {
        var item = _active[index];
        bool commanded = item.CommandUntil.HasValue;
        double remaining = item.Deadline - _clock;
        if (!ValidContext(item)) EndAt(index);
        // 逐帧累加的 30 × 1/60 可能略小于 0.5，避免多等一整个物理帧。
        else if (remaining <= 1e-9) EndAt(index, commanded ? P2SkillEnd.Command : P2SkillEnd.Completed);
        else if (!item.Keep(remaining, commanded)) EndAt(index);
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
            UpdateLifetime(i);
        if (_clock < _nextCheck) return;
        _nextCheck = _clock + AutoCheckSeconds;
        CheckAutomatic(evaluateLast: false);
        CheckAutomatic(evaluateLast: true);
    }

    private void CheckAutomatic(bool evaluateLast)
    {
        foreach (var skill in _slots)
        {
            if (skill?.Handler is not { ManualOnly: false } handler || handler.EvaluateLast != evaluateLast
                || GetSupportSkillCooldownRemainingSeconds(skill) > 0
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
