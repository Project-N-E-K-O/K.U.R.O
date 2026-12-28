using System;
using Godot;
using Kuros.Core;
using Kuros.Effects;
using Kuros.Environments;
using Kuros.Fx;

namespace Kuros.Actors.Enemies.Attacks
{
    /// <summary>
    /// 能量弹投射物（EnergyOrbShot 专用）：出手瞬间**快照**玩家位置作为落点 → 在落点显示缩圈预警 →
    /// 默认直射玩家。守罐齐射可在入树前指定固定落点和弧线，仍沿用同一套预警、归属和落地结算。
    ///
    /// 三条与项目一致的约定：
    ///   1. **快照而非追踪**：落点在生成瞬间就定死，玩家看到预警后跑开就能躲——不做追踪，追踪会让预警失去意义；
    ///   2. **不做碰撞/伤害判定**：伤害（与爆炸、特效组）放在 <see cref="ImpactEffectScenes"/> 里，
    ///      由落地那一刻生成——与投掷物、导弹同一套约定，`EnemyMissileProjectile` 用的是同款 `AttackEffectEntry`；
    ///   3. 直射按距离和速度计算飞行时间，定点抛射按配置的时间依次落地。
    ///
    /// 实现 <see cref="Kuros.Fx.IAttackerProvider"/>：生成链会把敌人注入进来，落地特效据此做伤害归属。
    /// </summary>
    public partial class EnergyOrbShot : Node2D, IAttackContextReceiver
    {
        /// <summary>飞行速度（px/s，匀速）。飞行时间 = 起点到落点的距离 ÷ 本值。</summary>
        [Export(PropertyHint.Range, "50,5000,10")] public float Speed { get; set; } = 1200f;

        /// <summary>出手时把节点转向飞行方向（目标在左/在右都会正确指向）。关掉则保持 0 度。</summary>
        [Export] public bool FaceTarget { get; set; } = true;

        /// <summary>落点缩圈预警预制体（可选，一般用 LandingIndicatorA）。</summary>
        [Export] public PackedScene? LandingIndicatorPrefab { get; set; }
        [Export(PropertyHint.Range, "0,3,0.05")] public float MinimumWarning { get; set; }

        /// <summary>到达后依次生成的特效场景（伤害/爆炸放这里）。为空 = 只销毁自身。</summary>
        [Export] public PackedScene[] ImpactEffectScenes { get; set; } = Array.Empty<PackedScene>();

        [ExportGroup("Bounce")]
        [Export(PropertyHint.Range, "50,1200,10")] public float CrossDistance { get; set; } = 510f;
        [Export(PropertyHint.Range, "0.05,2,0.01")] public float BounceSeconds { get; set; } = .4f;
        [Export(PropertyHint.Range, "0,800,10")] public float BounceHeight { get; set; } = 220f;
        [Export(PropertyHint.Layers2DPhysics)] public uint LandingWallMask { get; set; } = 1;

        public GameActor? Attacker { get; set; }
        public AttackContext? AttackContext { get; set; }
        internal bool AllowCloseTarget { get; set; }
        private bool Cancelled => IsQueuedForDeletion() || EnemyAttackLifetime.IsCancelled(this)
            || AttackContext is { IsCancelled: true };

        private Vector2 _startPos;
        private Vector2 _targetPos;
        private float _elapsed;
        private float _flightTime;   // 本次飞行时长 = 起点到落点距离 ÷ Speed（出手那一帧才定得下来）
        private bool _launched;
        private Node? _landingIndicator;
        private Vector2? _fixedTarget;
        private float _arcHeight;
        private PackedScene? _crossImpact;
        private RogueCannonFlood? _flood;
        private bool _small;
        private Vector2? _nextPoint;

