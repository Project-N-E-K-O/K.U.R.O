using Godot;
using Kuros.Core;
using Kuros.Core.Interactions;
using Kuros.Systems.Challenges;

namespace Kuros.Environments;
public partial class ChallengeConsole : WorldActionInteractable
{
    [Export] public NodePath ChallengePath { get; set; } = new("../Challenge");
    private ChallengeRoomController? Controller => GetNodeOrNull<ChallengeRoomController>(ChallengePath);
    protected override bool CanActivate(GameActor actor) => Controller?.CanStart == true;
    protected override string GetPrompt(GameActor actor) => (Controller?.StatusText ?? ChallengeTexts.Get("error.not_connected"))
        + (Controller?.CanStart == true ? ChallengeTexts.Get("console.start") : "");
    protected override void PerformAction(GameActor actor) => Controller?.StartChallenge(actor);
}
