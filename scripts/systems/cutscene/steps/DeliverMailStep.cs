using Godot;
using Kuros.Managers;
using System.Threading.Tasks;

namespace Kuros.Systems.Cutscene;

/// <summary>剧情明确到达这一步时投信。跳过仍投递，取消或无存档时不投递。</summary>
[GlobalClass]
public partial class DeliverMailStep : CutsceneStep
{
    /// <summary>resources/mail/inbox.tres 中投递方式为 Story 的邮件 ID。</summary>
    [Export] public string MailId { get; set; } = "";

    public override Task Execute(CutsceneContext ctx)
    {
        if (!ctx.IsCancelled && SaveManager.Instance is { CurrentGameData: not null } saves
            && !saves.DeliverStoryMail(MailId))
            GD.PushWarning($"[DeliverMailStep] 投递失败 {MailId}");
        return Task.CompletedTask;
    }
}