        internal void SetArc(Vector2 point, float seconds, float height, PackedScene impact)
        {
            ZAsRelative = false;
            ZIndex = 3;
            _fixedTarget = point;
            _flightTime = Mathf.Max(.05f, seconds);
            _arcHeight = Mathf.Max(0, height);
            ImpactEffectScenes = [impact];
        }

        internal void EnableCrossBounce(PackedScene impact) => _crossImpact = impact;

        // 液浪已有整段地面预告。落地唤起本轮液面，不再结算主炮爆炸。
        internal void SetFlood(Vector2 point, float seconds, RogueCannonFlood wave)
        {
            _flood = wave;
            _fixedTarget = point;
            _flightTime = Mathf.Max(.05f, seconds);
            LandingIndicatorPrefab = null;
            ImpactEffectScenes = [];
            ZAsRelative = false;
            ZIndex = 3;
        }

        // 小弹只留液面。第二跳复用同一枚飞行物，沿用出膛时的来源、房间和清理归属。
        internal void SetBounce(Vector2 point, PackedScene impact, Vector2? next = null)
        {
            _small = true;
            _nextPoint = next;
            Scale *= .65f;
            LandingIndicatorPrefab = null;
            MinimumWarning = 0;
            SetArc(point, BounceSeconds, BounceHeight, impact);
        }

        public override void _Ready()
        {
            // 默认不继承父节点变换：生成方把特效挂在敌人的父节点下，而炮台/磁铁臂这类敌人的父节点是
            // **滑槽的 Mount**（会随滑槽纵向滑动）——不设 TopLevel 的话落点与落地特效会跟着滑槽一起漂。
            // 但 TopLevel 还会把绘制顺序强制放到所有普通 CanvasItem 之上、脱离 y-sort；
            // 生成方若已把本弹挂到玩家父级（World，静止，如 EnemyF1RogueAITurretSimpleMeleeAttack），
            // 就保持普通 CanvasItem，与玩家按 Y 排序。
            if (AttackContext is { IsRestricted: true } context)
            {
                if (context.ResolveTarget() is not { } target) { QueueFree(); return; }
                TopLevel = true;
                _targetPos = target.GlobalPosition;
                SetPhysicsProcess(true);
                return;
            }
            if (!SharesPlayerParent()) TopLevel = true;

            // 快照玩家当前位置作为落点（此刻自身的 GlobalPosition 还没被生成方写入，不要用它）
            if (_fixedTarget is { } point)
                _targetPos = point;
            else if (AttackContext is { } shot)
            {
                if (shot.ResolveTarget() is not { } target || !shot.InSourceRoom(target)) { QueueFree(); return; }
                _targetPos = target.GlobalPosition;
            }
            else
                _targetPos = (GetTree().GetFirstNodeInGroup("player") as Node2D)?.GlobalPosition ?? GlobalPosition;

            SetPhysicsProcess(true);
        }

        /// <summary>当前父级是否就是玩家父级（World）：挂在那里时不需要 TopLevel（避免压过玩家、保留 y-sort）。</summary>
        private bool SharesPlayerParent()
        {
            if (GetTree()?.GetFirstNodeInGroup("player") is not Node2D player) return false;
            return player.GetParent() == GetParent();
        }

