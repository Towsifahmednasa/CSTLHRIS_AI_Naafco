using Hrms.Contracts;
using Hrms.Platform;
using Microsoft.EntityFrameworkCore;

namespace Hrms.Payroll;

internal sealed class CostFigures(HrmsDbContext db) : ICostFigures
{
    public async Task<IReadOnlyList<CostFigure>> CostsAsync(DateOnly @from, DateOnly to, CancellationToken ct) =>
        await (from r in db.Set<PayResult>()
               join run in db.Set<PayrollRun>() on r.RunId equals run.Id
               where (run.State == RunState.Approved || run.State == RunState.Paid) && r.Month >= @from && r.Month <= to
               select new CostFigure(r.EmploymentId, r.Month, r.Gross, r.EmployerCost)).ToListAsync(ct);
}
