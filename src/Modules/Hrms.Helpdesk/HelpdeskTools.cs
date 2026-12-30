using System.ComponentModel;
using Hrms.Contracts;
using Hrms.Platform;
using Microsoft.EntityFrameworkCore;

namespace Hrms.Helpdesk;

/// <summary>The assistant reads the person's own tickets and, for a helper, the numbers of the queue. It never reads a confidential ticket of somebody else.</summary>
internal sealed class HelpdeskTools(HrmsDbContext db, ICurrentUser user, BusinessCalendar calendar, TicketService tickets, ArticleService articles) : IAssistantTools
{
    private readonly List<AssistantForm> _forms = [];

    public IReadOnlyList<AssistantForm> Forms => _forms;

    public IEnumerable<AssistantTool> Tools =>
    [
        new("get_my_tickets", "The questions that the person asking sent to HR: number, subject, state, who answers and by when.", Mine),
        new("get_ticket_queue", "For helpers: open tickets by subject, the late ones first. Confidential subjects are left out.", Queue),
        new("find_help_articles", "Searches the answers to common questions that HR has written.", Find),
        new("prepare_ticket", "Fills in the form for a question to HR. It sends nothing.", Prepare),
    ];

    private async Task<object> Mine(CancellationToken ct = default)
    {
        if (user.EmploymentId is not { } me)
            return "This account is not linked to an employee.";
        var categories = await tickets.CategoriesAsync(ct);
        return (await db.Set<Ticket>().AsNoTracking().Where(t => t.RequesterId == me).OrderByDescending(t => t.At).Take(20).ToListAsync(ct))
            .Select(t => new { t.Number, t.Subject, About = categories[t.CategoryId].Data.In(tickets.IsBangla), State = t.State.ToString(), Sent = t.At, AnsweredBy = t.HelperName, SolveBy = t.IsOver ? null : (DateTime?)t.SolveDue, WaitsForMe = t.State == TicketState.Waiting });
    }

    private async Task<object> Queue(CancellationToken ct = default)
    {
        var (categories, now) = (await tickets.CategoriesAsync(ct), calendar.LocalNow);
        var open = categories.Values.Where(c => !c.Data.IsConfidential).Select(c => c.Id).Intersect(await tickets.MineToHelpAsync(ct)).ToList();
        if (open.Count == 0)
            return "The person does not answer tickets.";
        var all = await (await tickets.ToHelpAsync(ct)).AsNoTracking().Where(t => open.Contains(t.CategoryId) && t.State != TicketState.Solved && t.State != TicketState.Closed).OrderBy(t => t.SolveDue).ToListAsync(ct);
        return new
        {
            Open = all.Count, Late = all.Count(t => t.IsSolveLate(now)), WithoutHelper = all.Count(t => t.HelperUserId is null), BySubject = all.GroupBy(t => t.CategoryId).Select(g => new { Subject = categories[g.Key].Data.In(tickets.IsBangla), Count = g.Count() }),
            Next = all.Take(20).Select(t => new { t.Number, t.Subject, Priority = t.Priority.ToString(), State = t.State.ToString(), t.HelperName, SolveBy = t.SolveDue, IsLate = t.IsSolveLate(now) }),
        };
    }

    private async Task<object> Find([Description("The question in a few words.")] string query, CancellationToken ct = default) =>
        (await articles.FindAsync(query, 4, ct)).Where(f => f.Kind == "Article").Select(f => new { f.Title, Text = Words.Cut(f.Text, 2000) }).ToList() is { Count: > 0 } found ? found : "No article fits.";

    private async Task<object> Prepare([Description("The subject in a few words.")] string subject, [Description("The question in the words of the person.")] string text,
        [Description("The name of the subject area that fits, from the list that this tool returns. Empty when none is clear.")] string? about = null, CancellationToken ct = default)
    {
        var categories = (await tickets.CategoriesAsync(ct)).Values.Where(c => !c.Data.IsRetired).ToList();
        var id = categories.FirstOrDefault(c => about is not null && (c.Data.Name.Equals(about.Trim(), StringComparison.OrdinalIgnoreCase) || c.Data.NameBn == about.Trim()))?.Id;
        _forms.Clear(); // the newest wish counts
        _forms.Add(new("ticket", $"/helpdesk?new=1&subject={Uri.EscapeDataString(Words.Cut(subject, 200))}&text={Uri.EscapeDataString(Words.Cut(text, 1000))}{(id is null ? "" : "&about=" + id)}"));
        return new { Result = "The form is filled in and shown below the answer. Nothing was sent: the person must open it, check it and send it.", Areas = categories.Select(c => c.Data.In(tickets.IsBangla)) };
    }
}
