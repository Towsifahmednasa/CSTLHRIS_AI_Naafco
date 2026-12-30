using Hrms.Contracts;
using Hrms.Platform;
using Microsoft.EntityFrameworkCore;

namespace Hrms.Employees;

internal sealed record Due(Guid EmploymentId, string FullName, string Kind, DateOnly Date, string? Title);

/// <summary>Days in the life of an employment that somebody must not forget, and the tasks for people who join or leave.</summary>
internal sealed class ComingDays(HrmsDbContext db, ICurrentUser user, EmployeeTasks tasks, BusinessCalendar calendar) : IOpenMatters
{
    public static async Task<List<Due>> OfAsync(HrmsDbContext db, IQueryable<Employment> people, DateOnly today, DateOnly until, CancellationToken ct)
    {
        var staff = people.Where(e => e.LastDay == null || e.LastDay >= today);
        var probation = await staff.Where(e => e.LastDay == null && e.ConfirmedOn == null && e.ProbationUntil <= until)
            .Select(e => new Due(e.Id, e.Person.FullName, "Probation", e.ProbationUntil!.Value, null)).ToListAsync(ct);
        var contracts = await staff.Where(e => e.LastDay == null).Select(e => new { e.Id, e.Person.FullName, e.Contracts.OrderByDescending(c => c.From).First().Until })
            .Where(e => e.Until <= until).Select(e => new Due(e.Id, e.FullName, "Contract", e.Until!.Value, null)).ToListAsync(ct);
        var leaving = await staff.Where(e => e.LastDay <= until).Select(e => new Due(e.Id, e.Person.FullName, "LastDay", e.LastDay!.Value, null)).ToListAsync(ct);
        var documents = await (from d in db.Set<EmployeeDocument>() join e in staff on d.EmploymentId equals e.Id where d.ExpiresOn <= until
                               select new Due(e.Id, e.Person.FullName, "Document", d.ExpiresOn!.Value, d.Title)).ToListAsync(ct);
        var papers = await staff.Where(e => e.LastDay == null && e.Person.PaperEndsOn <= until).Select(e => new Due(e.Id, e.Person.FullName, "Paper", e.Person.PaperEndsOn!.Value, null)).ToListAsync(ct);
        var retiring = await staff.Where(e => e.LastDay == null && e.RetiresOn <= until).Select(e => new Due(e.Id, e.Person.FullName, "Retirement", e.RetiresOn!.Value, null)).ToListAsync(ct);
        return probation.Concat(contracts).Concat(leaving).Concat(documents).Concat(papers).Concat(retiring).OrderBy(d => d.Date).ToList();
    }

    public async Task<IReadOnlyList<Matter>> MattersAsync(DateOnly until, CancellationToken ct)
    {
        var all = await tasks.MattersAsync(until, ct);
        if (user.IsHr())
            all.AddRange((await OfAsync(db, db.Set<Employment>(), calendar.Today, until, ct)).Select(View));
        else if (user.EmploymentId is { } me)
        {
            // A manager is told of the ends of probation and of jobs in the team. Papers are between the person and HR.
            var team = db.Set<Employment>().Where(e => e.Assignments.OrderByDescending(a => a.EffectiveFrom).First().ManagerId == me);
            all.AddRange((await OfAsync(db, team, calendar.Today, until, ct)).Where(d => d.Kind is "Probation" or "Contract" or "LastDay").Select(View));
        }
        return all;
    }

    private static Matter View(Due d) =>
        new(d.Kind, d.Title ?? "", d.FullName, null, d.Date, $"/employees/{d.EmploymentId}{d.Kind switch { "Document" => "?tab=documents", "Paper" => "?tab=personal", _ => "" }}");
}
