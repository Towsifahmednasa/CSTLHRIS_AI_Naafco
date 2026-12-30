using Hrms.Contracts;
using Hrms.Platform;
using Microsoft.EntityFrameworkCore;

namespace Hrms.Analytics;

/// <summary>Reports that are made by the clock and given to the same people each time.</summary>
public sealed class ReportService(HrmsDbContext db, ICurrentUser user, BusinessCalendar calendar, AnalyticsService analytics, IAccountDirectory accounts, INotifications notifications) : IBackgroundWork
{
    /// <summary>Who decides which figures go to whom.</summary>
    public static readonly string[] Keepers = [Roles.HrHead, Roles.HrAdmin, Roles.Management];

    public async Task RunAsync(CancellationToken ct)
    {
        var today = calendar.Today;
        foreach (var plan in (await db.Set<ReportPlan>().Where(p => p.NextOn <= today).OrderBy(p => p.NextOn).Take(20).ToListAsync(ct)).Where(p => p.Data.IsActive))
        {
            await MakeAsync(plan, ct);
            plan.MoveOn(today);
            await db.SaveChangesAsync(ct);
        }
    }

    /// <summary>The caller saves.</summary>
    public async Task<ReportRun> MakeAsync(ReportPlan plan, CancellationToken ct)
    {
        var data = plan.Data;
        var first = new DateOnly(calendar.Today.Year, calendar.Today.Month, 1);
        var run = new ReportRun(plan.Id, data.Name, data.Sections, data.UserIds, data.EmploymentIds, await analytics.WorkAsync(first.AddMonths(-data.Span), first.AddDays(-1), data.UnitId, null, ct), calendar.Now);
        db.Add(run);
        var readers = (await accounts.FindAsync(data.EmploymentIds, [], ct)).Select(a => a.UserId).Union(data.UserIds).ToList();
        notifications.Send(new("ReportReady", data.Name, "", $"/analytics?report={run.Id}"), readers);
        return run;
    }

    /// <summary>The caller got it, or decides about reports.</summary>
    public bool CanOpen(ReportRun run) => Keepers.Any(user.IsInRole) || run.UserIds.Contains(user.UserId) || (user.EmploymentId is { } me && run.EmploymentIds.Contains(me));

    public async Task<ReportRun> OpenAsync(Guid id, CancellationToken ct) =>
        await db.Set<ReportRun>().AsNoTracking().SingleOrDefaultAsync(r => r.Id == id, ct) is { } run && CanOpen(run) ? run : throw new NotFoundException("Report");

    public async Task CheckReadersAsync(PlanData data, CancellationToken ct)
    {
        foreach (var id in data.UserIds)
        {
            if (await accounts.GetAsync(id, ct) is null)
                throw new NotFoundException("Account");
        }
    }
}

internal sealed class ReportRetention(HrmsDbContext db, BusinessCalendar calendar) : IRetention
{
    public IReadOnlyList<string> Kinds => ["reports"];

    // A report holds no single person, so a dispute about somebody does not keep it.
    public Task<int> CountAsync(string kind, DateOnly before, IReadOnlySet<Guid> held, CancellationToken ct) => Due(before).CountAsync(ct);
    public Task<int> DeleteAsync(string kind, DateOnly before, IReadOnlySet<Guid> held, CancellationToken ct) => Due(before).ExecuteDeleteAsync(ct);

    private IQueryable<ReportRun> Due(DateOnly before)
    {
        var moment = calendar.Moment(before.ToDateTime(default));
        return db.Set<ReportRun>().Where(r => r.At < moment);
    }
}
