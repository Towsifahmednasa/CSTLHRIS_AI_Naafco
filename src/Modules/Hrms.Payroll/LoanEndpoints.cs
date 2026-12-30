using Hrms.Contracts;
using Hrms.Platform;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;

namespace Hrms.Payroll;

public sealed record NewLoanProduct(string Code, LoanRules Rules);
public sealed record DayBody(DateOnly On);
public sealed record RepaymentBody(decimal Amount, DateOnly On, string? Note);
public sealed record PlanBody(decimal Installment, DateOnly NextMonth);

internal static class LoanEndpoints
{
    public static void MapLoans(this RouteGroupBuilder loans)
    {
        loans.MapGet("/products", async (HrmsDbContext db, ICurrentUser user, CancellationToken ct) =>
            (await db.Set<LoanProduct>().AsNoTracking().OrderBy(p => p.Code).ToListAsync(ct)).Where(p => p.Rules.IsActive || user.IsInRole(Roles.Payroll))
                .Select(p => new { p.Id, p.Code, Name = NameOf(p, user), p.Rules }));
        loans.MapPost("/products", (NewLoanProduct body, HrmsDbContext db, ICurrentUser user, CancellationToken ct) =>
            PayrollModule.AddAsync(new LoanProduct(PayrollModule.Text(body.Code), Clean(body.Rules)), db, user, ct));
        loans.MapPut("/products/{id:guid}", (Guid id, LoanRules body, HrmsDbContext db, ICurrentUser user, CancellationToken ct) =>
            PayrollModule.ChangeAsync<LoanProduct>(id, p => p.Set(Clean(body)), db, user, ct));

        // The own loans, or everybody's for payroll.
        loans.MapGet("/", async (HrmsDbContext db, LoanService service, IWorkflowService workflow, IEmployeeDirectory employees, ICurrentUser user, CancellationToken ct, bool all = false) =>
        {
            if (all)
                user.RequireRole(Roles.Payroll, Roles.HrHead);
            var me = user.EmploymentId;
            var rows = await db.Set<Loan>().AsNoTracking().Where(l => all || l.EmploymentId == me).OrderByDescending(l => l.Id).Take(2000).ToListAsync(ct);
            return await ViewAsync(rows, db, service, workflow, employees, user, ct);
        });

        loans.MapGet("/{id:guid}", async (Guid id, HrmsDbContext db, LoanService service, IWorkflowService workflow, IEmployeeDirectory employees, ICurrentUser user, CancellationToken ct) =>
        {
            var loan = await db.Set<Loan>().AsNoTracking().SingleOrDefaultAsync(l => l.Id == id, ct);
            if (loan is null || (loan.EmploymentId != user.EmploymentId && !user.SeesSalaries()))
                throw new NotFoundException("Loan");
            var entries = await db.Set<LoanEntry>().AsNoTracking().Where(e => e.LoanId == id).OrderBy(e => e.Id).ToListAsync(ct);
            // What is still to come, if nothing changes.
            var plan = new List<object>();
            var balance = loan.State is LoanState.Running ? entries.Sum(e => e.Amount) : loan.State is LoanState.Requested or LoanState.Approved ? loan.Amount + loan.Interest : 0;
            var last = await db.Set<PayrollRun>().Where(r => r.State == RunState.Approved || r.State == RunState.Paid).MaxAsync(r => (DateOnly?)r.Month, ct);
            for (var month = last >= loan.FirstMonth ? last.Value.AddMonths(1) : loan.FirstMonth; balance > 0 && plan.Count < 240; month = month.AddMonths(1))
            {
                var part = Math.Min(balance, loan.Installment);
                plan.Add(new { Month = month, Amount = part, Balance = balance -= part });
            }
            return new { Loan = (await ViewAsync([loan], db, service, workflow, employees, user, ct)).Single(), loan.Reason,
                Guarantor = loan.GuarantorId is { } other ? (await employees.NamesAsync([other], ct)).GetValueOrDefault(other) : null, Entries = entries.Select(e => new { e.Id, e.Kind, e.Amount, e.On, e.ByName, e.Note }), Plan = plan };
        });

        loans.MapPost("/check", (LoanBody body, LoanService service, CancellationToken ct, Guid? except = null) => service.PreviewAsync(body, except ?? default, ct));
        loans.MapPost("/", async (LoanBody body, LoanService service, CancellationToken ct) =>
        {
            var (id, requestId) = await service.ApplyAsync(body, ct);
            return Results.Accepted(value: new { Id = id, RequestId = requestId });
        });
        loans.MapPut("/{id:guid}", (Guid id, LoanBody body, LoanService service, CancellationToken ct) => Done(id, service.ResubmitAsync(id, body, ct)));
        loans.MapPost("/{id:guid}/pay-out", (Guid id, DayBody body, LoanService service, CancellationToken ct) => Done(id, service.PayOutAsync(id, body.On, ct)));
        loans.MapPost("/{id:guid}/cancel", (Guid id, LoanService service, CancellationToken ct) => Done(id, service.CancelAsync(id, ct)));
        loans.MapPost("/{id:guid}/repayments", (Guid id, RepaymentBody body, LoanService service, CancellationToken ct) => Done(id, service.RepayAsync(id, body.Amount, body.On, body.Note, ct)));
        // What it would take to be free of it on a day.
        loans.MapGet("/{id:guid}/early", async (Guid id, DateOnly on, HrmsDbContext db, LoanService service, ICurrentUser user, CancellationToken ct) =>
        {
            var loan = await db.Set<Loan>().AsNoTracking().SingleOrDefaultAsync(l => l.Id == id, ct);
            if (loan is null || (loan.EmploymentId != user.EmploymentId && !user.SeesSalaries()))
                throw new NotFoundException("Loan");
            var (balance, back) = loan.State == LoanState.Running ? await service.EarlyAsync(loan, on, ct) : (0, 0);
            return new { Balance = balance, InterestBack = back, Amount = balance - back };
        });
        loans.MapPut("/{id:guid}/plan", (Guid id, PlanBody body, LoanService service, CancellationToken ct) => Done(id, service.ReplanAsync(id, body.Installment, body.NextMonth, ct)));

        loans.MapGet("/balances.xlsx", async (HrmsDbContext db, LoanService service, IWorkflowService workflow, IEmployeeDirectory employees, ICurrentUser user, CancellationToken ct) =>
        {
            user.RequireRole(Roles.Payroll, Roles.HrHead);
            var rows = await db.Set<Loan>().AsNoTracking().Where(l => l.State == LoanState.Running).OrderBy(l => l.Id).ToListAsync(ct);
            return Excel.File("loans", ["Name", "Loan", "Amount", "Interest", "Installment", "Next month", "Balance"],
                (await ViewAsync(rows, db, service, workflow, employees, user, ct)).Select(l => new object?[] { l.Employee, l.Product, l.Amount, l.Interest, l.Installment, l.FirstMonth.ToString("yyyy-MM"), l.Balance }));
        });
    }

