using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Kuros.Core;
using Kuros.Core.Effects;
using Kuros.Core.Events;
using Kuros.Fx;

namespace Kuros.Effects
{
    /// <summary>
    /// 各落点独立计时，持续伤害并减速。普通区域按 TargetCollisionMask 检测身体，
    /// 友军区域按部署权限检查同房受击区，撤销时只移除自身施加的减速。
    /// </summary>
    [GlobalClass]
    public partial class SlowHitAreaEffect : Node2D, IAttackContextReceiver
    {
        // ── 伤害 ─────────────────────────────────────────────────────────────
        [Export(PropertyHint.Range, "1,999,1")]
        public int DamagePerTick { get; set; } = 5;

        [Export(PropertyHint.Range, "0.1,10,0.1")]
        public float DamageInterval { get; set; } = 1.0f;

        [Export(PropertyHint.Range, "0,600,0.1")] public float Duration { get; set; } = 5.0f;

        // ── 减速 ─────────────────────────────────────────────────────────────
        [Export(PropertyHint.Range, "0,100,1")]
        public float SpeedSlowPercent { get; set; } = 30f;

        // ── 目标层 ───────────────────────────────────────────────────────────
        /// <summary>
        /// 受影响的碰撞层掩码。Layer 2 (enemies) = 2, Layer 3 (player) = 4。
        /// 同时影响两层：2 | 4 = 6。
        /// </summary>
        [Export(PropertyHint.Layers2DPhysics)]
        public uint TargetCollisionMask { get; set; } = 2u;

        /// <summary>可指定带多个形状的区域。未指定时兼容原有场景。</summary>
        [Export] public Area2D? HitArea { get; set; }

        // ── 视觉 ─────────────────────────────────────────────────────────────
        /// <summary>到期前淡出时长（秒）。0 = 不淡出。淡出作用在整个效果的根 Modulate 上
        /// （贴图、蒸汽、粒子等子视觉一起淡出，保留根原有 RGB 着色）。</summary>
        [Export(PropertyHint.Range, "0,30,0.1")]
        public float FadeOutDuration { get; set; } = 0f;

        /// <summary>投掷者（由投掷系统 IAttackerProvider 注入）。</summary>
        public GameActor? Attacker { get; set; }
        public AttackContext? AttackContext { get; set; }

        /// <summary>
        /// 每次本区域对该目标造成伤害后触发——通用扩展点，供外部组件附加命中效果（如流血）。
        /// 未订阅时零成本，复用本脚本的场景不受影响。
        /// </summary>
        public event Action<GameActor>? DamageDealtTo;

        // ── 私有状态 ─────────────────────────────────────────────────────────
        private Area2D? _area;
        private AreaHitFeedback? _feedback;
        private WorldAttackRoom _origin;
        private float _outgoingMultiplier;
        private float _speedMultiplier;
        private bool _initialized;
        private bool _areaSignalsConnected;
        private readonly Dictionary<GameActor, float> _actorTimers = new();
        private readonly Dictionary<GameActor, float> _appliedMultipliers = new();

        private float _elapsed;

        // ── 生命周期 ─────────────────────────────────────────────────────────
        public override void _Ready()
        {
            if (!_initialized)
                Setup();
        }

        public override void _Process(double delta)
        {
            if (!_initialized)
                return;

            if (IsQueuedForDeletion() || EnemyAttackLifetime.IsCancelled(this)
                || Attacker is RoomBlastSource room && (!IsInstanceValid(room) || !room.Active || !room.Contains(this)))
            {
                Cleanup();
                QueueFree();
                return;
            }
            _elapsed += (float)delta;
            if (AttackContext is { IsRestricted: true } context)
            {
                if (context.IsCancelled || !context.Contains(this) || EnemyAttackLifetime.IsCancelled(this))
                {
                    Cleanup();
                    QueueFree();
                    return;
                }
                TickDeployment(context, (float)delta);
            }
            else
            {
                _feedback?.Update(IsInstanceValid(Attacker) ? Attacker : null, DamagePerTick, TargetableFactions.Player, (float)delta, DamageInterval,
                    1f - _speedMultiplier);
                TickAllActors((float)delta);
            }

            if (Duration > 0f)
            {
                UpdateFade(Mathf.Max(Duration - _elapsed, 0f));
                if (_elapsed >= Duration)
                {
                    Cleanup();
                    QueueFree();
                }
            }
        }

        public override void _ExitTree()
        {
            Cleanup();
            _initialized = false;
            RequestReady();
            base._ExitTree();
        }

        // ── 初始化 ───────────────────────────────────────────────────────────
        private void Setup()
        {
            _initialized = true;
            _origin = new WorldAttackRoom(this, Attacker);
            _outgoingMultiplier = AttackContext?.OutgoingDamageMultiplier
                ?? (Attacker is SampleEnemy enemy && IsInstanceValid(enemy) ? enemy.OutgoingDamageMultiplier : 1f);
            _speedMultiplier = 1f - SpeedSlowPercent / 100f;

            _area = HitArea ?? GetNodeOrNull<Area2D>("Area2D");
            if (_area == null || AttackContext?.IsRestricted == true) return;

            // 根已由投掷系统定位到落点，Area2D 相对根自动就位
            _area.Monitoring = true;
            _feedback = new AreaHitFeedback(_area, TargetCollisionMask, TargetableFactions.Player);
            _area.BodyEntered += OnBodyEntered;
            _area.BodyExited += OnBodyExited;
            _areaSignalsConnected = true;
        }

