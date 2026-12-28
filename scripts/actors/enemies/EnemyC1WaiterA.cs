using Godot;
using Kuros.Core;
using Kuros.Core.Effects;
using Kuros.Controllers;
using Kuros.Actors.Enemies.Attacks;

namespace Kuros.Actors.Enemies
{
    /// <summary>
    /// Enemy_C1_waiterA shares the B1Fat hit-to-freeze mechanic.
    /// </summary>
    public partial class EnemyC1WaiterA : SampleEnemy
    {
        public override bool SupportsCombatProfile => !IsBoss;
    }
}

