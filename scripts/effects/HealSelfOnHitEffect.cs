using Godot;
using Kuros.Core;
using Kuros.Core.Effects;
using Kuros.Core.Events;

namespace Kuros.Effects
{
    /// <summary>
    /// 拥有者每次攻击命中敌人时回复固定生命值。
    /// </summary>
    [GlobalClass]
    public partial class HealSelfOnHitEffect : ActorEffect
    {
        [Export(PropertyHint.Range, "1,50,1")] public int HealAmount { get; set; } = 1;
        [Export] public bool RequirePositiveDamage { get; set; } = true;

        private float _burstCooldown;

        protected override void OnApply()
        {
            base.OnApply();
            _burstCooldown = 0f;
            DamageEventBus.SubscribeWithSource(OnDamageResolved);
        }

        protected override void OnTick(double delta)
        {
            if (_burstCooldown > 0f) _burstCooldown -= (float)delta;
        }

        public override void OnRemoved()
        {
            DamageEventBus.UnsubscribeWithSource(OnDamageResolved);
            base.OnRemoved();
        }

        private void OnDamageResolved(GameActor attacker, GameActor target, int damage, DamageSource source)
        {
            if (source != DamageSource.DirectAttack) return;
            if (Actor == null || attacker != Actor) return;
            if (HealAmount <= 0) return;
            if (RequirePositiveDamage && damage <= 0) return;

            int before = Actor.CurrentHealth;
            int newHealth = Mathf.Clamp(Actor.CurrentHealth + HealAmount, 0, Actor.MaxHealth);
            if (newHealth != Actor.CurrentHealth)
            {
                Actor.RestoreHealth(newHealth);
                if (Actor.CurrentHealth > before && _burstCooldown <= 0f)
                {
                    _burstCooldown = 0.3f;
                    Kuros.Fx.HealingBurstFx.Spawn(Actor);
                }
            }
        }
    }
}

