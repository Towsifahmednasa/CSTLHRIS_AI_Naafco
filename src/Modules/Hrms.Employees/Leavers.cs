using Hrms.Contracts;
using Hrms.Platform;
using Microsoft.EntityFrameworkCore;

namespace Hrms.Employees;

internal sealed class Families(HrmsDbContext db) : IFamily
{
    public async Task<IReadOnlyList<Relative>> OfAsync(Guid employmentId, CancellationToken ct) =>
        ((await db.Set<Employment>().AsNoTracking().Where(e => e.Id == employmentId).Select(e => e.Person.More).SingleOrDefaultAsync(ct))?.Family ?? []).Select(f => new Relative(f.Name, f.Relation.ToString(), f.BornOn)).ToList();
}

internal sealed class Leavers(HrmsDbContext db, EmployeeService employees) : ILeavers
{
    public async Task<IReadOnlyList<Leaver>> SinceAsync(DateOnly from, Guid? only, CancellationToken ct)
    {
        var rows = await db.Set<Employment>().AsNoTracking().Where(e => e.LastDay != null && (only == null ? e.LastDay >= from : e.Id == only)).OrderByDescending(e => e.LastDay).ThenBy(e => e.EmployeeNo)
            .Select(e => new { e.Id, e.EmployeeNo, e.Person.FullName, e.HireDate, e.LastDay }).ToListAsync(ct);
        var ids = rows.Select(r => r.Id).ToList();
        var jobs = (await employees.LastKnownAsync(ids, ct)).ToDictionary(j => j.Id);
        var ends = (await db.Set<LifecycleEvent>().AsNoTracking().Where(e => e.Event == EmployeeEvent.Separation && ids.Contains(e.EmploymentId)).OrderBy(e => e.Date)
            .Select(e => new { e.EmploymentId, e.ReasonCode, e.NoticeOn }).ToListAsync(ct)).ToLookup(e => e.EmploymentId);
        var terms = (await db.Set<EmploymentContract>().AsNoTracking().Where(c => ids.Contains(c.EmploymentId)).OrderBy(c => c.From)
            .Select(c => new { c.EmploymentId, c.From, c.Terms }).ToListAsync(ct)).ToLookup(c => c.EmploymentId);
        return rows.Select(r =>
        {
            var (end, agreed) = (ends[r.Id].LastOrDefault(), terms[r.Id].LastOrDefault(c => c.From <= r.LastDay)?.Terms);
            var job = jobs.GetValueOrDefault(r.Id);
            return new Leaver(r.Id, r.EmployeeNo, r.FullName, job?.Position ?? "", job?.Department ?? "", r.HireDate, r.LastDay!.Value, end?.ReasonCode, end?.NoticeOn, agreed?.CompanyNoticeDays, agreed?.EmployeeNoticeDays);
        }).ToList();
    }
}
