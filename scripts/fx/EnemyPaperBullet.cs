using Godot;
using Kuros.Core;
using Kuros.Core.Events;

namespace Kuros.Fx
{
    /// <summary>
    /// 水平追踪飞弹节点。
    ///
    /// 行为：
    ///   - 水平方向锁定出手朝向，垂直方向仅在 ±MaxVerticalTiltDegrees 范围内追踪当前目标。
    ///   - drag_factor 转向模型（帧率无关），在水平锁定的基础上平滑追踪。
    ///   - 飞弹旋转朝当前速度方向。
    ///   - 伤害使用子节点 AttackArea 的实际形状判定。
    ///   - 超过 Duration 后自动销毁。
    /// </summary>
    public partial class EnemyPaperBullet : Node2D, IFacingDirectional, IAttackContextReceiver
    {
        // ── 导出参数 ──────────────────────────────────────────────

        [ExportCategory("Movement")]
        [Export(PropertyHint.Range, "50,12000,10")]  public float Speed             = 12000f;
        [Export(PropertyHint.Range, "0.00,1,0.01")] public float DragFactor        = 0.01f;
        /// <summary>初始速度偏转角（度）。0 = 直接朝玩家；±90 = 侧向出发形成大弧。</summary>
        [Export(PropertyHint.Range, "-180,180,1")]  public float InitialAngleOffset = 0f;

        [ExportCategory("Targeting")]
        /// <summary>
        /// 激光水平朝向：true = 向右，false = 向左。
        /// 由 EnemyAttackTemplate.SpawnEffectAtEnemy 生成时自动由敌人朝向设置。
        /// </summary>
        [Export] public bool FacingRight { get; set; } = true;
        /// <summary>垂直倾斜最大角度（度）。水平基础方向固定，此值限制上下偏转幅度。</summary>
        [Export(PropertyHint.Range, "0,45,0.5")] public float MaxVerticalTiltDegrees = 15f;

        [ExportCategory("Timing")]
        [Export(PropertyHint.Range, "0.5,30,0.1")] public float Duration = 4.0f;

        [ExportCategory("Damage")]
        [Export(PropertyHint.Flags, "Player,Enemy,WorldItem")]
        public TargetableFactions TargetableFactions = TargetableFactions.Player | TargetableFactions.WorldItem;
        [Export] public bool AllowSelfDamage { get; set; } = false;

        [Export(PropertyHint.Range, "0,500,1")] public int Damage = 10;

        [ExportCategory("Knockback")]
        [Export(PropertyHint.Range, "0,2000,1")]  public float KnockbackDistance = 80f; // 原速度400×0.2s(受击时长)折算
        [Export(PropertyHint.Range, "0.01,2,0.01")] public float KnockbackDuration = 0.18f;

        [ExportCategory("Afterimage")]
        [Export] public bool EnableAfterimage = false;
        [Export] public NodePath AfterimageControllerPath = new("AfterimageController");

        [ExportCategory("Pseudo3D")]
        /// <summary>Shader 作用的目标节点。留空则自动取第一个 Sprite2D 子节点。</summary>
        [Export] public NodePath Pseudo3DTargetPath { get; set; } = new();
        /// <summary>X 轴倾斜（度），模拟俯视角桌面平放。0=正面，50=半躺。</summary>
        [Export(PropertyHint.Range, "0,360,0.1")] public float Pseudo3DXAngle = 50f;
        /// <summary>Y 轴旋转（度），左右偏转。</summary>
        [Export(PropertyHint.Range, "0,360,0.1")] public float Pseudo3DYAngle = 0f;
        /// <summary>Z 轴自转速度（度/秒），驱动 zDegrees 持续累加。</summary>
        [Export(PropertyHint.Range, "0,3600,1")] public float Pseudo3DZSpeed = 720f;

        // ── 子节点引用 ────────────────────────────────────────────

        private Area2D? _attackArea;
        private Node2D? _visual;

        // ── 运行时状态 ────────────────────────────────────────────

        private Vector2 _currentVelocity;
        private float   _timer;
        private bool    _initialized;
        private bool    _hit;
        public GameActor? Attacker { get; set; }
        public AttackContext? AttackContext { get; set; }
        private ShaderMaterial? _pseudo3DMaterial;
        private Node2D? _pseudo3DTarget;
        private float _pseudo3DZAccum;
        private Node? _afterimage;

        // ── 生命周期 ──────────────────────────────────────────────

