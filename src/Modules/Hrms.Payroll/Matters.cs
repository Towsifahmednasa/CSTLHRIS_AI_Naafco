using Hrms.Contracts;
using Hrms.Platform;
using Microsoft.EntityFrameworkCore;

namespace Hrms.Payroll;

/// <summary>The salaries of last month, until they are paid.</summary>
internal sealed class DuePayroll(HrmsDbContext db, ICurrentUser user, BusinessCalendar calendar) : IOpenMatters
{
    /// <summary>The labour law gives seven working days after the month. The 7th leaves room for the bank.</summary>
    private const int PayDay = 7;

    public async Task<IReadOnlyList<Matter>> MattersAsync(DateOnly until, CancellationToken ct)
    {
        if (!user.SeesSalaries())
            return [];
        var month = new DateOnly(calendar.Today.Year, calendar.Today.Month, 1).AddMonths(-1);
        var due = month.AddMonths(1).AddDays(PayDay - 1);
        // A company that has never run a payroll here pays its salaries somewhere else.
        if (due > until || !await db.Set<PayrollRun>().AnyAsync(r => r.Month < month && r.State == RunState.Paid, ct) || await db.Set<PayrollRun>().AnyAsync(r => r.Month == month && r.State == RunState.Paid, ct))
            return [];
        var run = await db.Set<PayrollRun>().Where(r => r.Month == month && r.State != RunState.Reversed).Select(r => (Guid?)r.Id).FirstOrDefaultAsync(ct);
        return [new("Payroll", $"{month:yyyy-MM}", null, null, due, run is null ? "/payroll" : $"/payroll/{run}")];
    }
}
