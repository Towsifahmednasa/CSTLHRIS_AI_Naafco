using System.ComponentModel;
using Hrms.Contracts;
using Hrms.Platform;
using Microsoft.EntityFrameworkCore;

namespace Hrms.Employees;

/// <summary>What the assistant may read about employees. Never an email address or a phone number.</summary>
internal sealed class EmployeeTools(HrmsDbContext db, ICurrentUser user, EmployeeService service, IPositionDirectory positions, BusinessCalendar calendar) : IAssistantTools
{
    public IEnumerable<AssistantTool> Tools =>
    [
        new("find_employees", "Finds employees this person may see today, by part of a name or employee number. Returns at most 30, and the total.", Find),
        new("get_employee", "One employee's present job and full job history, by exact employee number.", Get),
        new("get_headcount", "Approved, filled and vacant seats of every position today, with its department and grade.", Headcount),
    ];

    private async Task<object> Find([Description("Part of a name or number. Empty for everybody.")] string? search = null, CancellationToken ct = default)
    {
        var today = calendar.Today;
        var query = service.Visible().AsNoTracking()
            .Where(e => string.IsNullOrWhiteSpace(search) || e.Person.FullName.Contains(search) || e.EmployeeNo.Contains(search))
            .Select(e => new
            {
                e.EmployeeNo, e.Person.FullName, e.HireDate,
                Job = e.Assignments.FirstOrDefault(a => a.EffectiveFrom <= today && (a.EffectiveTo == null || a.EffectiveTo >= today)),
            }).Where(e => e.Job != null);
        var total = await query.CountAsync(ct);
        var rows = await query.OrderBy(e => e.EmployeeNo).Take(30).ToListAsync(ct);
        var found = await positions.GetAsync(rows.Select(r => r.Job!.PositionId).Distinct().ToList(), ct);
        var names = await service.NamesAsync(rows.Select(r => r.Job!.ManagerId).OfType<Guid>().Distinct().ToList(), ct);
        return new
        {
            total,
            employees = rows.Select(r => new
            {
                r.EmployeeNo, r.FullName, r.HireDate, Position = found[r.Job!.PositionId].Title, found[r.Job.PositionId].Department, found[r.Job.PositionId].Grade,
                Manager = r.Job.ManagerId is { } m ? names.GetValueOrDefault(m) : null,
            }),
        };
    }

    private async Task<object> Get(string employeeNo, CancellationToken ct)
    {
        var e = await service.Visible().AsNoTracking().Include(x => x.Person).Include(x => x.Assignments)
            .SingleOrDefaultAsync(x => x.EmployeeNo == employeeNo, ct) ?? throw new NotFoundException("Employee");
        var found = await positions.GetAsync(e.Assignments.Select(a => a.PositionId).Distinct().ToList(), ct);
        var names = await service.NamesAsync(e.Assignments.Select(a => a.ManagerId).OfType<Guid>().Distinct().ToList(), ct);
        return new
        {
            e.EmployeeNo, e.Person.FullName, e.HireDate,
            History = e.Assignments.OrderBy(a => a.EffectiveFrom).Select(a => new
            {
                a.EffectiveFrom, a.EffectiveTo, a.Event, a.ReasonCode, Position = found[a.PositionId].Title, found[a.PositionId].Department,
                found[a.PositionId].Grade, Manager = a.ManagerId is { } m ? names.GetValueOrDefault(m) : null,
            }),
        };
    }

    private async Task<object> Headcount(CancellationToken ct)
    {
        user.RequireRole(Roles.HrAdmin, Roles.HrHead, Roles.Management);
        var today = calendar.Today;
        var held = await db.Set<Assignment>().Where(a => a.EffectiveTo == null || a.EffectiveTo >= today).GroupBy(a => a.PositionId)
            .Select(g => new { g.Key, Today = g.Count(a => a.EffectiveFrom <= today), Taken = g.Count() }).ToDictionaryAsync(g => g.Key, ct);
        var all = await positions.GetAsync(await positions.FindAsync(null, null, ct), ct);
        return all.Values.Where(p => p.IsActive).OrderBy(p => p.Department).Select(p => new
        {
            p.Title, p.Department, p.Grade, Approved = p.ApprovedHeadcount, Filled = held.GetValueOrDefault(p.Id)?.Today ?? 0,
            Vacant = Math.Max(0, p.ApprovedHeadcount - (held.GetValueOrDefault(p.Id)?.Taken ?? 0)),
        });
    }
}
