using Hrms.Platform;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;

namespace Hrms.Payroll;

public sealed record MonthBody(DateOnly Month);
public sealed record PayBody(DateOnly PaidOn);
public sealed record ReasonBody(string? Reason);

internal static class RunEndpoints
{
    private const int PageSize = 50;

    public static void MapRuns(this RouteGroupBuilder payroll)
    {
        payroll.MapGet("/runs", async (HrmsDbContext db, ICurrentUser user, CancellationToken ct) =>
        {
            RequireViewer(user);
            return await db.Set<PayrollRun>().AsNoTracking().OrderByDescending(r => r.Month).ThenByDescending(r => r.Id).Take(120)
                .Select(r => new { r.Id, r.Month, r.State, r.Totals, r.PaidOn }).ToListAsync(ct);
        });

        // For the dashboard: how the months went, and where the newest one stands.
        payroll.MapGet("/overview", async (HrmsDbContext db, PayrollService service, ICurrentUser user, CancellationToken ct) =>
        {
            RequireViewer(user);
            var runs = await db.Set<PayrollRun>().AsNoTracking().Where(r => r.State != RunState.Reversed).OrderByDescending(r => r.Month).Take(12).ToListAsync(ct);
            if (runs.Count == 0)
                return Results.Ok(new { Months = Array.Empty<object>(), Last = (object?)null });
            var last = runs[0];
            var before = await service.BeforeAsync(last, ct);
            async Task<List<(string Department, decimal Cost, int People)>> Units(Guid id) => (await db.Set<PayResult>().AsNoTracking().Where(r => r.RunId == id).Select(r => new { r.Person, r.Gross, r.EmployerCost }).ToListAsync(ct))
                .GroupBy(r => r.Person.Department).Select(g => (g.Key, g.Sum(r => r.Gross + r.EmployerCost), g.Count())).ToList();
            var (now, then) = (await Units(last.Id), before is null ? [] : (await Units(before.Id)).ToDictionary(u => u.Department, u => u.Cost));
            var issues = (await db.Set<PayResult>().AsNoTracking().Where(r => r.RunId == last.Id).Select(r => r.Issues).ToListAsync(ct)).SelectMany(i => i);
            return Results.Ok(new
            {
                Months = runs.OrderBy(r => r.Month).Select(r => new { r.Id, r.Month, r.State, r.Totals }),
                Last = (object?)new
                {
                    last.Id, last.Month, last.State, last.Totals, last.PaidOn, last.HasAttendance, LeftOut = last.LeftOut.Count, Before = before is null ? null : new { before.Month, before.Totals },
                    Components = (await service.CompareAsync(last, before, ct)).Select(c => new { Name = user.Language == "bn" ? c.NameBn ?? c.Name : c.Name, c.Kind, c.Amount, c.Before }),
                    Departments = now.OrderByDescending(u => u.Cost).Select(u => new { u.Department, u.People, u.Cost, Before = then.TryGetValue(u.Department, out var old) ? (decimal?)old : null }),
                    Issues = issues.GroupBy(i => i.Code).OrderByDescending(g => g.First().IsError).ThenByDescending(g => g.Count()).Select(g => new { Code = g.Key, g.First().IsError, Count = g.Count() }),
                },
            });
        });

        payroll.MapPost("/runs", async (MonthBody body, PayrollService service, CancellationToken ct) =>
            Results.Json(new { Id = await service.StartAsync(body.Month, ct) }, statusCode: StatusCodes.Status201Created));

        payroll.MapGet("/runs/{id:guid}", async (Guid id, HrmsDbContext db, PayrollService service, ICurrentUser user, CancellationToken ct) =>
        {
            RequireViewer(user);
            var run = await LoadAsync(id, db, ct);
            var before = await service.BeforeAsync(run, ct);
            var bangla = user.Language == "bn";
            var open = await service.IsOpenAsync(run, ct);
            var issues = (await db.Set<PayResult>().AsNoTracking().Where(r => r.RunId == id).Select(r => r.Issues).ToListAsync(ct)).SelectMany(i => i);
            return new
            {
                run.Id, run.Month, run.State, run.Totals, LeftOut = run.LeftOut.Select(l => new { l.EmploymentId, l.EmployeeNo, l.Name }), run.HasAttendance, run.CalculatedAt, run.RequestId, run.ReversalId, run.PaidOn,
                Before = before is null ? null : new { before.Month, before.Totals },
                Components = (await service.CompareAsync(run, before, ct)).Select(c => new { Name = bangla ? c.NameBn ?? c.Name : c.Name, c.Kind, c.Amount, c.Before }),
                Issues = issues.GroupBy(i => i.Code).OrderBy(g => g.Key).Select(g => new { Code = g.Key, g.First().IsError, Count = g.Count() }), IsOpen = open,
            };
        });

        payroll.MapGet("/runs/{id:guid}/results", async (
            Guid id, HrmsDbContext db, PayrollService service, ICurrentUser user, CancellationToken ct, string? search = null, IssueCode? issue = null, int page = 1) =>
        {
            RequireViewer(user);
            var run = await LoadAsync(id, db, ct);
            var before = await service.BeforeAsync(run, ct);
            var rows = (await db.Set<PayResult>().AsNoTracking().Where(r => r.RunId == id)
                    .Select(r => new { r.Id, r.EmploymentId, r.Person, r.Gross, r.Deductions, r.Net, r.Issues }).ToListAsync(ct))
                .Where(r => (issue is null || r.Issues.Any(i => i.Code == issue)) && (string.IsNullOrWhiteSpace(search)
                    || r.Person.Name.Contains(search.Trim(), StringComparison.OrdinalIgnoreCase) || r.Person.EmployeeNo.Contains(search.Trim(), StringComparison.OrdinalIgnoreCase)))
                .OrderBy(r => r.Person.EmployeeNo).ToList();
            var some = rows.Skip((Math.Max(page, 1) - 1) * PageSize).Take(PageSize).ToList();
            var ids = some.Select(r => r.EmploymentId).ToList();
            var nets = before is null ? [] : await db.Set<PayResult>().Where(r => r.RunId == before.Id && ids.Contains(r.EmploymentId)).ToDictionaryAsync(r => r.EmploymentId, r => (decimal?)r.Net, ct);
            return new
            {
                Total = rows.Count, PageSize,
                Items = some.Select(r => new
                {
                    r.Id, r.EmploymentId, r.Person.EmployeeNo, r.Person.Name, r.Person.Department, r.Gross, r.Deductions, r.Net, NetBefore = nets.GetValueOrDefault(r.EmploymentId), r.Issues,
                }),
            };
        });

        payroll.MapPost("/runs/{id:guid}/calculate", async (Guid id, PayrollService service, CancellationToken ct) =>
        {
            await service.RecalculateAsync(id, ct);
            return new { Id = id };
        });
        payroll.MapPost("/runs/{id:guid}/submit", async (Guid id, PayrollService service, CancellationToken ct) => Results.Accepted(value: new { RequestId = await service.SubmitAsync(id, ct) }));
        payroll.MapPost("/runs/{id:guid}/pay", async (Guid id, PayBody body, PayrollService service, CancellationToken ct) =>
        {
            await service.PayAsync(id, body.PaidOn, ct);
            return new { Id = id };
        });
        payroll.MapPost("/runs/{id:guid}/reverse", async (Guid id, ReasonBody body, PayrollService service, CancellationToken ct) =>
            Results.Accepted(value: new { RequestId = await service.ReverseAsync(id, body.Reason, ct) }));
        payroll.MapDelete("/runs/{id:guid}", async (Guid id, PayrollService service, CancellationToken ct) =>
        {
            await service.DiscardAsync(id, ct);
            return new { Id = id };
        });

        // What the bank needs. Only from an approved payroll, so that nobody pays from a draft.
        payroll.MapGet("/runs/{id:guid}/bank", async (Guid id, HrmsDbContext db, PayrollService service, ICurrentUser user, BusinessCalendar calendar, CancellationToken ct, PayMethod method = PayMethod.Bank) =>
        {
            user.RequireRole(Roles.Payroll, Roles.HrHead);
            var run = await ApprovedAsync(id, db, ct);
            var settings = await service.SettingsAsync(ct);
            var results = (await ResultsAsync(id, db, ct)).Where(r => r.Person.Method == method && r.Net > 0);
            return BankFile.Write($"{method}-{run.Month:yyyy-MM}", method == PayMethod.Bank ? await service.BankFormatAsync(ct) : new(), results.SelectMany(r => BankFile.Of(r.Person, r.Net)), settings, $"Salary {run.Month:yyyy-MM}", run.PaidOn ?? calendar.Today);
        });

        payroll.MapGet("/runs/{id:guid}/register.xlsx", async (Guid id, HrmsDbContext db, ICurrentUser user, CancellationToken ct) =>
        {
            RequireViewer(user);
            var run = await LoadAsync(id, db, ct);
            var results = await ResultsAsync(id, db, ct);
            var used = results.SelectMany(r => r.Lines).Select(l => l.ComponentId).ToHashSet();
            var components = (await db.Set<PayComponent>().AsNoTracking().OrderBy(c => c.Code).ToListAsync(ct)).Where(c => used.Contains(c.Id)).OrderBy(c => c.Rules.Kind).ToList();
            return Excel.File($"payroll-{run.Month:yyyy-MM}", ["Employee no.", "Name", "Department", "Position", "Days paid", .. components.Select(c => c.Rules.Name), "Gross", "Deductions", "Net"],
                results.Select(r => (object?[])[r.Person.EmployeeNo, r.Person.Name, r.Person.Department, r.Person.Position, r.Figures.PaidDays,
                    .. components.Select(c => (object?)r.Lines.Where(l => l.ComponentId == c.Id).Sum(l => l.Amount)), r.Gross, r.Deductions, r.Net]));
        });

        payroll.MapGet("/runs/{id:guid}/tax.xlsx", async (Guid id, HrmsDbContext db, ICurrentUser user, CancellationToken ct) =>
        {
            user.RequireRole(Roles.Payroll, Roles.HrHead);
            var run = await ApprovedAsync(id, db, ct);
            return Excel.File($"tax-{run.Month:yyyy-MM}", ["Employee no.", "Name", "Tax no.", "Taxable this month", "Tax this month", "Expected income of the year", "Tax of the year", "Taken before"],
                (await ResultsAsync(id, db, ct)).Where(r => r.Figures.Tax != 0).Select(r => new object?[]
                    { r.Person.EmployeeNo, r.Person.Name, r.Person.TaxNo, r.Figures.Taxable, r.Figures.Tax, r.Figures.TaxWork?.Income, r.Figures.TaxWork?.YearTax, r.Figures.TaxWork?.Withheld }));
        });

        // The entry for the general ledger. Both sides are always equal.
        payroll.MapGet("/runs/{id:guid}/journal", async (Guid id, HrmsDbContext db, PayrollService service, ICurrentUser user, CancellationToken ct) =>
        {
            user.RequireRole(Roles.Payroll, Roles.HrHead);
            await ApprovedAsync(id, db, ct);
            return await JournalAsync(id, db, service, ct);
        });
        payroll.MapGet("/runs/{id:guid}/journal.xlsx", async (Guid id, HrmsDbContext db, PayrollService service, ICurrentUser user, CancellationToken ct) =>
        {
            user.RequireRole(Roles.Payroll, Roles.HrHead);
            var run = await ApprovedAsync(id, db, ct);
            return Excel.File($"journal-{run.Month:yyyy-MM}", ["Date", "Account", "Text", "Department", "Debit", "Credit"],
                (await JournalAsync(id, db, service, ct)).Select(j => new object?[] { run.Month.AddMonths(1).AddDays(-1).ToString("yyyy-MM-dd"), j.Account, j.Text, j.Department, j.Debit, j.Credit }));
        });

        // The own payslips, once they are paid.
        payroll.MapGet("/payslips", async (HrmsDbContext db, ICurrentUser user, CancellationToken ct) =>
        {
            var me = user.EmploymentId ?? throw new DomainException("time.no_employee", "This account is not linked to an employee.");
            return await (from r in db.Set<PayResult>() join run in db.Set<PayrollRun>() on r.RunId equals run.Id
                          where r.EmploymentId == me && run.State == RunState.Paid orderby r.Month descending
                          select new { r.Id, r.Month, r.Gross, r.Deductions, r.Net, run.PaidOn }).Take(120).ToListAsync(ct);
        });

        payroll.MapGet("/payslips/{id:guid}", async (Guid id, HrmsDbContext db, PayrollService service, TenantCatalog tenants, ICurrentUser user, CancellationToken ct) =>
        {
            var found = await (from x in db.Set<PayResult>().AsNoTracking() join r in db.Set<PayrollRun>().AsNoTracking() on x.RunId equals r.Id where x.Id == id select new { Result = x, Run = r }).SingleOrDefaultAsync(ct);
            var own = found is not null && user.EmploymentId == found.Result.EmploymentId && found.Run.State == RunState.Paid;
            if (found is null || (!own && !user.SeesSalaries()))
                throw new NotFoundException("Payslip");
            var (result, run) = (found.Result, found.Run);
            var bangla = user.Language == "bn";
            var components = await db.Set<PayComponent>().AsNoTracking().ToDictionaryAsync(c => c.Id, ct);
            return new
            {
                result.Id, result.Month, run.State, run.PaidOn, Company = tenants.Get(user.TenantId).Name, (await service.SettingsAsync(ct)).Currency, result.Person, result.EmploymentId, result.Figures,
                result.Gross, result.Deductions, result.Net, result.EmployerCost, Issues = own && !user.SeesSalaries() ? [] : result.Issues,
                Lines = result.Lines.Select(l => new { Name = components[l.ComponentId].Rules.NameIn(bangla), components[l.ComponentId].Rules.Kind, l.Source, l.Amount, l.Quantity, l.ForMonth, l.Note }),
            };
        });
    }

