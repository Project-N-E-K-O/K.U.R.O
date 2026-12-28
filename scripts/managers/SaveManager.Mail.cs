using Godot;
using Kuros.Systems;
using Kuros.Systems.Mail;
using System;
using System.Collections.Generic;
using System.Linq;
using Map = Godot.Collections.Dictionary;

namespace Kuros.Managers;

internal sealed record InboxLetter(MailDefinition Content, DateTimeOffset ReceivedAt, bool IsRead);

public partial class SaveManager
{
    private const string CatalogPath = "res://resources/mail/inbox.tres";
    private IReadOnlyDictionary<string, MailDefinition>? _catalog;
    private IReadOnlyDictionary<string, MailDefinition> Catalog =>
        _catalog ??= GD.Load<MailCatalog>(CatalogPath)?.Index() ?? new Dictionary<string, MailDefinition>();

    internal event Action? InboxChanged;

    internal IEnumerable<InboxLetter> ReadInbox()
    {
        if (CurrentGameData == null) yield break;
        foreach (var (key, value) in CurrentGameData.Inbox)
        {
            if (key.VariantType != Variant.Type.String || !Catalog.TryGetValue(key.AsString(), out var content)
                || value.VariantType != Variant.Type.Dictionary) continue;
            var state = value.AsGodotDictionary();
            long at = state.GetValueOrDefault("at", 0).AsInt64();
            if (at <= 0 || at > DateTimeOffset.MaxValue.ToUnixTimeMilliseconds()) continue;
            yield return new InboxLetter(content, DateTimeOffset.FromUnixTimeMilliseconds(at),
                state.GetValueOrDefault("read", false).AsBool());
        }
    }

    // 每封信在一个档案内只投递一次。结算信与结算记录使用同一次写盘。
    private bool AddRunMail(GameSaveData updated, RunOutcome outcome) =>
        AddLetters(updated, Catalog.Values.Where(m => m.DeliverOn == MailTrigger.RunFinished
            || (m.DeliverOn == MailTrigger.RunCleared && outcome == RunOutcome.Cleared)));

    private static bool AddLetters(GameSaveData updated, IEnumerable<MailDefinition> letters)
    {
        var inbox = updated.Inbox;
        Map? next = null;
        foreach (var mail in letters)
        {
            if (inbox.ContainsKey(mail.MailId)) continue;
            next ??= inbox.Duplicate();
            next[mail.MailId] = new Map { ["at"] = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(), ["read"] = false };
        }
        if (next == null) return false;
        updated.Inbox = next;
        return true;
    }

    internal bool DeliverHomeMail() =>
        Deliver(Catalog.Values.Where(m => m.DeliverOn == MailTrigger.Home));

    internal bool DeliverStoryMail(string id)
    {
        if (!Catalog.TryGetValue(id, out var mail) || mail.DeliverOn != MailTrigger.Story)
        {
            GD.PushWarning($"[Mail] 请在收件箱目录注册剧情邮件 {id}");
            return false;
        }
        return Deliver(new[] { mail });
    }

    private bool Deliver(IEnumerable<MailDefinition> letters)
    {
        if (CurrentGameData is not { } current) return false;
        var updated = GameSaveData.FromDictionary(current.ToDictionary());
        return !AddLetters(updated, letters) || CommitMail(updated);
    }

    internal bool MarkMailRead(GameSaveData expected, string id)
    {
        if (expected != CurrentGameData || !Catalog.ContainsKey(id)) return false;
        var inbox = expected.Inbox;
        if (!inbox.TryGetValue(id, out var value) || value.VariantType != Variant.Type.Dictionary) return false;
        var entry = value.AsGodotDictionary();
        if (entry.GetValueOrDefault("read", false).AsBool()) return true;

        // ToDictionary 只复制顶层，修改前还需复制信箱和这封信的状态。
        var updated = GameSaveData.FromDictionary(expected.ToDictionary());
        var next = inbox.Duplicate();
        var read = entry.Duplicate();
        read["read"] = true;
        next[id] = read;
        updated.Inbox = next;
        return CommitMail(updated);
    }

    private bool CommitMail(GameSaveData updated)
    {
        if (!CommitProgress(updated, equipmentChanged: false)) return false;
        InboxChanged?.Invoke();
        return true;
    }
}