    public sealed record LoanView(
        Guid Id, Guid EmploymentId, string? Employee, Guid ProductId, string Product, decimal Amount, decimal Interest, int Installments, decimal Installment, DateOnly FirstMonth, decimal Balance, Guid RequestId, string Status);

    private static async Task<IReadOnlyList<LoanView>> ViewAsync(
        List<Loan> rows, HrmsDbContext db, LoanService service, IWorkflowService workflow, IEmployeeDirectory employees, ICurrentUser user, CancellationToken ct)
    {
        var products = await db.Set<LoanProduct>().AsNoTracking().ToDictionaryAsync(p => p.Id, ct);
        var balances = await service.BalancesAsync(rows.Select(l => l.Id).ToList(), ct);
        var names = await employees.NamesAsync(rows.Select(l => l.EmploymentId).Distinct().ToList(), ct);
        var statuses = await workflow.StatusesAsync(rows.Where(l => l.State == LoanState.Requested).Select(l => l.RequestId).ToList(), ct);
        return rows.Select(l => new LoanView(l.Id, l.EmploymentId, names.GetValueOrDefault(l.EmploymentId), l.ProductId, NameOf(products[l.ProductId], user), l.Amount, l.Interest, l.Installments, l.Installment, l.FirstMonth,
            balances.GetValueOrDefault(l.Id), l.RequestId, l.State == LoanState.Requested ? statuses[l.RequestId].ToString() : l.State.ToString())).ToList();
    }

    private static async Task<object> Done(Guid id, Task work)
    {
        await work;
        return new { Id = id };
    }

    private static string NameOf(LoanProduct p, ICurrentUser user) => user.Language == "bn" ? p.Rules.NameBn ?? p.Rules.Name : p.Rules.Name;

    private static LoanRules Clean(LoanRules r) => r with { Name = PayrollModule.Text(r.Name), NameBn = PayrollModule.Optional(r.NameBn) };
}
