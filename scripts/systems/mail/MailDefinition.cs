using Godot;

namespace Kuros.Systems.Mail;

public enum MailTrigger { Story, Home, RunFinished, RunCleared }

[GlobalClass]
public partial class MailDefinition : Resource
{
    /// <summary>档案中的永久标识，发布后不要更改。</summary>
    [Export] public string MailId { get; set; } = "";
    [Export] public MailSender Sender { get; set; } = null!;
    [Export] public string Subject { get; set; } = "";
    [Export(PropertyHint.MultilineText)] public string Body { get; set; } = "";
    /// <summary>可选。仅打开正文时加载。</summary>
    [Export(PropertyHint.File, "*.png,*.webp,*.jpg,*.svg,*.tres")] public string ImagePath { get; set; } = "";
    /// <summary>Story 由过场步骤投递。其他时机对每个档案只投递一次。</summary>
    [Export] public MailTrigger DeliverOn { get; set; } = MailTrigger.Story;
}
