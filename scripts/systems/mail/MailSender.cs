using Godot;

namespace Kuros.Systems.Mail;

/// <summary>同一发件人的所有信件共享姓名和肖像。无肖像时沿用信封图标。</summary>
[GlobalClass]
public partial class MailSender : Resource
{
    [Export] public string DisplayName { get; set; } = "";
    [Export] public Texture2D? Portrait { get; set; }
}
