using System.Threading.Tasks;
using Kuros.UI;

namespace Kuros.Systems.Cutscene;

// 揭幕期间由过场管理器持有玩家输入，并沿用上一场景的跳过进度。
internal partial class RevealCloudStep : CutsceneStep
{
    public override Task Execute(CutsceneContext ctx)
        => CloudSceneTransition.Find(ctx.Tree)?.RevealAsync() ?? Task.CompletedTask;
}
