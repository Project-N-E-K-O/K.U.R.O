using Godot;
using System.Collections.Generic;
using Kuros.Core;
using Kuros.Core.Effects;

namespace Kuros.Effects
{
    /// <summary>
    /// 持续区域眩晕效果（世界空间 Node2D 效果，非 ActorEffect）。
    /// 效果存活期间，Area2D 范围内所有 Enemies 层的敌人持续被冻结；
    /// 效果到期时自动解除全部眩晕。
    ///
    /// 使用 Node2D 而非 ActorEffect：不参与 EffectId 去重与 Actor 生命周期绑定——
    /// 多投掷（如多个烟雾弹）各自独立眩晕区域。
    /// </summary>
    [GlobalClass]
    public partial class StunEnemiesEffect : Node2D, Kuros.Fx.IAttackerProvider
    {
        public GameActor? Attacker { get; set; }
        private WorldAttackRoom _room;
        private const uint EnemiesLayerMask = 2u;

        [Export(PropertyHint.Range, "0,600,0.1")] public float Duration { get; set; } = 5.0f;

        private Area2D? _area;
        private readonly Dictionary<GameActor, FreezeEffect> _applied = new();
        private readonly HashSet<GameActor> _present = new();
        private readonly List<GameActor> _leaving = new();
        private float _elapsed;


        public override void _Ready()
        {
            _room = new WorldAttackRoom(this, Attacker);
            _area = GetNodeOrNull<Area2D>("Area2D");
            if (_area == null) { QueueFree(); return; }
            _area.CollisionMask = EnemiesLayerMask;
            _area.Monitoring = true;
        }

        // 复用 Area2D 的物理重叠结果。预热实例禁用处理，不触发命中。
        // 圈内目标也会改变房间、免疫和潜行状态，不能只在进入信号触发时判断。
        public override void _Process(double delta)
        {
            _elapsed += (float)delta;
            if (IsQueuedForDeletion() || !IsInstanceValid(_area) || Duration > 0f && _elapsed >= Duration)
            {
                Cleanup();
                QueueFree();
                return;
            }

            _present.Clear();
            foreach (var body in _area!.GetOverlappingBodies())
            {
                if (body is not GameActor enemy || !AttackContext.Live(enemy) || !enemy.IsInGroup("enemies")
                    || !_room.Allows(this, enemy) || enemy.ActiveImmunities.HasFlag(ImmunityFlags.Stun)
                    || enemy.EffectController is not { } controller) continue;

                if (_applied.TryGetValue(enemy, out var current)
                    && IsInstanceValid(current) && !current.IsQueuedForDeletion()
                    && controller.GetEffect(current.EffectId) == current)
                {
                    if (enemy.CanBeAffected(current)) _present.Add(enemy);
                    continue;
                }

                var freeze = new FreezeEffect
                {
                    EffectId = $"area_stun_{GetInstanceId()}_{enemy.GetInstanceId()}",
                    Duration = Duration > 0f ? Duration - _elapsed : 0f,
                    ResumePreviousState = false
                };
                enemy.ApplyEffect(freeze);
                if (controller.GetEffect(freeze.EffectId) != freeze)
                {
                    freeze.Free();
                    continue;
                }
                _applied[enemy] = freeze;
                _present.Add(enemy);
            }

            _leaving.Clear();
            foreach (var enemy in _applied.Keys)
                if (!_present.Contains(enemy)) _leaving.Add(enemy);
            foreach (var enemy in _leaving) Release(enemy);
        }

        private void Release(GameActor enemy)
        {
            if (!_applied.Remove(enemy, out var freeze) || !IsInstanceValid(enemy)
                || !IsInstanceValid(freeze) || !IsInstanceValid(enemy.EffectController)) return;
            enemy.EffectController!.RemoveEffect(freeze);
        }

        private void Cleanup()
        {
            _leaving.Clear();
            _leaving.AddRange(_applied.Keys);
            foreach (var enemy in _leaving) Release(enemy);
            _leaving.Clear();
            _present.Clear();
        }

        public override void _ExitTree()
        {
            Cleanup();
            base._ExitTree();
        }

    }
}
