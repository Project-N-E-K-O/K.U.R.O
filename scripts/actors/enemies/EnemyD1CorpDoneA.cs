using Godot;
using Kuros.Core;
using Kuros.Core.Effects;
using Kuros.Controllers;
using Kuros.Actors.Enemies.Attacks;

namespace Kuros.Actors.Enemies
{
	public partial class EnemyD1CorpDoneA : SampleEnemy
	{
		public override bool SupportsCombatProfile => !IsBoss;
	}
}
