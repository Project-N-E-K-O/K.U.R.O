using Godot;
using System;
using System.Collections.Generic;
using Kuros.Actors.Heroes;
using Kuros.Core;
using Kuros.Core.Effects;
using Kuros.Core.Events;
using Kuros.Items;

namespace Kuros.Effects
{
    /// <summary>
    /// 声波效果：攻击命中敌人时在其身后生成锥形扩散声波，范围内敌人受伤并减速。
    /// 锥形视觉由 sound_wave_cone.gdshader 全权处理，脚本仅负责命中检测和伤害/减速。
    /// </summary>
    [GlobalClass]
    public partial class SoundWaveEffect : ActorEffect
    {
        [ExportGroup("Cone")]
        [Export(PropertyHint.Range, "10,180,1")] public float ConeAngle { get; set; } = 45f;
        [Export(PropertyHint.Range, "100,2000,10")] public float ConeRange { get; set; } = 500f;

        [ExportGroup("Damage")]
        [Export(PropertyHint.Flags, "Player,Enemy,WorldItem")]
        public TargetableFactions TargetableFactions = TargetableFactions.Enemy | TargetableFactions.WorldItem;
        [Export(PropertyHint.Range, "0,500,1")] public int Damage { get; set; } = 20;
        [Export(PropertyHint.Range, "0.1,5,0.1")] public float DamageInterval { get; set; } = 1f;

        [ExportGroup("Visual")]
        [Export(PropertyHint.Range, "0.1,5,0.1")] public float FadeDuration { get; set; } = 1.0f;

        [ExportGroup("Slow")]
        [Export(PropertyHint.Range, "0.1,1,0.01")] public float SlowMultiplier { get; set; } = 0.5f;

        [ExportGroup("Debug")]
        [Export] public bool ShowDebugCone { get; set; } = false;

        private bool _subscribed;
        /// <summary>正在被本音波减速的敌人（减速本身记在 SharedSpeedSlowManager 里，这里只记"我登记过谁"）。</summary>
        private readonly HashSet<GameActor> _slowedEnemies = new();
        private readonly HashSet<GameActor> _inside = new();
        private Node2D? _coneTemplate;

        private Vector2 _coneOrigin;
        private Vector2 _coneDir;
        private bool _coneActive;
        private float _damageTickTimer;
        private GameActor? _coneTarget;
        private Node2D? _coneVisual;
        private float _coneRemaining;

        public SoundWaveEffect()
        {
            EffectId = "sound_wave";
            DisplayName = "声波";
            Description = "攻击命中时在敌人身后产生锥形声波，造成伤害和减速。";
            MaxStacks = 1;
        }

        public override void _Ready()
        {
            base._Ready();
            _coneTemplate = GetNodeOrNull<Node2D>("ConeContainer");
        }

        protected override void OnApply()
        {
            base.OnApply();
            if (!_subscribed)
            {
                DamageEventBus.SubscribeWithSource(OnDamageResolved);
                _subscribed = true;
            }
        }

        public override void OnRemoved()
        {
            if (_subscribed)
            {
                DamageEventBus.UnsubscribeWithSource(OnDamageResolved);
                _subscribed = false;
            }
            DeactivateCone();

            base.OnRemoved();
        }

        protected override void OnTick(double delta)
        {
            if (!_coneActive) return;

            // 目标失效/死亡 → 锥形终止
            if (!AttackContext.Live(Actor) || !AttackContext.Live(_coneTarget)
                || !AttackContext.SameRoom(Actor, _coneTarget))
            {
                DeactivateCone();
                return;
            }

            // 声波跟随被命中敌人移动（原点每帧刷新到敌人当前受击中心）
            _coneOrigin = AttackContext.AimCenter(_coneTarget);
            if (_coneVisual != null && IsInstanceValid(_coneVisual))
            {
                _coneVisual.GlobalPosition = _coneOrigin;
            }

            // 锥形持续时间结束 → 终止，之后的新命中可重新触发
            if (Duration > 0f)
            {
                _coneRemaining -= (float)delta;
                if (_coneRemaining <= 0f)
                {
                    DeactivateCone();
                    return;
                }
            }

            _damageTickTimer += (float)delta;
            bool pulse = _damageTickTimer >= DamageInterval;
            if (pulse) _damageTickTimer -= DamageInterval;
            UpdateCone(pulse);
        }


