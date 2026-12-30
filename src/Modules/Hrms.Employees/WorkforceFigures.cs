using Hrms.Contracts;
using Hrms.Platform;
using Microsoft.EntityFrameworkCore;

namespace Hrms.Employees;

internal sealed class WorkforceFigures(HrmsDbContext db, ICurrentUser user, BusinessCalendar calendar) : IWorkforceFigures
{
    public async Task<IReadOnlyList<PersonFigure>> SinceAsync(DateOnly from, CancellationToken ct)
    {
        var today = calendar.Today;
        var people = await db.Set<Employment>().AsNoTracking().Where(e => e.LastDay == null || e.LastDay >= from)
            .Select(e => new { e.Id, e.HireDate, e.LastDay, e.Person.Gender, e.Person.DateOfBirth }).ToListAsync(ct);
        var ended = db.Set<Employment>().Where(e => e.LastDay == null || e.LastDay >= from).Select(e => e.Id);
        var jobs = (await db.Set<Assignment>().AsNoTracking().Where(a => ended.Contains(a.EmploymentId)).OrderBy(a => a.EffectiveFrom)
            .Select(a => new { a.EmploymentId, Job = new JobFigure(a.EffectiveFrom, a.EffectiveTo, a.PositionId, a.ManagerId) }).ToListAsync(ct)).ToLookup(a => a.EmploymentId, a => a.Job);
        var leaving = (await db.Set<LifecycleEvent>().AsNoTracking().Where(e => e.Event == EmployeeEvent.Separation && ended.Contains(e.EmploymentId)).OrderBy(e => e.Date)
            .Select(e => new { e.EmploymentId, e.ReasonCode }).ToListAsync(ct)).ToLookup(e => e.EmploymentId, e => e.ReasonCode);
        var contracts = (await db.Set<EmploymentContract>().AsNoTracking().Where(c => c.From <= today && ended.Contains(c.EmploymentId)).OrderBy(c => c.From)
            .Select(c => new { c.EmploymentId, c.Type }).ToListAsync(ct)).ToLookup(c => c.EmploymentId, c => c.Type.ToString());
        return people.Select(p => new PersonFigure(p.Id, p.HireDate, p.LastDay, p.LastDay is null ? null : leaving[p.Id].LastOrDefault(), contracts[p.Id].LastOrDefault(), p.Gender?.ToString(), p.DateOfBirth, jobs[p.Id].ToList())).ToList();
    }

    public async Task<IReadOnlyDictionary<string, string>> LeavingReasonsAsync(CancellationToken ct) =>
        (await db.Set<EventReason>().AsNoTracking().Where(r => r.Event == EmployeeEvent.Separation).ToListAsync(ct)).ToDictionary(r => r.Code, r => user.Language == "bn" ? r.NameBn ?? r.Name : r.Name);
}
