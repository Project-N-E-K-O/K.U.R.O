using Godot;
using Kuros.Core;
using Kuros.Core.Effects;
using Kuros.Controllers;
using Kuros.Actors.Enemies.Attacks;

namespace Kuros.Actors.Enemies
{
    /// <summary>
    /// Enemy_C2_waiterA02 shares the B1Fat hit-to-freeze mechanic.
    /// </summary>
    public partial class EnemyC2WaiterA02 : SampleEnemy
    {
        public override bool SupportsCombatProfile => !IsBoss;
    }
}