        private void OnDamageResolved(GameActor attacker, GameActor target, int damage, DamageSource source)
        {
            if (source != DamageSource.DirectAttack) return;
            if (Actor == null || attacker != Actor) return;
            if (damage <= 0) return;
            if (!AttackContext.Live(Actor) || !AttackContext.Live(target) || !AttackContext.SameRoom(Actor, target)) return;

            // 只有挂载本特效的武器命中才驱动锥形（其他武器的命中不触发、不刷新）
            if (!IsHitFromEffectWeapon(attacker)) return;

            if (_coneActive)
            {
                // 锥形激活期间：同一目标再次被该武器命中 → 刷新锥形持续时间（视觉重新生成，伤害周期计时不重置）
                if (target == _coneTarget)
                {
                    Refresh();
                    _coneRemaining = Duration;
                    RefreshConeVisual();
                }
                return;
            }

            var origin = AttackContext.AimCenter(target);
            Refresh();
            var coneDir = (origin - Actor.GlobalPosition).Normalized();

            _coneOrigin = origin;
            _coneDir = coneDir;
            _coneActive = true;
            _coneTarget = target;
            _coneRemaining = Duration;
            _damageTickTimer = 0f;

            _coneVisual = SpawnConeVisual(origin, coneDir);
            UpdateCone(true);
        }

        // 减速跟随当前锥形，伤害仅在首击和周期到达时触发。每个音波只撤销自己登记的一份。
        private void UpdateCone(bool pulse)
        {
            float halfAngle = Mathf.DegToRad(ConeAngle * 0.5f);
            bool InArc(Vector2 point)
            {
                Vector2 offset = point - _coneOrigin;
                return offset.LengthSquared() <= ConeRange * ConeRange
                    && (offset.IsZeroApprox() || Mathf.Abs(_coneDir.AngleTo(offset)) <= halfAngle);
            }

            _inside.Clear();
            if (TargetableFactions.HasFlag(TargetableFactions.Enemy))
            {
                foreach (var enemy in AttackContext.EnemiesInRadius(Actor, _coneOrigin, ConeRange))
                {
                    if (!InArc(AttackContext.AimCenter(enemy))) continue;
                    if (pulse && Damage > 0)
                        enemy.TakeDamage(Damage, _coneOrigin, Actor, DamageSource.AreaEffect);
                    if (!_coneActive) return;
                    if (!AttackContext.Live(enemy) || !enemy.CanBeAffected(this)
                        || enemy.ActiveImmunities.HasFlag(ImmunityFlags.SpeedSlow)) continue;
                    _inside.Add(enemy);
                    if (_slowedEnemies.Add(enemy)) SharedSpeedSlowManager.Apply(enemy, SlowMultiplier);
                }
            }
            _slowedEnemies.RemoveWhere(enemy =>
            {
                if (_inside.Contains(enemy)) return false;
                SharedSpeedSlowManager.Remove(enemy, SlowMultiplier);
                return true;
            });

            if (!pulse || Damage <= 0 || !TargetableFactions.HasFlag(TargetableFactions.WorldItem)) return;
            foreach (var node in GetTree().GetNodesInGroup("world_items"))
            {
                if (node is Node2D item && AttackContext.SameRoom(Actor, item) && InArc(item.GlobalPosition))
                    DamageDispatcher.DealDamage(item, Damage, _coneOrigin, Actor, DamageSource.AreaEffect, TargetableFactions);
            }
        }


