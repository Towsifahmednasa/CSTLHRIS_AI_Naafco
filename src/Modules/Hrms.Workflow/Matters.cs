using Hrms.Contracts;
using Hrms.Platform;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Hrms.Workflow;

/// <summary>Requests that wait for a decision: all of them for HR, otherwise those that the caller decides.</summary>
internal sealed class WaitingRequests(HrmsDbContext db, WorkflowService service, ICurrentUser user, IEmployeeDirectory employees, BusinessCalendar calendar) : IOpenMatters
{
    public async Task<IReadOnlyList<Matter>> MattersAsync(DateOnly until, CancellationToken ct)
    {
        var mine = (await service.InboxAsync(ct)).Select(r => r.Id).ToHashSet();
        var open = await db.Set<WorkflowRequest>().AsNoTracking().Include(r => r.Tasks).Where(r => r.Status == RequestStatus.Pending)
            .OrderBy(r => r.RequestedAt).Take(1000).ToListAsync(ct);
        var due = open.Where(r => (user.IsHr() || mine.Contains(r.Id)) && r.ActiveTasks.Any(t => t.DueAt is not null)).Select(r => (Request: r, Task: r.ActiveTasks.Where(t => t.DueAt is not null).MinBy(t => t.DueAt)!))
            .Select(x => (x.Request, x.Task, Day: DateOnly.FromDateTime(calendar.Local(x.Task.DueAt!.Value)))).Where(x => x.Day <= until).ToList();
        var names = await employees.NamesAsync(due.Select(x => x.Task.ApproverEmploymentId).OfType<Guid>().Distinct().ToList(), ct);
        return due.Select(x => new Matter("Approval", x.Request.TransactionType, x.Request.SubjectName,
            mine.Contains(x.Request.Id) ? null : x.Task.ApproverEmploymentId is { } id ? names.GetValueOrDefault(id) : x.Task.ApproverRole, x.Day, $"/approvals/{x.Request.Id}")).ToList();
    }
}

internal static class MatterEndpoints
{
    /// <summary>
    /// One list over all modules. It is in no area, so that a right for one area does not open the others here:
    /// only the fixed roles and the place in the organisation count.
    /// </summary>
    public static void MapMatters(this IEndpointRouteBuilder api)
    {
        var matters = api.MapGroup("/matters").WithTags("Matters");
        matters.MapGet("/", async (IServiceProvider services, ICompany company, BusinessCalendar calendar, CancellationToken ct, int days = 30) =>
        {
            var all = await AllAsync(services, company, calendar, days, ct);
            return new { calendar.Today, Late = all.Where(m => m.Due < calendar.Today).Sum(m => m.Count), Total = all.Sum(m => m.Count), Items = all.Take(1000) };
        });
        matters.MapGet("/export.xlsx", async (IServiceProvider services, ICompany company, BusinessCalendar calendar, CancellationToken ct, int days = 30) =>
            Excel.File("open-matters", ["Due", "Days late", "Kind", "About", "Employee", "Waits for", "How many"], (await AllAsync(services, company, calendar, days, ct))
                .Select(m => new object?[] { m.Due, Math.Max(0, calendar.Today.DayNumber - m.Due.DayNumber), m.Kind, m.Title, m.Who, m.Owner, m.Count })));
    }

    private static async Task<List<Matter>> AllAsync(IServiceProvider services, ICompany company, BusinessCalendar calendar, int days, CancellationToken ct)
    {
        var (until, off, all) = (calendar.Today.AddDays(Math.Clamp(days, 0, 365)), await company.OffAsync(ct), new List<Matter>());
        foreach (var source in services.GetServices<IOpenMatters>().Where(s => !Areas.IsOff(s.GetType(), off)))
            all.AddRange(await source.MattersAsync(until, ct));
        return all.OrderBy(m => m.Due).ThenBy(m => m.Kind).ThenBy(m => m.Who).ToList();
    }
}
