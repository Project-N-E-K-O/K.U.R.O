using Godot;
using Kuros.Core;
using Kuros.Fx;

namespace Kuros.Actors.Enemies.Attacks
{
    /// <summary>
    /// WaiterA 碟子轮盘攻击的主控制器。
    /// 负责：
    ///   1. 管理碟子的发射数量和间隔
    ///   2. 360 度均匀分布碟子方向
    ///   3. 克隆和配置碟子的生成过程
    ///
    /// 使用方式：
    ///   - 将此脚本挂载在 EnemyWaiterA02WheelAttackEffect.tscn 根节点上
    ///   - 配置 ProjectileCount（碟子数量）和 SpawnIntervalPerProjectile（发射间隔）
    ///   - 配置 ProjectilePrefab（碟子预制体）
    ///   - 碟子的具体行为参数（伤害、击退、飞行时间等）由 EnemyWaiterA02ProjectileInstance 控制
    /// </summary>
    [GlobalClass]
    public partial class EnemyWaiterA02WheelAttackController : Node2D, IAttackContextReceiver, IAttackActionRateReceiver
    {
        /// <summary>碟子副本数量。</summary>
        [Export] public int ProjectileCount { get; set; } = 8;

        /// <summary>每个碟子之间的生成间隔（秒），实现连续发射效果。设为 0 则同时生成。</summary>
        [Export(PropertyHint.Range, "0,1,0.01")] public float SpawnIntervalPerProjectile { get; set; } = 0.05f;

        /// <summary>模板碟子节点的路径（包含 Sprite2D 和 Area2D）。通常为 "Sprite2D" 或 "."。</summary>
        [Export] public NodePath TemplateNodePath = new NodePath(".");

        /// <summary>碟子预制体场景路径（若需要动态生成）。如为空则使用现有模板节点克隆。</summary>
        [Export] public PackedScene? ProjectilePrefab = null;

        private Node2D? _templateNode;
        private float _openingAngle;
        private int _nextProjectile;
        private double _untilNext;
        private const double TimeEpsilon = 1e-6;
        private RandomNumberGenerator _rng = new RandomNumberGenerator();
        public GameActor? Attacker { get; set; }
        public AttackContext? AttackContext { get; set; }
        public float ActionRate { get; set; } = 1f;

        public override void _Ready()
        {
            SetPhysicsProcess(false);
            _rng.Randomize();

            if (!TemplateNodePath.IsEmpty)
                _templateNode = GetNodeOrNull<Node2D>(TemplateNodePath);

            CallDeferred(nameof(SpawnProjectiles));
        }

        public override void _PhysicsProcess(double delta)
        {
            // 与攻击阶段使用相同的物理步长。保留上次越过发射点的余量，避免连续定时器逐发累积一帧误差。
            _untilNext -= delta * ActionRate;
            if (_untilNext <= TimeEpsilon) SpawnProjectiles();
        }

        /// <summary>
        /// 生成 N 个碟子，每个独立朝向随机方向。
        /// 如果设置了 SpawnIntervalPerProjectile，碟子会逐个生成（连续发射）。
        /// </summary>
        private async void SpawnProjectiles()
        {
            float angleStep = 360f / ProjectileCount;

            while (_nextProjectile < ProjectileCount)
            {
                if (!GodotObject.IsInstanceValid(this) || !IsInsideTree() || IsQueuedForDeletion()) return;
                if (EnemyAttackLifetime.IsCancelled(this) || AttackContext?.IsCancelled == true
                    || AttackContext?.Contains(this) == false
                    || Attacker is not { } attacker || !GodotObject.IsInstanceValid(attacker)
                    || !attacker.IsInsideTree() || attacker.IsQueuedForDeletion() || attacker.IsDead || attacker.IsDeathSequenceActive)
                {
                    QueueFree();
                    return;
                }

                int i = _nextProjectile++;
                float angle = angleStep * i + _rng.Randf() * 5f;
                Vector2 direction = Vector2.FromAngle(Mathf.DegToRad(angle));

                SpawnSingleProjectile(direction, attacker, i == 0);

                if (_nextProjectile >= ProjectileCount || SpawnIntervalPerProjectile <= 0.01f) continue;
                if (ActionRate == 1f)
                {
                    // 普通轮盘沿用原有计时方式。
                    await ToSignal(GetTree().CreateTimer(SpawnIntervalPerProjectile, false), SceneTreeTimer.SignalName.Timeout);
                    continue;
                }
                _untilNext += SpawnIntervalPerProjectile;
                if (_untilNext > TimeEpsilon)
                {
                    SetPhysicsProcess(true);
                    return;
                }
            }
            QueueFree();
        }

        /// <summary>
        /// 生成单个碟子实例。
        /// 只负责克隆和设置发射方向，碟子的具体参数由 EnemyWaiterA02ProjectileInstance 本身决定。
        /// </summary>
        private void SpawnSingleProjectile(Vector2 direction, GameActor attacker, bool first)
        {
            Node2D? projectileNode = null;

            if (ProjectilePrefab != null)
            {
                // 从预制体克隆
                projectileNode = ProjectilePrefab.Instantiate<Node2D>();
            }
            else if (_templateNode != null && _templateNode != this)
            {
                // 从现有模板克隆
                var duplicated = _templateNode.Duplicate();
                projectileNode = duplicated as Node2D;
                if (projectileNode == null)
                {
                    GD.PushWarning("[EnemyWaiterA02WheelAttackController] 模板节点克隆失败或不是 Node2D 类型");
                    return;
                }
            }
            else
            {
                GD.PushWarning("[EnemyWaiterA02WheelAttackController] 未找到模板节点或预制体");
                return;
            }

            if (projectileNode == null)
            {
                return;
            }

            if (!AttackContext.TryBind(projectileNode, attacker, AttackContext)) { projectileNode.Free(); return; }
            EnemyAttackLifetime.Inherit(projectileNode, this);
            DestructionVisuals.PlaceAndAdd(projectileNode, GetParent(), GlobalPosition);

            if (projectileNode is EnemyWaiterA02ProjectileInstance projectile)
            {
                // 部署只旋转整圈一次，保留每发的原始角间隔、抖动、时序和射程。
                if (first && AttackContext is { IsRestricted: true } context && context.ResolveTarget() is { } target)
                    _openingAngle = projectile.OpeningAngle(AttackContext.AimCenter(target));
                projectile.SetDirectionAndDistance(direction.Rotated(_openingAngle), projectile.ProjectileDistance);
            }
        }
    }
}
