using System.Net;
using System.Text.RegularExpressions;
using Hrms.Contracts;
using Hrms.Platform;
using MailKit;
using MailKit.Net.Imap;
using MailKit.Search;
using MailKit.Security;
using Microsoft.Extensions.Logging;
using MimeKit;

namespace Hrms.Administration;

/// <summary>Reads the inbox of "Tenants:…:Mailbox" by IMAP. Nothing is ever deleted there.</summary>
internal sealed class ImapMailbox(TenantCatalog tenants, ICurrentUser user, ILogger<ImapMailbox> logger) : IMailbox
{
    private const int MostAtOnce = 30;
    private const uint MaxBytes = 25 * 1024 * 1024;

    private MailboxOptions? Server => tenants.Get(user.TenantId).Mailbox is { Host.Length: > 0, UserName.Length: > 0 } server ? server : null;

    public bool IsOn => Server is not null;

    public async Task ReadAsync(Func<IncomingEmail, Task<bool>> take, CancellationToken ct)
    {
        if (Server is not { } server)
            return;
        using var client = new ImapClient { Timeout = 20_000 };
        await client.ConnectAsync(server.Host, server.Port, server.Unencrypted ? SecureSocketOptions.None : server.Port == 993 ? SecureSocketOptions.SslOnConnect : SecureSocketOptions.StartTls, ct);
        await client.AuthenticateAsync(server.UserName, server.Password ?? "", ct);
        await client.Inbox.OpenAsync(FolderAccess.ReadWrite, ct);
        var unread = (await client.Inbox.SearchAsync(SearchQuery.NotSeen, ct)).Take(MostAtOnce).ToList();
        foreach (var summary in await client.Inbox.FetchAsync(unread, MessageSummaryItems.UniqueId | MessageSummaryItems.Size, ct))
        {
            var isTaken = false;
            if (summary.Size <= MaxBytes)
            {
                try
                {
                    isTaken = await take(EmailFile.Read(await client.Inbox.GetMessageAsync(summary.UniqueId, ct), $"{client.Inbox.UidValidity}-{summary.UniqueId}"));
                }
                catch (Exception e) when (e is not (IOException or ProtocolException or OperationCanceledException))
                {
                    // The others must not wait for one that cannot be taken. Without its words: logs are read by more people.
                    logger.LogWarning(e, "An email in the mailbox of customer {Tenant} could not be taken.", user.TenantId);
                    continue;
                }
            }
            await client.Inbox.AddFlagsAsync(summary.UniqueId, isTaken ? MessageFlags.Seen : MessageFlags.Seen | MessageFlags.Flagged, true, ct);
        }
        await client.DisconnectAsync(true, ct);
    }
}

public static partial class EmailFile
{
    /// <param name="number">Stands for the message when its sender gave it none.</param>
    public static IncomingEmail Read(MimeMessage m, string number)
    {
        var files = m.Attachments.OfType<MimePart>().Where(p => p.Content is not null).Select(p =>
        {
            using var memory = new MemoryStream();
            p.Content!.DecodeTo(memory);
            return new IncomingFile(p.FileName ?? "file", memory.ToArray());
        }).ToList();
        var isAutomatic = (m.Headers["Auto-Submitted"] is { } auto && !auto.Trim().StartsWith("no", StringComparison.OrdinalIgnoreCase)) || m.Headers["Precedence"]?.Trim().ToLowerInvariant() is "bulk" or "list" or "junk" || m.Headers.Contains("List-Id");
        return new(m.MessageId ?? number, m.From.Mailboxes.FirstOrDefault()?.Address ?? "", m.Subject ?? "", m.TextBody ?? PlainOf(m.HtmlBody ?? ""), isAutomatic, files);
    }

    private static string PlainOf(string html) => WebUtility.HtmlDecode(Tags().Replace(Breaks().Replace(Hidden().Replace(html, ""), "\n"), ""));

    [GeneratedRegex(@"<(style|script|head)\b.*?</\1\s*>", RegexOptions.IgnoreCase | RegexOptions.Singleline, 1000)]
    private static partial Regex Hidden();

    [GeneratedRegex(@"<br\s*/?>|</(p|div|li|tr|h[1-6])\s*>", RegexOptions.IgnoreCase, 1000)]
    private static partial Regex Breaks();

    [GeneratedRegex("<[^>]*>", RegexOptions.None, 1000)]
    private static partial Regex Tags();
}