        // ── 碰撞回调 ─────────────────────────────────────────────────────────
        // 部署按受击区结算。离开、失效或转为免疫时撤回这一滩独有的减速。
        private void TickDeployment(AttackContext context, float delta)
        {
            var contacts = new HashSet<GameActor>(context.TargetsInArea(_area));
            foreach (var actor in _actorTimers.Keys.ToArray())
                if (!contacts.Contains(actor)) RemoveActor(actor);

            foreach (var actor in contacts)
            {
                if (_actorTimers.TryGetValue(actor, out float elapsed) && elapsed + delta < DamageInterval)
                {
                    _actorTimers[actor] = elapsed + delta;
                    continue;
                }
                _actorTimers[actor] = 0f;
                if (!context.TryDamage(actor, DamagePerTick, GlobalPosition, DamageSource.AreaEffect)) continue;
                DamageDealtTo?.Invoke(actor);
                if (AttackContext.Live(actor) && context.Allows(actor) && !_appliedMultipliers.ContainsKey(actor)
                    && !actor.ActiveImmunities.HasFlag(ImmunityFlags.SpeedSlow))
                    ApplySpeedMultiplier(actor, _speedMultiplier);
            }
        }

        // 机关区域的碰撞层只用于筛选候选，最终只允许本次绑定且仍在房内的玩家。
        private bool AllowsBody(GameActor actor) => AttackContext.Live(actor) && actor.AcceptsAttackContact
            && !IsQueuedForDeletion() && !EnemyAttackLifetime.IsCancelled(this)
            && (Attacker is RoomBlastSource room
                ? IsInstanceValid(room) && room.Player == actor && room.Active && room.Contains(this)
                : AttackContext?.InSourceRoom(actor) ?? _origin.Allows(this, actor));

        private void DamageBody(GameActor actor)
        {
            // 已经落地的普通区域可独立存活。释放后的投手不再传给角色及命中订阅者。
            var source = IsInstanceValid(Attacker) && !Attacker!.IsQueuedForDeletion() ? Attacker : null;
            int damage = source == null ? GameActor.ScaleOutgoingDamage(DamagePerTick, _outgoingMultiplier) : DamagePerTick;
            if (actor.TakeDamage(damage, _area?.GlobalPosition, source, DamageSource.AreaEffect))
                DamageDealtTo?.Invoke(actor);
        }

        private void OnBodyEntered(Node2D body)
        {
            if (body is not GameActor actor || !AllowsBody(actor)) return;
            if (_actorTimers.ContainsKey(actor)) return;

            _actorTimers[actor] = 0f;

            DamageBody(actor);

            if (AllowsBody(actor) && !actor.ActiveImmunities.HasFlag(ImmunityFlags.SpeedSlow))
                ApplySpeedMultiplier(actor, _speedMultiplier);
        }

        private void OnBodyExited(Node2D body)
        {
            if (body is not GameActor actor) return;
            RemoveActor(actor);
        }

        // ── 伤害计时 ─────────────────────────────────────────────────────────
        private void TickAllActors(float delta)
        {
            if (_actorTimers.Count == 0) return;

            var toRemove = new List<GameActor>();
            foreach (var kvp in _actorTimers)
            {
                var actor = kvp.Key;
                if (!IsInstanceValid(actor) || actor.IsDeadOrDying || !AllowsBody(actor))
                {
                    toRemove.Add(actor);
                    continue;
                }

                _actorTimers[actor] = kvp.Value + delta;
                if (_actorTimers[actor] >= DamageInterval)
                {
                    _actorTimers[actor] = 0f;
                    DamageBody(actor);
                }
            }

            foreach (var a in toRemove)
                RemoveActor(a);
        }

        private void RemoveActor(GameActor actor)
        {
            _actorTimers.Remove(actor);

            if (_appliedMultipliers.TryGetValue(actor, out float mult))
            {
                _appliedMultipliers.Remove(actor);
                SharedSpeedSlowManager.Remove(actor, mult);
            }
        }

        // ── 减速(全局共享叠加,最小乘数生效,见 SharedSpeedSlowManager)────────────
        private void ApplySpeedMultiplier(GameActor actor, float multiplier)
        {
            _appliedMultipliers[actor] = multiplier;
            SharedSpeedSlowManager.Apply(actor, multiplier);
        }

        // ── 视觉 ─────────────────────────────────────────────────────────────
        private void UpdateFade(float remaining)
        {
            if (FadeOutDuration <= 0f || Duration <= 0f) return;

            float alpha = remaining <= FadeOutDuration
                ? remaining / FadeOutDuration
                : 1f;
            // 淡出整个效果根：贴图/蒸汽/粒子等子视觉一起淡（保留根原有 RGB）。
            Color tint = Modulate;
            Modulate = new Color(tint.R, tint.G, tint.B, alpha);
        }

        // ── 清理 ─────────────────────────────────────────────────────────────
        private void Cleanup()
        {
            if (_areaSignalsConnected && _area != null && IsInstanceValid(_area))
            {
                _area.BodyEntered -= OnBodyEntered;
                _area.BodyExited -= OnBodyExited;
            }
            _areaSignalsConnected = false; // 到期与 ExitTree 都会调用，重复清理不能再次断开信号。
            _feedback = null;

            foreach (var actor in _appliedMultipliers.Keys.ToList())
            {
                if (_appliedMultipliers.TryGetValue(actor, out float mult))
                    SharedSpeedSlowManager.Remove(actor, mult);
            }

            _actorTimers.Clear();
            _appliedMultipliers.Clear();
        }
    }
}
