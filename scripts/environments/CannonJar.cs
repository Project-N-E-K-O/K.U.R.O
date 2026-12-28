using Godot;
using Kuros.Actors.Enemies;
using Kuros.Core;
using Kuros.Managers;

namespace Kuros.Environments;

/// <summary>左翼主罐只认本房守卫。过场在入树后才定位，受击时按实际位置解析。</summary>
public partial class CannonJar : DestructibleStageController
{
    internal override bool AcceptsDamageFrom(GameActor? source) =>
        source is not EnemyF1RogueAICannon || !ReferenceEquals(source, OverloadRoom.FindAt(this)?.Guard);

    protected override void OnShellBroken()
    {
        if (OverloadRoom.FindAt(this) is not { JarBroken: false, Guard: EnemyF1RogueAICannon cannon }
            || !IsInstanceValid(cannon) || !cannon.IsInsideTree() || cannon.IsDeadOrDying || cannon.IsAIShutdown) return;
        cannon.GuardAttacks?.RequestFlood();
    }
}
