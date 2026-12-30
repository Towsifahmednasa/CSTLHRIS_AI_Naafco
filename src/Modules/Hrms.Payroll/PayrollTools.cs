using System.ComponentModel;
using Hrms.Contracts;
using Hrms.Platform;
using Microsoft.EntityFrameworkCore;

namespace Hrms.Payroll;

/// <summary>What the assistant may read about pay: everybody their own, and payroll the whole. It can change and release nothing. Bank details never leave.</summary>
internal sealed class PayrollTools(HrmsDbContext db, PayrollService service, LoanService loans, ICurrentUser user) : IAssistantTools
{
    private const string Which = "As yyyy-MM. Empty for the newest.";

    public IEnumerable<AssistantTool> Tools =>
    [
        new("get_my_payslip", "The payslip of the person asking: every line, how the tax was worked out, and the month before it to compare with. Only of paid months.", Mine),
        new("get_my_loans", "The loans and salary advances of the person asking, with what is still owed.", Loans),
        new("get_payroll", "Totals of one month's payroll by component, compared with the month before. Only for payroll and the head of HR.", Payroll),
        new("get_payroll_checks", "What should be looked at before a payroll is approved: errors, warnings, people left out and the largest changes of net salary. Only for payroll and the head of HR.", Checks),
    ];

    private async Task<object> Mine([Description(Which)] string? month = null, CancellationToken ct = default)
    {
        var me = user.EmploymentId ?? throw new DomainException("time.no_employee", "This account is not linked to an employee.");
        var until = Month(month) ?? DateOnly.MaxValue;
        var found = await (from r in db.Set<PayResult>().AsNoTracking() join run in db.Set<PayrollRun>() on r.RunId equals run.Id
                           where r.EmploymentId == me && run.State == RunState.Paid && r.Month <= until orderby r.Month descending select r).Take(2).ToListAsync(ct);
        if (found.Count == 0 || (month is { Length: > 0 } && found[0].Month != until))
            return "There is no paid payslip for this month.";
        var names = await NamesAsync(ct);
        return found.Select(r => new
        {
            r.Month, r.Gross, r.Deductions, r.Net, r.Figures.PaidDays, r.Figures.MonthDays, r.Figures.TaxWork,
            Lines = r.Lines.Select(l => new { Name = names[l.ComponentId].Name, Kind = names[l.ComponentId].Kind.ToString(), l.Amount, l.Quantity, l.ForMonth, l.Note }),
        });
    }

    private async Task<object> Loans(CancellationToken ct = default)
    {
        var me = user.EmploymentId ?? throw new DomainException("time.no_employee", "This account is not linked to an employee.");
        var rows = await db.Set<Loan>().AsNoTracking().Where(l => l.EmploymentId == me).OrderByDescending(l => l.Id).Take(20).ToListAsync(ct);
        var balances = await loans.BalancesAsync(rows.Select(l => l.Id).ToList(), ct);
        return rows.Select(l => new { State = l.State.ToString(), l.Amount, l.Interest, l.Installment, NextMonth = l.FirstMonth, StillOwed = balances.GetValueOrDefault(l.Id) });
    }

    private async Task<object> Payroll([Description(Which)] string? month = null, CancellationToken ct = default)
    {
        if (await RunAsync(month, ct) is not { } run)
            return "There is no payroll for this month.";
        var before = await service.BeforeAsync(run, ct);
        return new { run.Month, State = run.State.ToString(), run.Totals, MonthBefore = before?.Totals, Components = (await service.CompareAsync(run, before, ct)).Select(c => new { c.Name, Kind = c.Kind.ToString(), c.Amount, c.Before }) };
    }

    private async Task<object> Checks([Description(Which)] string? month = null, CancellationToken ct = default)
    {
        if (await RunAsync(month, ct) is not { } run)
            return "There is no payroll for this month.";
        var results = await db.Set<PayResult>().AsNoTracking().Where(r => r.RunId == run.Id).ToListAsync(ct);
        var before = await service.BeforeAsync(run, ct) is { } last ? await db.Set<PayResult>().AsNoTracking().Where(r => r.RunId == last.Id).ToDictionaryAsync(r => r.EmploymentId, r => r.Net, ct) : [];
        return new
        {
            run.Month, State = run.State.ToString(), run.HasAttendance, LeftOutWithoutSalary = run.LeftOut.Take(50).Select(l => new { l.EmployeeNo, l.Name }),
            Issues = results.Where(r => r.Issues.Count > 0).OrderByDescending(r => r.Issues.Any(i => i.IsError)).Take(60)
                .Select(r => new { r.Person.EmployeeNo, r.Person.Name, r.Net, Issues = r.Issues.Select(i => i.Code + (i.Detail is null ? "" : " " + i.Detail)) }),
            LargestChanges = results.Where(r => before.ContainsKey(r.EmploymentId)).Select(r => new { r.Person.EmployeeNo, r.Person.Name, r.Net, NetBefore = before[r.EmploymentId], Change = r.Net - before[r.EmploymentId] })
                .Where(r => r.Change != 0).OrderByDescending(r => Math.Abs(r.Change)).Take(15),
            NewInThisMonth = before.Count == 0 ? [] : results.Where(r => !before.ContainsKey(r.EmploymentId)).Take(50).Select(r => new { r.Person.EmployeeNo, r.Person.Name, r.Net }),
        };
    }

    private async Task<PayrollRun?> RunAsync(string? month, CancellationToken ct)
    {
        user.RequireRole(Roles.Payroll, Roles.HrHead);
        var of = Month(month);
        return await db.Set<PayrollRun>().AsNoTracking().Where(r => r.State != RunState.Reversed && (of == null || r.Month == of)).OrderByDescending(r => r.Month).FirstOrDefaultAsync(ct);
    }

    private async Task<Dictionary<Guid, (string Name, ComponentKind Kind)>> NamesAsync(CancellationToken ct) =>
        (await db.Set<PayComponent>().AsNoTracking().ToListAsync(ct)).ToDictionary(c => c.Id, c => (c.Rules.NameIn(user.Language == "bn"), c.Rules.Kind));

    private static DateOnly? Month(string? text) => string.IsNullOrWhiteSpace(text) ? null
        : DateOnly.TryParseExact(text + "-01", "yyyy-MM-dd", out var day) ? day : throw new ArgumentException("A month must be yyyy-MM.");
}
