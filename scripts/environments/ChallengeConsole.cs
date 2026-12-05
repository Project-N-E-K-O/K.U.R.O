using Godot;
using Kuros.Core;
using Kuros.Core.Interactions;
using Kuros.Systems.Challenges;

namespace Kuros.Environments;
public partial class ChallengeConsole : WorldActionInteractable
{
    [Export] public NodePath ChallengePath { get; set; } = new("../Challenge");
    private ChallengeRoomController? Controller => GetNodeOrNull<ChallengeRoomController>(ChallengePath);
    protected override bool CanActivate(GameActor actor) => Controller?.Run?.State == ChallengeState.Ready;
    protected override string GetPrompt(GameActor actor) => (Controller?.StatusText ?? "未连接挑战控制器")
        + (Controller?.Run?.State == ChallengeState.Ready ? "\n[{KEY}] 开启挑战" : "");
    protected override void PerformAction(GameActor actor) => Controller?.StartChallenge(actor);
}
