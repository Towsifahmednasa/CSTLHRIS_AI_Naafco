using Hrms.Contracts;
using Hrms.Platform;
using Microsoft.EntityFrameworkCore;

namespace Hrms.Helpdesk;

/// <summary>Ready answers, and tickets that the caller wrote or answers.</summary>
internal sealed class HelpSearch(HrmsDbContext db, TicketService tickets, ArticleService articles, ICurrentUser user) : ISearch
{
    public async Task<IReadOnlyList<Found>> FindAsync(string text, int most, CancellationToken ct)
    {
        var bangla = tickets.IsBangla;
        bool Fits(string words) => words.Contains(text, StringComparison.OrdinalIgnoreCase);
        var answers = (await articles.ReadableAsync(ct)).Where(a => Fits(a.Data.TitleIn(bangla)) || Fits(a.Data.TextIn(bangla))).Take(most)
            .Select(a => new Found("Article", a.Data.TitleIn(bangla), null, $"/helpdesk/articles/{a.Id}"));
        var helps = (await tickets.ToHelpAsync(ct)).Select(t => t.Id);
        var asked = await db.Set<Ticket>().AsNoTracking().Where(t => (t.RequesterId == user.EmploymentId || helps.Contains(t.Id)) && (t.Number.Contains(text) || t.Subject.Contains(text)))
            .OrderByDescending(t => t.At).Take(most).Select(t => new { t.Id, t.Number, t.Subject }).ToListAsync(ct);
        return [.. answers, .. asked.Select(t => new Found("Ticket", t.Subject, t.Number, $"/helpdesk/tickets/{t.Id}"))];
    }
}
