using Godot;
using Kuros.Companions;
using Kuros.Scenes;
using Kuros.Systems.Puzzles;
using System.Collections.Generic;
using System.Linq;

namespace Kuros.Environments;

/// <summary>在本房子节点入树前应用一次巡逻配置。离开、返回和停机都不重新抽取。</summary>
[GlobalClass]
public partial class SearchlightRoom : GridRoomContent
{
    [Export] public PuzzleDifficultyProfile Profile { get; set; } = null!;
    [Export] public PuzzleTier Tier { get; set; }
    [Export] public int Seed { get; set; } = 103;
    [Export] public SearchlightAlarm Alarm { get; set; } = null!;
    /// <summary>加灯时启用的预设轨道。位置、速度、相位与半径由每个实例配置。</summary>
    [Export] public Godot.Collections.Array<SearchlightBeam> ExtraLights { get; set; } = new();

    public string[]? ReplayIds { get; set; }
    public PuzzleSelection? Selection { get; private set; }

    public override void _EnterTree()
    {
        // PrepareForGrid 移除了独立试玩范围，正式装配只使用所属模板的范围。
        if (IsInstanceValid(Alarm) && IsAncestorOf(Alarm) && !IsInstanceValid(Alarm.Scope)
            && RoomScope2D.TryResolveMember(this, out var owner) && owner != null
            && owner.GetParent().IsAncestorOf(this))
            Alarm.Scope = owner;
        SetPhysicsProcess(IsInstanceValid(Alarm) && Alarm.Player == null);
        if (Selection != null) return;
        if (!IsInstanceValid(Profile) || Profile.Kind != PuzzleKind.Searchlight || !IsInstanceValid(Alarm)
            || !IsAncestorOf(Alarm) || !IsInstanceValid(Alarm.Scope)
            || !(IsAncestorOf(Alarm.Scope) || Alarm.Scope!.GetParent().IsAncestorOf(this)))
        {
            Invalid("请绑定本房警报、作用范围和探灯难度资源。");
            return;
        }
        bool valid = ReplayIds == null
            ? Profile.TrySelect(Tier, Seed, out var selected, out var diagnostic)
            : Profile.TryForce(ReplayIds, out selected, out diagnostic);
        if (!valid) { Invalid(diagnostic); return; }
        if (diagnostic.Length > 0) GD.PushWarning($"{GetPath()} {diagnostic}");

        // 在写入任何倍率前检查整个布局。重复引用不能让同一盏灯加速两次。
        var lamps = new HashSet<SearchlightBeam>();
        foreach (var lamp in Alarm.Beams)
        {
            if (!IsInstanceValid(lamp) || !IsAncestorOf(lamp) || !lamps.Add(lamp))
            {
                Invalid("巡逻列表含空引用、跨房或重复的探灯。");
                return;
            }
        }
        bool add = selected.Has(PuzzleVariable.ExtraLights);
        float speed = selected.GetValue(PuzzleVariable.LightSpeedScale, 1f);
        float radius = selected.GetValue(PuzzleVariable.LightRadiusScale, 1f);
        var extra = new HashSet<SearchlightBeam>(ExtraLights);
        if (lamps.Count == 0 || !extra.IsSubsetOf(lamps) || extra.Count != ExtraLights.Count
            || (add && extra.Count == 0))
        {
            Invalid("加灯需要有效且不重复的本房探灯。");
            return;
        }

        foreach (var lamp in lamps)
        {
            if (extra.Contains(lamp)) lamp.Enabled = add;
            if (!lamp.Enabled) continue;
            lamp.Speed *= speed;
            lamp.Radius *= radius;
        }
        Selection = selected;
    }

    // 试玩提前指定角色。正常进房只接受唯一玩家及其同伴，绑定后不改选其他实例。
    public override void _PhysicsProcess(double delta)
    {
        if (!IsInstanceValid(Alarm) || Alarm.Completed || !IsInstanceValid(Alarm.Scope)) return;
        Alarm.Player ??= Visitor<SamplePlayer>("player");
        if (!IsInstanceValid(Alarm.Player)) return;
        Alarm.Companion ??= Visitor<P2CompanionController>("companions");
        if (Alarm.Companion != null) SetPhysicsProcess(false);
    }

    private T? Visitor<T>(StringName group) where T : Node2D
    {
        T? found = null;
        foreach (var node in GetTree().GetNodesInGroup(group))
        {
            if (node is not T actor || actor.GetWorld2D() != GetWorld2D() || !actor.CanProcess()
                || actor.IsQueuedForDeletion() || !actor.IsVisibleInTree()
                || !Alarm.Scope!.Contains(actor.GlobalPosition)
                || !RoomScope2D.TryResolveMember(actor, out var scope) || scope != Alarm.Scope) continue;
            if (actor is P2CompanionController partner && partner.Player != Alarm.Player) continue;
            if (found != null) return null;
            found = actor;
        }
        return found;
    }

    private void Invalid(string reason)
    {
        GD.PushError($"{GetPath()} {reason}");
        ProcessMode = ProcessModeEnum.Disabled;
    }
}