        public override void _PhysicsProcess(double delta)
        {
            if (Cancelled) { QueueFree(); return; }
            if (!_launched)
            {
                // 第一帧：生成方（攻击模板）已经把 GlobalPosition 摆到炮口，这时才记录起点、
                // 定下本次飞行时长，并按方向摆好预警（预警时长 = 飞行时长，预警结束那一刻就是落地）
                _startPos = GlobalPosition;
                _launched = true;

                // 炮口只能朝前打：快照落在射手背后时，按同一距离镜像到身前（表现成"打空了"）
                if (_fixedTarget == null)
                {
                    if (AttackContext is not { IsRestricted: true }) _targetPos = MirrorTargetToFront(_targetPos);
                    _flightTime = Mathf.Max(0.05f, _startPos.DistanceTo(_targetPos) / Mathf.Max(1f, Speed));
                }
                if (AttackContext?.InSourceBounds(_targetPos) == false || (_small && !CanLand(_targetPos)))
                { QueueFree(); return; }
                _flightTime = Mathf.Max(MinimumWarning, _flightTime);

                if (FaceTarget)
                {
                    Vector2 toTarget = _targetPos - _startPos;
                    if (toTarget.LengthSquared() > 0.0001f)
                        Rotation = toTarget.Angle();
                }

                SpawnLandingIndicator(_flightTime);
                return;
            }

            _elapsed += (float)delta;
            float t = Mathf.Clamp(_elapsed / _flightTime, 0f, 1f);
            GlobalPosition = _startPos.Lerp(_targetPos, t) + Vector2.Up * (4 * _arcHeight * t * (1 - t));
            if (FaceTarget && _arcHeight > 0)
                Rotation = (_targetPos - _startPos + Vector2.Up * (4 * _arcHeight * (1 - 2 * t))).Angle();

            if (t >= 1f) OnArrived();
        }

        /// <summary>落点落到射手**背后**时，沿 X 按同一距离镜像到身前。
        ///
        /// 起因：快照发生在开火那一刻，而蓄力（WarmupDuration，本炮台 2 秒）期间玩家可以绕到背后——
        /// 起手时他确实在身前，所以这次开火是合法的，但快照点已经在身后了；不处理的话炮弹会反着飞、
        /// 从炮管里往回窜。镜像后表现为"炮台朝前打了一发但打空了"，方向永远与朝向一致。
        /// 非 GameActor 的射手（没有朝向概念）不处理。</summary>
        private Vector2 MirrorTargetToFront(Vector2 target)
        {
            if (Attacker is not GameActor shooter || !IsInstanceValid(shooter)) return target;

            // 守罐时炮管伸到玩家头顶，炮身与炮口之间仍是合法的近距直射区。
            if (AllowCloseTarget && (shooter.FacingRight ? target.X >= shooter.GlobalPosition.X
                : target.X <= shooter.GlobalPosition.X)) return target;
            bool behind = shooter.FacingRight ? target.X < _startPos.X : target.X > _startPos.X;
            if (!behind) return target;

            return new Vector2(2f * _startPos.X - target.X, target.Y);
        }

        /// <summary>落点预警：时长与本次飞行时长一致（预警结束的那一刻就是落地）。
        /// 同样 TopLevel——它是"世界坐标上的一个点"，不能跟着滑槽/敌人一起动。</summary>
        private void SpawnLandingIndicator(float warningDuration)
        {
            if (LandingIndicatorPrefab == null) return;

            var indicator = LandingIndicatorPrefab.Instantiate<Node>();
            if (!AttackContext.TryBind(indicator, Attacker, AttackContext)) { indicator.Free(); return; }
            EnemyAttackLifetime.Inherit(indicator, this);
            _landingIndicator = indicator;
            GetParent()?.AddChild(indicator);

            if (indicator is Node2D indicator2D)
            {
                indicator2D.TopLevel = true;
                indicator2D.GlobalPosition = _targetPos;
            }

            var landing = indicator as LandingIndicator ?? indicator.GetNodeOrNull<LandingIndicator>(".");
            if (landing != null)
            {
                landing.WarningDuration = warningDuration;
                landing.Start();
            }
        }

        private bool CanLand(Vector2 point)
        {
            var world = GetWorld2D();
            if (AttackContext?.InSourceBounds(point) == false ||
                FallPhysics.Query(world, point) is { Hazard: not null, Supported: false }) return false;
            using var query = new PhysicsPointQueryParameters2D
            {
                Position = point, CollisionMask = LandingWallMask, CollideWithAreas = false, CollideWithBodies = true
            };
            foreach (var hit in world.DirectSpaceState.IntersectPoint(query))
                if (hit["collider"].AsGodotObject() is StaticBody2D) return false;
            return true;
        }