    public sealed record JournalLine(string? Account, string Text, string? Department, decimal? Debit, decimal? Credit);

    private static async Task<List<JournalLine>> JournalAsync(Guid runId, HrmsDbContext db, PayrollService service, CancellationToken ct)
    {
        var components = await db.Set<PayComponent>().AsNoTracking().ToDictionaryAsync(c => c.Id, ct);
        var results = await ResultsAsync(runId, db, ct);
        var journal = new List<JournalLine>();
        void Book(string? account, string text, string? department, decimal debit)
        {
            if (debit != 0)
                journal.Add(new(account, text, department, debit > 0 ? debit : null, debit < 0 ? -debit : null));
        }
        foreach (var g in results.SelectMany(r => r.Lines.Select(l => (r.Person.Department, l.ComponentId, l.Amount))).GroupBy(x => (x.ComponentId, x.Department)).OrderBy(g => components[g.Key.ComponentId].Code).ThenBy(g => g.Key.Department))
        {
            var (rules, sum) = (components[g.Key.ComponentId].Rules, g.Sum(x => x.Amount));
            Book(rules.Account, rules.Name, g.Key.Department, rules.Kind == ComponentKind.Deduction ? -sum : sum);
            if (rules.Kind == ComponentKind.EmployerCost)
                Book(rules.CreditAccount, rules.Name, null, -sum);
        }
        Book((await service.SettingsAsync(ct)).NetAccount, "Net salaries", null, -results.Sum(r => r.Net));
        return journal;
    }

    private static async Task<List<PayResult>> ResultsAsync(Guid runId, HrmsDbContext db, CancellationToken ct) =>
        [.. (await db.Set<PayResult>().AsNoTracking().Where(r => r.RunId == runId).ToListAsync(ct)).OrderBy(r => r.Person.EmployeeNo)];

    private static async Task<PayrollRun> LoadAsync(Guid id, HrmsDbContext db, CancellationToken ct) =>
        await db.Set<PayrollRun>().AsNoTracking().SingleOrDefaultAsync(r => r.Id == id, ct) ?? throw new NotFoundException("Payroll");

    private static async Task<PayrollRun> ApprovedAsync(Guid id, HrmsDbContext db, CancellationToken ct) => await LoadAsync(id, db, ct) is { State: RunState.Approved or RunState.Paid } run ? run
        : throw new DomainException("payroll.not_approved", "This is possible once the payroll is approved.");

    private static void RequireViewer(ICurrentUser user) => user.RequireRole(Roles.Payroll, Roles.HrHead);
}
