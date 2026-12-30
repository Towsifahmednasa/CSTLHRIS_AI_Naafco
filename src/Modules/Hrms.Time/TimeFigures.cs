using Hrms.Contracts;
using Hrms.Platform;
using Microsoft.EntityFrameworkCore;

namespace Hrms.Time;

internal sealed class TimeFigures(HrmsDbContext db, ICurrentUser user) : ITimeFigures
{
    public async Task<IReadOnlyList<AttendanceFigure>> AttendanceAsync(DateOnly from, DateOnly to, CancellationToken ct) =>
        (await db.Set<Timesheet>().AsNoTracking().Where(t => t.Month >= from && t.Month <= to).ToListAsync(ct))
            .Select(t => new AttendanceFigure(t.EmploymentId, t.Month, t.Totals.WorkDays, t.Totals.Absent, t.Totals.Late, t.Totals.CountedOvertime)).ToList();

    public async Task<IReadOnlyList<LeaveFigure>> LeaveAsync(DateOnly from, DateOnly to, CancellationToken ct) =>
        (await db.Set<LeaveRequest>().Where(r => r.State == LeaveState.Approved && r.From >= from && r.From <= to)
            .GroupBy(r => new { r.EmploymentId, r.LeaveTypeId, r.From.Year, r.From.Month }).Select(g => new { g.Key, Days = g.Sum(r => r.Days) }).ToListAsync(ct))
            .Select(g => new LeaveFigure(g.Key.EmploymentId, new(g.Key.Year, g.Key.Month, 1), g.Key.LeaveTypeId, g.Days)).ToList();

    public async Task<IReadOnlyList<Choice>> LeaveTypesAsync(CancellationToken ct) =>
        (await db.Set<LeaveType>().AsNoTracking().OrderBy(t => t.Code).ToListAsync(ct)).Select(t => new Choice(t.Id, user.Language == "bn" ? t.Rules.NameBn ?? t.Rules.Name : t.Rules.Name)).ToList();
}
