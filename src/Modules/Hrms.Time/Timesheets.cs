using Hrms.Contracts;
using Hrms.Platform;
using Microsoft.EntityFrameworkCore;

namespace Hrms.Time;

/// <summary>What should be looked at before a month is closed.</summary>
public sealed record MonthState(DateOnly Month, DateOnly LastDay, bool HasEnded, string? ClosedByName, DateTimeOffset? ClosedAt, int MissingPunches, int OpenLeave, int OpenOvertime);

/// <summary>Closing a month writes down its totals, so that what payroll paid can always be explained.</summary>
public sealed class TimesheetService(
    HrmsDbContext db, ICurrentUser user, BusinessCalendar calendar, IEmployeeDirectory employees, IWorkflowService workflow, AttendanceService attendance, IEnumerable<ITimesheetUse> uses)
{
    public async Task<MonthState> StateAsync(DateOnly any, CancellationToken ct)
    {
        user.RequireRole(Roles.HrAdmin, Roles.HrHead);
        var (from, to) = TimeModule.MonthOf(any);
        var closed = await db.Set<ClosedMonth>().AsNoTracking().SingleOrDefaultAsync(m => m.Month == from, ct);
        if (closed is not null)
            return new(from, to, true, closed.ByName, closed.At, 0, 0, 0);
        var (_, people) = await employees.VisibleBetweenAsync(from, to, null, 0, int.MaxValue, ct);
        var days = await attendance.DaysAsync(people, from, to, ct);
        var leave = await db.Set<LeaveRequest>().Where(r => r.State == LeaveState.Submitted && r.From <= to && r.To >= from).Select(r => r.RequestId).ToListAsync(ct);
        var overtime = await db.Set<OvertimeClaim>().Where(c => c.ApprovedMinutes == null && c.Date >= from && c.Date <= to).Select(c => c.RequestId).ToListAsync(ct);
        var statuses = await workflow.StatusesAsync([.. leave, .. overtime], ct);
        int Open(List<Guid> ids) => ids.Count(id => statuses[id] is RequestStatus.Pending or RequestStatus.Returned);
        return new(from, to, to < calendar.Today, null, null, days.Values.Sum(d => d.Count(x => x.Status == DayStatus.MissingPunch)), Open(leave), Open(overtime));
    }

    public async Task<int> CloseAsync(DateOnly any, CancellationToken ct)
    {
        user.RequireRole(Roles.HrAdmin);
        var (from, to) = TimeModule.MonthOf(any);
        if (to >= calendar.Today)
            throw new DomainException("time.month_runs", "A month can be closed after its last day.");
        if (!await db.Set<TimeSettings>().AnyAsync(s => s.StartsOn <= to, ct))
            throw new DomainException("time.not_judged", "Attendance is not kept for this month.");
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await db.HoldAsync("month", ct);
        if (await db.Set<ClosedMonth>().AnyAsync(m => m.Month == from, ct))
            throw new ConflictException("This month is closed already.");
        db.Add(new ClosedMonth(from, user.DisplayName, calendar.Now));
        var (_, people) = await employees.VisibleBetweenAsync(from, to, null, 0, int.MaxValue, ct);
        foreach (var (id, days) in await attendance.DaysAsync(people, from, to, ct))
            db.Add(new Timesheet(id, from, AttendanceTotals.Of(days)));
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return people.Count;
    }

    public async Task ReopenAsync(DateOnly any, CancellationToken ct)
    {
        user.RequireRole(Roles.HrAdmin);
        var (from, _) = TimeModule.MonthOf(any);
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await db.HoldAsync("month", ct);
        var month = await db.Set<ClosedMonth>().SingleOrDefaultAsync(m => m.Month == from, ct) ?? throw new NotFoundException("Closed month");
        foreach (var use in uses)
        {
            if (await use.IsUsedAsync(from, ct))
                throw new DomainException("time.month_paid", "Payroll has used this month, so it cannot be opened again.");
        }
        db.Remove(month);
        db.RemoveRange(await db.Set<Timesheet>().Where(t => t.Month == from).ToListAsync(ct));
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
    }
}

internal sealed class ClosedTimesheets(HrmsDbContext db) : ITimesheets
{
    public async Task<IReadOnlyDictionary<Guid, TimeTotals>?> ClosedAsync(DateOnly any, CancellationToken ct)
    {
        var (from, to) = TimeModule.MonthOf(any);
        if (!await db.Set<TimeSettings>().AnyAsync(s => s.StartsOn <= to, ct))
            return null;
        if (!await db.Set<ClosedMonth>().AnyAsync(m => m.Month == from, ct))
            throw new DomainException("payroll.attendance_open", "Close the attendance of this month first.");
        return (await db.Set<Timesheet>().AsNoTracking().Where(t => t.Month == from).ToListAsync(ct))
            .ToDictionary(t => t.EmploymentId, t => new TimeTotals(t.Totals.UnpaidLeave, t.Totals.Absent, t.Totals.Late, t.Totals.CountedOvertime));
    }
}

internal sealed class EncashedLeave(HrmsDbContext db) : IPayrollSource
{
    public async Task<IReadOnlyList<PayrollItem>> ApprovedAsync(CancellationToken ct) =>
        await db.Set<LeaveEntry>().Where(e => e.Kind == LeaveEntryKind.Encashed).Select(e => new PayrollItem(PayrollItemKind.LeaveDays, e.Id, e.EmploymentId, -e.Days, null, null)).ToListAsync(ct);
}

internal sealed class LeftOverLeave(HrmsDbContext db) : IUnusedLeave
{
    public async Task<IReadOnlyList<UnusedLeave>> LeftAsync(Guid employmentId, DateOnly on, CancellationToken ct)
    {
        var days = await db.Set<LeaveEntry>().Where(e => e.EmploymentId == employmentId && e.Year == on.Year).GroupBy(e => e.LeaveTypeId)
            .Select(g => new { g.Key, Days = g.Sum(e => e.Days) }).ToDictionaryAsync(g => g.Key, g => g.Days, ct);
        return (await db.Set<LeaveType>().AsNoTracking().OrderBy(t => t.Code).ToListAsync(ct)).Where(t => t.IsLimited && t.Rules.IsPaid && days.GetValueOrDefault(t.Id) > 0)
            .Select(t => new UnusedLeave(t.Id, t.Rules.Name, t.Rules.NameBn, days[t.Id], t.Rules.EncashLimit > 0)).ToList();
    }
}

internal sealed class CompanyDaysOff(HrmsDbContext db) : IWorkDays
{
    public async Task<DaysOff> DaysOffAsync(DateOnly from, CancellationToken ct) =>
        new((await db.Set<TimeSettings>().AsNoTracking().SingleAsync(ct)).WeeklyOff.ToHashSet(), (await db.Set<Holiday>().Where(h => h.Date >= from).Select(h => h.Date).ToListAsync(ct)).ToHashSet());
}