        public override void _Ready()
        {
            if (AttackContext == null && Attacker is SampleEnemy enemy)
                AttackContext = AttackContext.Capture(enemy);
            if (AttackContext == null) { QueueFree(); return; }
            var self = AllowSelfDamage;
            AttackContext.ApplyPermissions(ref TargetableFactions, ref self, directed: true);
            AllowSelfDamage = self;
            _timer       = Duration;
            _initialized = false;
            _hit         = false;

            _attackArea = GetNodeOrNull<Area2D>("AttackArea");
            _visual     = GetNodeOrNull<Node2D>("Visual");
            if (_attackArea != null && !AttackContext.IsRestricted)
            {
                _attackArea.BodyEntered += OnAttackAreaBodyEntered;
                _attackArea.CollisionMask = DamageDispatcher.IncludeFeedback(_attackArea.CollisionMask, TargetableFactions);
                _attackArea.AreaEntered += OnAttackAreaAreaEntered;
            }

            SetupPseudo3D();

            if (EnableAfterimage && !AfterimageControllerPath.IsEmpty)
                _afterimage = GetNodeOrNull<Node>(AfterimageControllerPath);
        }

        public override void _ExitTree()
        {
            _afterimage?.Call("stop");
            if (_attackArea != null && AttackContext?.IsRestricted == false)
            {
                _attackArea.BodyEntered -= OnAttackAreaBodyEntered;
                _attackArea.AreaEntered -= OnAttackAreaAreaEntered;
            }
            base._ExitTree();
        }

        public override void _Process(double delta)
        {
            float dt = (float)delta;

            if (AttackContext == null || AttackContext.IsCancelled || EnemyAttackLifetime.IsCancelled(this))
            {
                QueueFree();
                return;
            }
            // 追踪当前行动目标。已发射后失去目标时保持惯性。
            var target = AttackContext.ResolveTarget();

            // ─ 首帧初始化速度（GlobalPosition 已就位） ─────────────
            if (!_initialized)
            {
                _initialized = true;
                _afterimage?.Call("start");

                // 用 LaserBeam 的水平锁定朝向规则计算初始方向
                float initAngle = ResolveHorizontalTiltAngle(target);
                if (InitialAngleOffset != 0f)
                    initAngle += Mathf.DegToRad(InitialAngleOffset);

                _currentVelocity = new Vector2(
                    Mathf.Cos(initAngle),
                    Mathf.Sin(initAngle)) * Speed;
            }

            // ─ 追踪转向（水平锁定 + 垂直微调，drag 模型，帧率无关）──
            if (target != null)
            {
                float desiredAngle = ResolveHorizontalTiltAngle(target);
                Vector2 desiredVel = new Vector2(
                    Mathf.Cos(desiredAngle),
                    Mathf.Sin(desiredAngle)) * Speed;

                float lerpT      = 1f - Mathf.Pow(1f - Mathf.Clamp(DragFactor, 0f, 1f), dt * 60f);
                _currentVelocity += (desiredVel - _currentVelocity) * lerpT;
            }

            // ─ 移动 ────────────────────────────────────────────────
            GlobalPosition += _currentVelocity * dt;
            if (AttackContext.IsRestricted)
            {
                if (!AttackContext.Contains(this)) { QueueFree(); return; }
                foreach (var actor in AttackContext.TargetsInArea(_attackArea))
                {
                    if (!AttackContext.TryDamage(actor, Damage, GlobalPosition)) continue;
                    if (AttackContext.Live(actor) && AttackContext.Allows(actor)) ApplyKnockback(actor);
                    QueueFree();
                    return;
                }
            }

            // ─ 旋转朝向速度方向（只转视觉节点：判定点固定在地面，不随旋转偏移）──
            if (_currentVelocity.LengthSquared() > 0.1f)
            {
                if (_visual != null)
                    _visual.Rotation = _currentVelocity.Angle();
                else
                    Rotation = _currentVelocity.Angle(); // 兼容无 Visual 节点的旧结构
            }

            // ─ 伪3D Z轴自转 ────────────────────────────────────────
            if (Pseudo3DZSpeed != 0f && _pseudo3DMaterial != null)
            {
                _pseudo3DZAccum += Pseudo3DZSpeed * dt;
                _pseudo3DMaterial.SetShaderParameter("zDegrees",
                    _pseudo3DZAccum % 360f);
            }

            // ─ 计时销毁 ─────────────────────────────────────────────
            _timer -= dt;
            if (_timer <= 0f)
                QueueFree();
        }

