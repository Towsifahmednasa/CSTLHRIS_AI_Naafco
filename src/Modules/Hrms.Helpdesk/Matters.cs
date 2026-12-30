using Hrms.Contracts;
using Hrms.Platform;
using Microsoft.EntityFrameworkCore;

namespace Hrms.Helpdesk;

/// <summary>Tickets that the caller answers, by when an answer or the solution was promised. While the employee has to answer, the clock stands.</summary>
internal sealed class WaitingTickets(TicketService service, BusinessCalendar calendar) : IOpenMatters
{
    public async Task<IReadOnlyList<Matter>> MattersAsync(DateOnly until, CancellationToken ct)
    {
        var end = until.AddDays(1).ToDateTime(default);
        var open = await (await service.ToHelpAsync(ct)).AsNoTracking().Where(t => t.State != TicketState.Solved && t.State != TicketState.Closed && t.State != TicketState.Waiting && (t.AnsweredAt == null ? t.AnswerDue : t.SolveDue) < end)
            .OrderBy(t => t.SolveDue).Take(500).ToListAsync(ct);
        return open.Select(t => (Ticket: t, Due: t.AnsweredAt is null ? t.AnswerDue : t.SolveDue))
            // Late by the hour, shown by the day: a promise broken this morning counts from yesterday.
            .Select(x => new Matter("Ticket", $"{x.Ticket.Number}: {x.Ticket.Subject}", null, x.Ticket.HelperName, DateOnly.FromDateTime(x.Due) is var day && x.Due < calendar.LocalNow && day == calendar.Today ? day.AddDays(-1) : day, $"/helpdesk/tickets/{x.Ticket.Id}")).ToList();
    }
}