        private Node2D? SpawnConeVisual(Vector2 origin, Vector2 coneDir)
        {
            if (_coneTemplate == null) return null;

            var clone = _coneTemplate.Duplicate() as Node2D;
            if (clone == null) return null;

            clone.Visible = true;
            GetTree().CurrentScene.AddChild(clone);
            clone.GlobalPosition = origin;
            clone.GlobalRotation = coneDir.Angle();


            var coneRect = clone.GetNodeOrNull<ColorRect>("ConeRect");
            if (coneRect?.Material is ShaderMaterial mat)
            {
                var uniqueMat = (ShaderMaterial)mat.Duplicate();
                coneRect.Material = uniqueMat;

                if (Duration > 0f && FadeDuration > 0f)
                {
                    float ringAlpha = ((Color)uniqueMat.GetShaderParameter("ring_color")).A;
                    float intensityBase = (float)uniqueMat.GetShaderParameter("intensity");
                    float fadeStart = Mathf.Max(Duration - FadeDuration, 0f);

                    var tween = clone.CreateTween();
                    if (fadeStart > 0f)
                        tween.TweenInterval(fadeStart);
                    tween.TweenMethod(Callable.From<float>(f =>
                    {
                        if (!IsInstanceValid(uniqueMat)) return;
                        var rc = (Color)uniqueMat.GetShaderParameter("ring_color");
                        rc.A = f * ringAlpha;
                        uniqueMat.SetShaderParameter("ring_color", rc);
                        uniqueMat.SetShaderParameter("intensity", f * intensityBase);
                    }), 1.0f, 0.0f, FadeDuration);
                }
            }

            if (ShowDebugCone)
            {
                var debug = new DebugConeOverlay(ConeAngle, ConeRange);
                clone.AddChild(debug);
            }

            return clone;
        }

        private void DeactivateCone()
        {
            _coneActive = false;
            _coneTarget = null;
            foreach (var enemy in _slowedEnemies)
                SharedSpeedSlowManager.Remove(enemy, SlowMultiplier);
            _slowedEnemies.Clear();
            _inside.Clear();
            if (IsInstanceValid(_coneVisual)) _coneVisual!.QueueFree();
            _coneVisual = null;
        }

        /// <summary>命中是否来自挂载本特效的武器：比对当前武器技能中特效条目的场景路径与本实例的场景路径。</summary>
        private bool IsHitFromEffectWeapon(GameActor attacker)
        {
            // 直接挂载在角色身上的效果（非场景实例化）无法比对来源武器，保持旧行为
            if (string.IsNullOrEmpty(SceneFilePath)) return true;

            if (attacker is not SamplePlayer player) return false;

            var weapon = player.InventoryComponent?.GetActiveCombatWeaponDefinition();
            if (weapon != null
                && !string.Equals(weapon.ItemId, "empty_item", StringComparison.OrdinalIgnoreCase)
                && WeaponCarriesEffect(weapon))
            {
                return true;
            }

            return player.LeftHandItem != null
                && !string.Equals(player.LeftHandItem.ItemId, "empty_item", StringComparison.OrdinalIgnoreCase)
                && WeaponCarriesEffect(player.LeftHandItem);
        }

        private bool WeaponCarriesEffect(ItemDefinition weapon)
        {
            foreach (var skill in weapon.GetWeaponSkillDefinitions())
            {
                foreach (var entry in skill.Effects)
                {
                    if (entry?.EffectScene != null && entry.EffectScene.ResourcePath == SceneFilePath)
                        return true;
                }
            }
            return false;
        }

        private void RefreshConeVisual()
        {
            if (_coneVisual != null && IsInstanceValid(_coneVisual))
            {
                _coneVisual.QueueFree();
            }
            _coneVisual = SpawnConeVisual(_coneOrigin, _coneDir);
        }

        private partial class DebugConeOverlay : Node2D
        {
            private readonly float _angle;
            private readonly float _range;

            public DebugConeOverlay(float angle, float range)
            {
                _angle = angle;
                _range = range;
                ZIndex = 100;
                ZAsRelative = false;
            }

            public override void _Draw()
            {
                float half = Mathf.DegToRad(_angle * 0.5f);
                var origin = Vector2.Zero;
                var left = new Vector2(Mathf.Cos(-half), Mathf.Sin(-half)) * _range;
                var right = new Vector2(Mathf.Cos(half), Mathf.Sin(half)) * _range;

                DrawLine(origin, left, Colors.Red, 3f);
                DrawLine(origin, right, Colors.Red, 3f);

                const int segments = 24;
                var arcPts = new Vector2[segments + 1];
                for (int i = 0; i <= segments; i++)
                {
                    float a = -half + Mathf.DegToRad(_angle) / segments * i;
                    arcPts[i] = new Vector2(Mathf.Cos(a), Mathf.Sin(a)) * _range;
                }
                DrawPolyline(arcPts, Colors.Red, 2f);
            }
        }
    }
}