        // ── 命中处理 ──────────────────────────────────────────────

        private void OnAttackAreaBodyEntered(Node body)
        {
            if (_hit) return;
            if (!AllowSelfDamage && DamageDispatcher.BelongsToActor(body, Attacker)) return;

            bool dealt = DamageDispatcher.DealDamage(body, Damage, GlobalPosition, Attacker,
                DamageSource.DirectAttack, TargetableFactions, AllowSelfDamage, _attackArea, _currentVelocity,
                impact: new(_currentVelocity.Normalized(), KnockbackDistance, KnockbackDuration));
            if (!dealt) return;

            if (body is GameActor hitActor)
                ApplyKnockback(hitActor);

            _hit = true;
            _afterimage?.Call("stop");
            QueueFree();
        }

        private void OnAttackAreaAreaEntered(Area2D area)
        {
            if (_hit) return;
            if (!AllowSelfDamage && DamageDispatcher.BelongsToActor(area, Attacker)) return;

            bool dealt = DamageDispatcher.DealDamage(area, Damage, GlobalPosition, Attacker,
                DamageSource.DirectAttack, TargetableFactions, AllowSelfDamage, _attackArea, _currentVelocity,
                impact: new(_currentVelocity.Normalized(), KnockbackDistance, KnockbackDuration));
            if (!dealt) return;

            if (DamageDispatcher.ResolveDamageReceiver(area, TargetableFactions) is GameActor hitActor)
                ApplyKnockback(hitActor);

            _hit = true;
            _afterimage?.Call("stop");
            QueueFree();
        }

        /// <summary>击退：位移制。玩家侧放行由 GameActor.ApplyKnockbackDisplacement 内部统一处理
        /// （EFFECT_STANDARD 第四条），这里不再自己判断无敌帧。</summary>
        private void ApplyKnockback(GameActor actor)
        {
            if (KnockbackDistance > 0f && _currentVelocity.LengthSquared() > 0.01f)
                actor.ApplyKnockbackDisplacement(_currentVelocity.Normalized(), KnockbackDistance, KnockbackDuration);
        }

        // ── 私有方法 ──────────────────────────────────────────────

        private void SetupPseudo3D()
        {
            Node2D? target = null;
            if (!Pseudo3DTargetPath.IsEmpty)
                target = GetNodeOrNull<Node2D>(Pseudo3DTargetPath);
            else
                target = FindChild("*", recursive: false) as Sprite2D;

            if (target == null) return;
            _pseudo3DTarget = target;

            var shader = GD.Load<Shader>("res://shaders/materials/pseudo_3d_rotate.gdshader");
            if (shader == null) return;

            _pseudo3DMaterial = new ShaderMaterial();
            _pseudo3DMaterial.Shader = shader;
            target.Material = _pseudo3DMaterial;

            _pseudo3DMaterial.SetShaderParameter("isInRadians", false);
            _pseudo3DMaterial.SetShaderParameter("xDegrees", Pseudo3DXAngle);
            _pseudo3DMaterial.SetShaderParameter("yDegrees", Pseudo3DYAngle);
            _pseudo3DMaterial.SetShaderParameter("zDegrees", 0f);
        }

        /// <summary>
        /// 水平朝向由 FacingRight 决定，目标在背后时保持水平，不翻转。
        /// </summary>
        private float ResolveHorizontalTiltAngle(Node2D? target)
        {
            float baseAngle = FacingRight ? 0f : Mathf.Pi;

            if (target == null) return baseAngle;

            Vector2 toTarget = AttackContext.AimCenter(target) - GlobalPosition;
            bool inFront = FacingRight ? toTarget.X >= 0f : toTarget.X <= 0f;

            if (!inFront || toTarget == Vector2.Zero)
                return baseAngle;

            float maxTiltRad = Mathf.DegToRad(MaxVerticalTiltDegrees);
            // 向左时倾斜符号反转：Rotation=π 时顺时针(+)会使 Y 分量变负(向上)，需取反才能向下倾
            float dySign   = FacingRight ? 1f : -1f;
            float tiltAngle = Mathf.Atan2(toTarget.Y * dySign, Mathf.Abs(toTarget.X));
            tiltAngle = Mathf.Clamp(tiltAngle, -maxTiltRad, maxTiltRad);

            return baseAngle + tiltAngle;
        }

    }
}
