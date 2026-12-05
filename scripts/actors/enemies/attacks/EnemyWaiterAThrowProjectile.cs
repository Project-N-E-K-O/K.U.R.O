using System;
using Godot;
using Kuros.Core;
using Kuros.Core.Effects;
using Kuros.Effects;

namespace Kuros.Actors.Enemies.Attacks
{
    /// <summary>
    /// WaiterA 投掷物场景的控制脚本。
    ///
    /// 工作流程：
    ///   1. _Ready() 时快照玩家当前位置作为落点目标
    ///   2. 第一帧 _PhysicsProcess 记录实际生成位置（GlobalPosition 已由外部设置）
    ///   3. 后续帧按参数化抛物线公式移动，不触发任何碰撞/伤害检测
    ///   4. 到达落点后：生成 ImpactEffectScene（若已配置），然后 QueueFree 自身
    ///
    /// 抛物线公式（来自 RigidBodyWorldItemEntity）：
    ///   x = lerp(startX, targetX, t)
    ///   y = lerp(startY, targetY, t) - sin(t * π) * PeakHeight
    ///   其中 t = elapsed / Duration ∈ [0, 1]
    /// </summary>
    public partial class EnemyWaiterAThrowProjectile : Node2D, Kuros.Fx.IAttackerProvider
    {
        /// <summary>飞行总时长（秒）。</summary>
        [Export] public float Duration { get; set; } = 0.8f;

        /// <summary>抛物线峰值高度（像素，正值向上）。</summary>
        [Export] public float PeakHeight { get; set; } = 300f;

        /// <summary>飞行途中每秒旋转角度（度）。正值顺时针，负值逆时针，0 不旋转。</summary>
        [Export] public float RotationDegreesPerSecond { get; set; } = 360f;

        /// <summary>落地后依次生成的特效场景列表（Node2D）。为空时跳过。</summary>
        [Export] public PackedScene[] ImpactEffectScenes { get; set; } = Array.Empty<PackedScene>();

        /// <summary>落点指示器预制体（可选）。设置后会在目标位置提前显示落点警告。</summary>
        [Export] public PackedScene? LandingIndicatorPrefab = null;

        public GameActor? Attacker { get; set; }

        private Vector2 _startPos;
        private Vector2 _targetPos;
        private float _elapsed;
        private bool _launched;
        private Node? _landingIndicator;

        public override void _Ready()
        {
            // 立即快照玩家位置作为落点（此时自身 GlobalPosition 尚未由外部设置，勿用）
            var player = GetTree().GetFirstNodeInGroup("player") as Node2D;
            _targetPos = player?.GlobalPosition ?? Vector2.Zero;

            SpawnLandingIndicator();

            SetPhysicsProcess(true);
        }

        private void SpawnLandingIndicator()
        {
            if (LandingIndicatorPrefab == null) return;

            var indicator = LandingIndicatorPrefab.Instantiate<Node>();
            _landingIndicator = indicator;
            GetParent()?.AddChild(indicator);

            if (indicator is Node2D indicator2D)
                indicator2D.GlobalPosition = _targetPos;

            if (indicator is LandingIndicator li)
            {
                li.WarningDuration = Duration;
                li.Start();
            }
            else
            {
                var childLi = indicator.GetNodeOrNull<LandingIndicator>(".");
                if (childLi != null)
                {
                    childLi.WarningDuration = Duration;
                    childLi.Start();
                }
            }
        }

        public override void _PhysicsProcess(double delta)
        {
            if (!_launched)
            {
                // 第一帧：GlobalPosition 已由 SpawnEffectAtEnemy 设置完毕，记录起点
                _startPos = GlobalPosition;
                _launched = true;
                return;
            }

            _elapsed += (float)delta;
            float t = Mathf.Clamp(_elapsed / Duration, 0f, 1f);

            float upDown = Mathf.Sin(t * Mathf.Pi);
            float x = Mathf.Lerp(_startPos.X, _targetPos.X, t);
            float y = Mathf.Lerp(_startPos.Y, _targetPos.Y, t) - upDown * PeakHeight;
            GlobalPosition = new Vector2(x, y);
            RotationDegrees += RotationDegreesPerSecond * (float)delta;

            if (t >= 1f)
            {
                OnArrived();
            }
        }

        private void OnArrived()
        {
            SetPhysicsProcess(false);

            foreach (var scene in ImpactEffectScenes)
            {
                if (scene == null) continue;
                var fx = scene.Instantiate<Node>();

                // ActorEffect（如 EmojiBoomEffect）：通过 ApplyEffect 启动生命周期
                if (fx is ActorEffect actorEffect && Attacker?.EffectController != null)
                {
                    if (actorEffect is IWorldSpawnable worldSpawnable)
                        worldSpawnable.WorldSpawnPosition = GlobalPosition;
                    Attacker.ApplyEffect(actorEffect);
                    continue;
                }

                // Attacker 在 AddChild（触发 _Ready）之前注入，保证效果的 _Ready 能读取（如朝向翻转）
                if (fx is Kuros.Fx.IAttackerProvider attackerProvider)
                    attackerProvider.Attacker = Attacker;

                if (fx is Node2D fx2d)
                {
                    var parent = GetParent();
                    if (parent == null) { fx2d.Free(); continue; }
                    Kuros.Fx.DestructionVisuals.Configure(fx2d, this, GetNodeOrNull<Node2D>("Sprite2D"));
                    Kuros.Fx.DestructionVisuals.PlaceAndAdd(fx2d, parent, GlobalPosition);
                }
                else
                {
                    GetParent()?.AddChild(fx);
                    foreach (var child in fx.GetChildren())
                    {
                        if (child is Node2D childNode2D)
                        {
                            childNode2D.GlobalPosition = GlobalPosition;
                            break;
                        }
                    }
                }
            }

            _landingIndicator?.QueueFree();
            QueueFree();
        }

        public override void _ExitTree()
        {
            _landingIndicator?.QueueFree();
            base._ExitTree();
        }
    }
}
