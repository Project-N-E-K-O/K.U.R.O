using Godot;
using System;
using System.Collections.Generic;
using System.Linq;

namespace Kuros.Systems.Mail;

[GlobalClass]
public partial class MailCatalog : Resource
{
    [Export] public Godot.Collections.Array<MailDefinition> Letters { get; set; } = new();

    internal IReadOnlyDictionary<string, MailDefinition> Index()
    {
        var result = new Dictionary<string, MailDefinition>(StringComparer.Ordinal);
        foreach (var group in Letters.Where(m => m != null).GroupBy(m => m.MailId))
        {
            var m = group.First();
            if (string.IsNullOrWhiteSpace(m.MailId) || m.MailId != m.MailId.Trim() || group.Skip(1).Any()
                || string.IsNullOrWhiteSpace(m.Sender?.DisplayName) || string.IsNullOrWhiteSpace(m.Subject)
                || string.IsNullOrWhiteSpace(m.Body))
            {
                GD.PushWarning($"[Mail] 邮件 ID 重复或必要信息缺失，已忽略 {m.ResourcePath} ({m.MailId})");
                continue;
            }
            result.Add(m.MailId, m);
        }
        return result;
    }
}