        private void SplitAtCenter(Node parent, PackedScene impact)
        {
            // 从原弹场景创建干净的子弹，不复制正在飞行的节点或中心爆炸逻辑。
            if (string.IsNullOrEmpty(SceneFilePath) || GD.Load<PackedScene>(SceneFilePath) is not { } prefab) return;
            foreach (var axis in new[] { Vector2.Up, Vector2.Down, Vector2.Left, Vector2.Right })
            {
                var point = GlobalPosition + axis * CrossDistance;
                if (!CanLand(point)) continue;
                var child = prefab.Instantiate<EnergyOrbShot>();
                if (!AttackContext.TryBind(child, Attacker, AttackContext)) { child.Free(); continue; }
                EnemyAttackLifetime.Inherit(child, this);
                child.SetBounce(point, impact);
                DestructionVisuals.PlaceAndAdd(child, parent, GlobalPosition);
            }
        }

        /// <summary>到达落点：生成落地特效（伤害/爆炸组），收起预警，销毁自身。</summary>
        private void OnArrived()
        {
            if (GetParent() is not { } parent || AttackContext?.InSourceRoom(this) == false
                || (_small && !CanLand(GlobalPosition)))
            {
                QueueFree();
                return;
            }

            if (_flood != null)
            {
                if (IsInstanceValid(_flood) && _flood.IsInsideTree() && !_flood.IsQueuedForDeletion())
                    _flood.Land();
                _flood = null;
                QueueFree();
                return;
            }

            foreach (var scene in ImpactEffectScenes)
            {
                if (Cancelled) break;
                if (scene == null) continue;
                var fx = scene.Instantiate<Node>();
                if (!AttackContext.TryBind(fx, Attacker, AttackContext))
                {
                    fx.Free();
                    continue;
                }
                // 普通和部署落点都继承同一次发射的清理归属，投手退场不影响已发出的普通弹。
                EnemyAttackLifetime.Inherit(fx, this);

                // ActorEffect（走 EffectController 生命周期）与投掷物同一约定
                if (fx is Kuros.Core.Effects.ActorEffect actorEffect)
                {
                    if (AttackContext?.IsRestricted == true || !IsInstanceValid(Attacker)
                        || Attacker?.EffectController == null) { fx.Free(); continue; }
                    if (actorEffect is Kuros.Core.Effects.IWorldSpawnable worldSpawnable)
                        worldSpawnable.WorldSpawnPosition = GlobalPosition;
                    Attacker.ApplyEffect(actorEffect);
                    continue;
                }

                if (fx is Node2D fx2D)
                {
                    if (_small && fx2D is SlowHitAreaEffect liquid)
                    {
                        liquid.Scale *= .5f;
                        liquid.DamagePerTick = Mathf.Max(1, Mathf.RoundToInt(liquid.DamagePerTick * .5f));
                    }
                    // 落地特效也要 TopLevel：它属于"落点"这个世界位置，不该继承滑槽的位移
                    fx2D.TopLevel = true;
                    DestructionVisuals.PlaceAndAdd(fx2D, parent, GlobalPosition);
                }
                else if (AttackContext?.IsRestricted == true) fx.Free();
                else parent.AddChild(fx);
            }

            if (!Cancelled && _crossImpact is { } impact) SplitAtCenter(parent, impact);
            if (!Cancelled && _nextPoint is { } next && CanLand(next))
            {
                _nextPoint = null;
                _startPos = GlobalPosition;
                _targetPos = next;
                _elapsed = 0;
                return;
            }
            SetPhysicsProcess(false);
            QueueFree();
        }

        public override void _ExitTree()
        {
            if (IsInstanceValid(_landingIndicator) && !_landingIndicator!.IsQueuedForDeletion())
                _landingIndicator.QueueFree();
            _landingIndicator = null;
            base._ExitTree();
        }
    }
}
