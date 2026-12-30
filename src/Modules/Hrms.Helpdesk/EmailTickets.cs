using System.Text.RegularExpressions;
using Hrms.Contracts;
using Hrms.Platform;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace Hrms.Helpdesk;

/// <summary>An email that was taken, so that the same one never becomes two tickets.</summary>
public sealed class TakenEmail(string messageId, DateTimeOffset at) : TenantEntity, INotAudited
{
    public string MessageId { get; private set; } = messageId;
    public DateTimeOffset At { get; private set; } = at;
}

/// <summary>
/// Makes tickets of what employees write to the mailbox of HR. Only an address that stands in one employee's record counts.
/// The number of a ticket in the subject adds to that ticket, if it is their own. What HR answers is read in the program, never sent by email.
/// </summary>
internal sealed partial class EmailTickets(
    HrmsDbContext db, IMailbox mailbox, TicketService tickets, IEmployeeDirectory employees, IVirusScanner scanner, TimeProvider clock, ILogger<EmailTickets> logger) : IBackgroundWork
{
    private const int KeepDays = 90, MostFiles = 10;

    public async Task RunAsync(CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        await db.Set<TakenEmail>().Where(e => e.At < now.AddDays(-KeepDays)).ExecuteDeleteAsync(ct);
        if (!mailbox.IsOn || (await tickets.SettingsAsync(ct)).EmailCategoryId is not { } category)
            return;
        // Somebody who shares an address with somebody else cannot be told apart.
        var people = (await employees.EveryoneAsync(ct)).ToDictionary(p => p.Id, p => p.FullName);
        var senders = (await employees.EmailsAsync([.. people.Keys], ct)).GroupBy(e => e.Value.Trim(), e => e.Key, StringComparer.OrdinalIgnoreCase).Where(g => g.Count() == 1).ToDictionary(g => g.Key, g => g.Single(), StringComparer.OrdinalIgnoreCase);
        try
        {
            await mailbox.ReadAsync(async email =>
            {
                db.ChangeTracker.Clear(); // nothing of one that failed
                if (email.IsAutomatic || !senders.TryGetValue(email.From.Trim(), out var sender))
                    return false;
                var key = Words.Cut(email.Id, 200);
                await using var transaction = await db.Database.BeginTransactionAsync(ct);
                await db.HoldAsync("helpdesk-mailbox", ct);
                if (await db.Set<TakenEmail>().AnyAsync(e => e.MessageId == key, ct))
                    return true;
                var files = await FilesAsync(email.Files, ct);
                db.Add(new TakenEmail(key, now));
                await tickets.TakeEmailAsync(sender, people[sender], category, Number().Match(email.Subject) is { Success: true } number ? number.Value.ToUpperInvariant() : null, email.Subject, OwnWords(email.Text), files, ct);
                await db.SaveChangesAsync(ct);
                await transaction.CommitAsync(ct);
                db.ChangeTracker.Clear();
                return true;
            }, ct);
        }
        catch (Exception e) when (!ct.IsCancellationRequested)
        {
            db.ChangeTracker.Clear();
            logger.LogWarning(e, "The mailbox of the helpdesk could not be read.");
        }
    }

    /// <summary>What may be uploaded may also be mailed, and is looked at in the same way.</summary>
    private async Task<List<Upload>> FilesAsync(IReadOnlyList<IncomingFile> files, CancellationToken ct)
    {
        var good = new List<Upload>();
        foreach (var file in files.Take(MostFiles))
        {
            if (Uploads.Check(file.Name, file.Content) is not { } upload)
                continue;
            if (!scanner.IsOn || await scanner.FindAsync(new MemoryStream(file.Content), ct) is null)
                good.Add(upload);
        }
        return good;
    }

    /// <summary>Without the older emails that mail programs put below an answer.</summary>
    internal static string OwnWords(string text)
    {
        var lines = text.ReplaceLineEndings("\n").Split('\n').ToList();
        var end = lines.FindIndex(l => Quoted().IsMatch(l));
        return string.Join('\n', end >= 0 ? lines[..end] : lines).Trim();
    }

    [GeneratedRegex(@"\bH-\d{4}-\d{4,}\b", RegexOptions.IgnoreCase)]
    private static partial Regex Number();

    [GeneratedRegex(@"^\s*(>|-{2,}\s*Original Message\s*-{2,}|_{20,}\s*$|On .{5,200} wrote:\s*$)", RegexOptions.IgnoreCase, 200)]
    private static partial Regex Quoted();
}
