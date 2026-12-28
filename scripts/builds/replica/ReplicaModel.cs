using Godot;
using Kuros.Actors.Enemies.States;
using Kuros.Core;
using Kuros.Scenes;

namespace Kuros.Builds.Replica;

/// <summary>共享的型号配置。目标和取消状态只写入该投影自己的 AttackProfile。</summary>
[GlobalClass]
public partial class ReplicaModel : Resource
{
    public enum TargetStrategy { Nearest, GuardOwner, SeekBackline }

    [Export] public PackedScene EnemyScene { get; set; } = null!;
    /// <summary>是否允许从战场扫描。仅供测试控制台使用的型号应关闭。</summary>
    [Export] public bool Scannable { get; set; } = true;
    /// <summary>相对于 EnemyScene 根节点的登场招式模板。空路径沿用自主选招。</summary>
    [Export] public NodePath SignatureAttackPath { get; set; } = new();
    [Export] public string Label { get; set; } = string.Empty;
    /// <summary>地面扫描点和核心 HUD 共用的 4×4 头像图集，按行从左到右编号，0 为默认双人图标。</summary>
    [Export(PropertyHint.Range, "0,15,1")] public int PortraitIndex { get; set; }
    /// <summary>每秒消耗的满电比例，例如 0.1 代表满电可持续 10 秒。</summary>
    [Export(PropertyHint.Range, "0,1,0.005")] public float DrainPerSecond { get; set; } = 0.1f;
    [Export] public TargetStrategy Targeting { get; set; }
    /// <summary>常驻免伤且只有一套预设受击形状的型号，可单独启用反馈副本。原始受击区仍保持禁用。</summary>
    [Export] public bool UseDisabledHitShapeForFeedback { get; set; }

    public void Retarget(SampleEnemy projection, SamplePlayer owner)
    {
        if (!AttackContext.Live(projection) || projection.CombatProfile is not { IsCancelled: false } profile
            || profile.Beneficiary != owner) return;

        var world = projection.GetWorld2D();
        if (!AttackContext.Live(owner) || !RoomScope2D.TryResolveMember(projection, out var room)
            || !AttackContext.InRoom(owner, world, room))
        {
            profile.SetTarget(null);
            return;
        }

        // 保留已经起手的瞄准对象。目标失效时再重新选取，避免投掷前摇中途换人。
        if (projection.StateMachine?.CurrentState is EnemyAttackState && projection.CombatTarget != null) return;

        // 护身优先攻击离本体最近的威胁，切后排优先离本体最远的敌人。
        Vector2 origin = Targeting == TargetStrategy.Nearest ? projection.GlobalPosition : owner.GlobalPosition;
        profile.SetTarget(FindTarget(projection, profile, room, origin, Targeting == TargetStrategy.SeekBackline));
    }

    internal static GameActor? FindTarget(SampleEnemy projection, AttackProfile profile, RoomScope2D? room,
        Vector2 origin, bool farthest = false)
    {
        var world = projection.GetWorld2D();
        GameActor? best = null;
        float bestScore = float.PositiveInfinity;
        foreach (var node in projection.GetTree().GetNodesInGroup("enemies"))
        {
            if (node is not GameActor actor || !AttackContext.Live(actor) || !profile.Allows(actor)
                || !AttackContext.InRoom(actor, world, room) || !actor.CanBeAffected(null)) continue;

            float score = origin.DistanceSquaredTo(actor.GlobalPosition);
            if (farthest) score = -score;
            if (score >= bestScore) continue;
            best = actor;
            bestScore = score;
        }
        return best;
    }
}
