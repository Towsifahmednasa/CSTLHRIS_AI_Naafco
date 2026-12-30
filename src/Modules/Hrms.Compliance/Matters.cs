using Hrms.Contracts;
using Hrms.Platform;
using Microsoft.EntityFrameworkCore;

namespace Hrms.Compliance;

/// <summary>What the law asks for, and what was decided after an incident.</summary>
internal sealed class DueDuties(HrmsDbContext db, DutyService duties, ICurrentUser user, IEmployeeDirectory employees) : IOpenMatters
{
    public async Task<IReadOnlyList<Matter>> MattersAsync(DateOnly until, CancellationToken ct)
    {
        var (isOfficer, me) = (duties.IsOfficer, user.EmploymentId);
        var tasks = await db.Set<DutyTask>().AsNoTracking().Where(t => t.State == DutyState.Open && t.Due <= until && (isOfficer || (me != null && t.OwnerId == me))).ToListAsync(ct);
        var actions = (await db.Set<Incident>().AsNoTracking().Where(i => i.State != IncidentState.Closed).Select(i => new { i.Id, i.Number, i.Actions }).ToListAsync(ct))
            .SelectMany(i => i.Actions.Select(a => (i.Id, i.Number, Action: a))).Where(x => x.Action.DoneOn is null && x.Action.Due <= until && (isOfficer || x.Action.OwnerId == me)).ToList();
        if (tasks.Count + actions.Count == 0)
            return [];
        var (all, names) = (await duties.DutiesAsync(ct), await employees.NamesAsync(tasks.Select(t => t.OwnerId).Concat(actions.Select(a => a.Action.OwnerId)).Distinct().ToList(), ct));
        string? Owner(Guid id) => id == me ? null : names.GetValueOrDefault(id);
        return tasks.Select(t => new Matter("Duty", all[t.DutyId].In(duties.IsBangla), null, Owner(t.OwnerId), t.Due, $"/compliance/tasks/{t.Id}"))
            .Concat(actions.Select(a => new Matter("IncidentAction", $"{a.Number}: {a.Action.Text}", null, Owner(a.Action.OwnerId), a.Action.Due, $"/compliance/incidents/{a.Id}"))).ToList();
    }
}
