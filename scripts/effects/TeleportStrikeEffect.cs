using Godot;
using Kuros.Core;
using Kuros.Core.Effects;

namespace Kuros.Effects
{
    /// <summary>
    /// 瞬移到前方固定距离并沿路径对敌人造成伤害。
    /// </summary>
    [GlobalClass]
    public partial class TeleportStrikeEffect : ActorEffect
    {
        [Export(PropertyHint.Range, "10,1000,10")]
        public float TeleportDistance { get; set; } = 250f;

        [Export(PropertyHint.Range, "1,500,1")]
        public int Damage { get; set; } = 40;

        [Export(PropertyHint.Range, "5,200,1")]
        public float DamagePathRadius { get; set; } = 40f;

        protected override void OnApply()
        {
            base.OnApply();
            if (!AttackContext.Live(Actor))
            {
                Controller?.RemoveEffect(this);
                return;
            }

            var start = Actor.GlobalPosition;
            var direction = Actor.FacingRight ? Vector2.Right : Vector2.Left;
            var target = start + direction * TeleportDistance;

            if (!Kuros.Scenes.RoomScope2D.TryResolveMember(Actor, out var room)
                || room != null && !room.Contains(target))
            {
                Controller.RemoveEffect(this);
                return;
            }

            var originalLayer = Actor.CollisionLayer;
            var originalMask = Actor.CollisionMask;

            Actor.CollisionLayer = 0;
            Actor.CollisionMask = 0;
            try
            {
                Actor.GlobalPosition = target;
                DamageEnemiesAlongPath(start, target);
            }
            finally
            {
                Actor.CollisionLayer = originalLayer;
                Actor.CollisionMask = originalMask;
            }

            Controller?.RemoveEffect(this);
        }

        private void DamageEnemiesAlongPath(Vector2 start, Vector2 end)
        {
            if (Actor == null) return;
            using var path = new CapsuleShape2D
            {
                Radius = DamagePathRadius, Height = start.DistanceTo(end) + 2 * DamagePathRadius
            };
            var at = new Transform2D((end - start).Angle() + Mathf.Pi / 2, (start + end) / 2);
            foreach (var enemy in AttackContext.EnemiesInShape(Actor, path, at))
            {
                if (enemy == Actor || !AttackContext.Live(Actor) || !AttackContext.SameRoom(Actor, enemy)) continue;
                if (DistanceToSegment(enemy.GlobalPosition, start, end) <= DamagePathRadius)
                {
                    DamageDispatcher.DealDamage(enemy, Damage, end, Actor, Kuros.Core.Events.DamageSource.DirectAttack,
                        TargetableFactions.Enemy);
                }
            }
        }

        private static float DistanceToSegment(Vector2 point, Vector2 a, Vector2 b)
        {
            var ab = b - a;
            float lengthSquared = ab.LengthSquared();
            if (lengthSquared <= Mathf.Epsilon)
            {
                return point.DistanceTo(a);
            }

            float t = Mathf.Clamp((point - a).Dot(ab) / lengthSquared, 0f, 1f);
            var projection = a + ab * t;
            return point.DistanceTo(projection);
        }
    }
}

