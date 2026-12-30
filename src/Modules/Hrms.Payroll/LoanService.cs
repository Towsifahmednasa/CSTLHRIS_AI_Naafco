using System.Globalization;
using System.Text.Json;
using Hrms.Contracts;
using Hrms.Platform;
using Microsoft.EntityFrameworkCore;

namespace Hrms.Payroll;

public sealed record LoanBody(Guid? EmploymentId, Guid ProductId, decimal Amount, int Installments, DateOnly FirstMonth, string? Reason, Guid? GuarantorId = null);

/// <summary>What the approver sees and approves.</summary>
/// <param name="OtherLoans">What the employee still owes on other loans.</param>
public sealed record LoanPayload(
    Guid ProductId, string Product, string? ProductBn, decimal Amount, decimal Interest, int Installments, decimal Installment, DateOnly FirstMonth, string Reason, decimal OtherLoans, string? Guarantor = null, Guid? GuarantorId = null);

public sealed record LoanPreview(decimal Interest, decimal Installment, decimal LastInstallment, DateOnly LastMonth, decimal OtherLoans);

public sealed class LoanService(HrmsDbContext db, ICurrentUser user, BusinessCalendar calendar, IEmployeeDirectory employees, IWorkflowService workflow, INotifications notifications) : IApprovedChangeHandler, IClearance
{
    public const string RequestType = "loan.request";

    public bool Handles(string transactionType) => transactionType == RequestType;
    public IReadOnlyList<WorkflowFact> Facts(string transactionType) => [new("amount", true), new("installments", true), new("loanType", false)];

    public async Task<LoanPreview> PreviewAsync(LoanBody body, Guid except, CancellationToken ct) => (await CheckAsync(await SubjectAsync(body.EmploymentId, ct), body, except, ct)).Preview;

    public async Task<(Guid Id, Guid RequestId)> ApplyAsync(LoanBody body, CancellationToken ct)
    {
        var employee = await SubjectAsync(body.EmploymentId, ct);
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        var loan = new Loan(employee.Id);
        var submission = await PrepareAsync(loan, body, employee, ct);
        db.Add(loan);
        loan.RequestId = await workflow.SubmitAsync(submission, ct);
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return (loan.Id, loan.RequestId);
    }

    public async Task ResubmitAsync(Guid id, LoanBody body, CancellationToken ct)
    {
        var loan = await db.Set<Loan>().SingleOrDefaultAsync(l => l.Id == id, ct) ?? throw new NotFoundException("Loan");
        var employee = await SubjectAsync(loan.EmploymentId, ct);
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await workflow.ResubmitAsync(loan.RequestId, await PrepareAsync(loan, body, employee, ct), ct);
        await transaction.CommitAsync(ct);
    }

    public async Task ApplyAsync(WorkflowRequestInfo request, CancellationToken ct) =>
        (await db.Set<Loan>().SingleAsync(l => l.Id == request.SubjectId, ct)).State = LoanState.Approved;

    public async Task WithdrawnAsync(WorkflowRequestInfo request, CancellationToken ct) =>
        (await db.Set<Loan>().SingleAsync(l => l.Id == request.SubjectId, ct)).State = LoanState.Cancelled;

    /// <summary>The money was handed over. From now on the salary pays it back.</summary>
    public Task PayOutAsync(Guid id, DateOnly on, CancellationToken ct) => ChangeAsync(id, LoanState.Approved, async loan =>
    {
        if (on > calendar.Today)
            throw new DomainException("loan.date", "The day cannot be in the future.");
        loan.State = LoanState.Running;
        db.Add(new LoanEntry(loan.Id, LoanEntryKind.PaidOut, loan.Amount, on, user.DisplayName));
        if (loan.Interest > 0)
            db.Add(new LoanEntry(loan.Id, LoanEntryKind.Interest, loan.Interest, on, user.DisplayName));
        var name = await db.Set<LoanProduct>().Where(p => p.Id == loan.ProductId).Select(p => p.Rules.Name).SingleAsync(ct);
        await notifications.SendAsync(new("LoanPaidOut", "", name, "/loans"), [loan.EmploymentId], ct);
    }, ct);

    public Task CancelAsync(Guid id, CancellationToken ct) => ChangeAsync(id, LoanState.Approved, loan =>
    {
        loan.State = LoanState.Cancelled;
        return Task.CompletedTask;
    }, ct);

    public Task RepayAsync(Guid id, decimal amount, DateOnly on, string? note, CancellationToken ct) => ChangeAsync(id, LoanState.Running, async loan =>
    {
        var (balance, back) = await EarlyAsync(loan, on, ct);
        if (amount <= 0 || amount != Money.Round(amount) || amount > balance - back || on > calendar.Today)
            throw new DomainException("loan.repayment", $"Enter an amount up to {balance - back:0.00}, and a day that is not in the future.");
        db.Add(new LoanEntry(loan.Id, LoanEntryKind.Repaid, -amount, on, user.DisplayName, note: PayrollModule.Optional(note)));
        if (amount < balance - back)
            return;
        if (back > 0)
            db.Add(new LoanEntry(loan.Id, LoanEntryKind.InterestBack, -back, on, user.DisplayName));
        loan.State = LoanState.Closed;
    }, ct);

    /// <summary>What is owed, and how much of it falls away if everything is paid back on this day: the interest of the whole months that are left of the agreed ones.</summary>
    public async Task<(decimal Balance, decimal InterestBack)> EarlyAsync(Loan loan, DateOnly on, CancellationToken ct)
    {
        var entries = await db.Set<LoanEntry>().AsNoTracking().Where(e => e.LoanId == loan.Id).Select(e => new { e.Kind, e.Amount, e.On }).ToListAsync(ct);
        var balance = entries.Sum(e => e.Amount);
        if (loan.Interest == 0 || balance <= 0 || !await db.Set<LoanProduct>().Where(p => p.Id == loan.ProductId).Select(p => p.Rules.InterestBack).SingleAsync(ct))
            return (balance, 0);
        var months = 0; // a month that has begun counts
        for (var start = entries.First(e => e.Kind == LoanEntryKind.PaidOut).On; months < loan.Installments && start.AddMonths(months) < on; months++) { }
        return (balance, Math.Min(balance, Money.Round(loan.Interest * (loan.Installments - months) / loan.Installments)));
    }

    public Task ReplanAsync(Guid id, decimal installment, DateOnly nextMonth, CancellationToken ct) => ChangeAsync(id, LoanState.Running, async loan =>
    {
        var month = PayrollModule.MonthOf(nextMonth);
        if (installment <= 0 || installment != Money.Round(installment) || installment > await BalanceAsync(loan.Id, ct) || month < PayrollModule.MonthOf(calendar.Today).AddMonths(-1))
            throw new DomainException("loan.plan", "Enter an installment that is not more than the balance, and a month that is not over.");
        loan.Replan(installment, month);
    }, ct);

    /// <summary>Loans that are not paid back. Who may not see salaries learns that there is something, not which.</summary>
    public async Task<IReadOnlyList<OpenPoint>> OpenAsync(Guid employmentId, CancellationToken ct)
    {
        var sees = user.SeesSalaries() || user.EmploymentId == employmentId;
        return (await (from l in db.Set<Loan>() join p in db.Set<LoanProduct>() on l.ProductId equals p.Id where l.EmploymentId == employmentId && l.State == LoanState.Running select p.Rules).ToListAsync(ct))
            .Select(r => new OpenPoint("loan", sees ? user.Language == "bn" ? r.NameBn ?? r.Name : r.Name : "", "/loans")).ToList();
    }

    public Task<decimal> BalanceAsync(Guid loanId, CancellationToken ct) => db.Set<LoanEntry>().Where(e => e.LoanId == loanId).SumAsync(e => e.Amount, ct);

    /// <summary>What the salaries of this month have to pay back, by employee, the oldest loan first.</summary>
    public async Task<ILookup<Guid, LoanDue>> DueAsync(DateOnly month, IReadOnlyCollection<EmployeeInfo> people, CancellationToken ct)
    {
        var end = month.AddMonths(1).AddDays(-1);
        var leaving = people.Where(p => p.LastDay <= end).Select(p => p.Id).ToHashSet();
        var running = await db.Set<Loan>().AsNoTracking().Where(l => l.State == LoanState.Running).OrderBy(l => l.Id).ToListAsync(ct);
        var balances = await BalancesAsync(running.Select(l => l.Id).ToList(), ct);
        return running.Where(l => balances.GetValueOrDefault(l.Id) > 0 && (l.FirstMonth <= month || leaving.Contains(l.EmploymentId)))
            .ToLookup(l => l.EmploymentId, l => new LoanDue(l.Id, leaving.Contains(l.EmploymentId) ? balances[l.Id] : Math.Min(l.Installment, balances[l.Id]), balances[l.Id]));
    }

    public async Task<Dictionary<Guid, decimal>> BalancesAsync(IReadOnlyCollection<Guid> loanIds, CancellationToken ct) =>
        await db.Set<LoanEntry>().Where(e => loanIds.Contains(e.LoanId)).GroupBy(e => e.LoanId).Select(g => new { g.Key, Sum = g.Sum(e => e.Amount) }).ToDictionaryAsync(g => g.Key, g => g.Sum, ct);

    /// <summary>Books what an approved run has taken. The caller holds the transaction and saves.</summary>
    internal async Task BookAsync(PayrollRun run, IEnumerable<PayLine> lines, CancellationToken ct)
    {
        var taken = lines.Where(l => l.Source == LineSource.Loan).ToDictionary(l => l.SourceId!.Value, l => l.Amount);
        await HoldAsync(ct);
        var loans = await db.Set<Loan>().Where(l => l.State == LoanState.Running).ToListAsync(ct);
        var balances = await BalancesAsync(taken.Keys, ct);
        foreach (var (id, amount) in taken)
        {
            if (loans.SingleOrDefault(l => l.Id == id) is not { } loan || balances.GetValueOrDefault(id) < amount)
                throw new DomainException("payroll.stale", "A loan changed after the salaries were worked out. Send the payroll back, so that it is worked out again.");
            db.Add(new LoanEntry(id, LoanEntryKind.FromSalary, -amount, run.Month.AddMonths(1).AddDays(-1), user.DisplayName, run.Id));
            if (balances[id] == amount)
                loan.State = LoanState.Closed;
        }
    }

    /// <summary>What a final settlement keeps back. The caller holds the transaction and saves.</summary>
    internal async Task SettleAsync(IReadOnlyDictionary<Guid, decimal> taken, CancellationToken ct)
    {
        await HoldAsync(ct);
        var balances = await BalancesAsync([.. taken.Keys], ct);
        foreach (var loan in await db.Set<Loan>().Where(l => taken.Keys.Contains(l.Id)).ToListAsync(ct))
        {
            var amount = taken[loan.Id];
            if (loan.State != LoanState.Running || balances.GetValueOrDefault(loan.Id) < amount)
                throw new DomainException("settlement.stale", "Something changed after this was worked out. Send it back, so that it is worked out again.");
            db.Add(new LoanEntry(loan.Id, LoanEntryKind.Repaid, -amount, calendar.Today, user.DisplayName));
            if (balances[loan.Id] == amount)
                loan.State = LoanState.Closed;
        }
    }

    internal async Task UnbookAsync(PayrollRun run, CancellationToken ct)
    {
        await HoldAsync(ct);
        foreach (var entry in await db.Set<LoanEntry>().Where(e => e.RunId == run.Id && e.Kind == LoanEntryKind.FromSalary).ToListAsync(ct))
        {
            db.Add(new LoanEntry(entry.LoanId, LoanEntryKind.SalaryReversed, -entry.Amount, calendar.Today, user.DisplayName, run.Id));
            (await db.Set<Loan>().SingleAsync(l => l.Id == entry.LoanId, ct)).State = LoanState.Running;
        }
    }

    private Task HoldAsync(CancellationToken ct) => db.HoldAsync("loans", ct);

    private async Task ChangeAsync(Guid id, LoanState expected, Func<Loan, Task> change, CancellationToken ct)
    {
        user.RequireRole(Roles.Payroll);
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await HoldAsync(ct);
        var loan = await db.Set<Loan>().SingleOrDefaultAsync(l => l.Id == id, ct) ?? throw new NotFoundException("Loan");
        if (loan.EmploymentId == user.EmploymentId)
            throw new ForbiddenException("Somebody else has to do this for your own loan.");
        if (loan.State != expected)
            throw new ConflictException("The loan is not in a state in which this is possible.");
        await change(loan);
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
    }

    private async Task<EmployeeInfo> SubjectAsync(Guid? employmentId, CancellationToken ct)
    {
        var id = employmentId ?? user.EmploymentId ?? throw new DomainException("time.no_employee", "This account is not linked to an employee.");
        if (id != user.EmploymentId && !user.IsInRole(Roles.Payroll))
            throw new NotFoundException("Employee");
        return await employees.GetVisibleAsync(id, calendar.Today, ct);
    }

    private async Task<WorkflowSubmission> PrepareAsync(Loan loan, LoanBody body, EmployeeInfo employee, CancellationToken ct)
    {
        await db.HoldAsync($"loan:{employee.Id}", ct);
        var (product, preview, first) = await CheckAsync(employee, body, loan.Id, ct);
        if (body.Reason?.Trim() is not { Length: > 0 and <= 1000 } reason)
            throw new DomainException("loan.reason", "Say what the loan is for, in up to 1000 characters.");
        var guarantor = body.GuarantorId is { } other
            ? other == employee.Id ? throw new DomainException("loan.guarantor", "Choose somebody else to answer for the loan.")
                : (await employees.NamesAsync([other], ct)).GetValueOrDefault(other) ?? throw new NotFoundException("Employee") : null;
        loan.GuarantorId = body.GuarantorId;
        loan.Set(product.Id, body.Amount, preview.Interest, body.Installments, preview.Installment, first, reason);
        var payload = new LoanPayload(product.Id, product.Rules.Name, product.Rules.NameBn, body.Amount, preview.Interest, body.Installments, preview.Installment, first, reason, preview.OtherLoans, guarantor, body.GuarantorId);
        return new(RequestType, employee.FullName, loan.Id, employee.Id, JsonSerializer.Serialize(payload, JsonSerializerOptions.Web), employee.ManagerId, null, DepartmentId: employee.DepartmentId,
            Facts: new Dictionary<string, string>
            {
                ["amount"] = body.Amount.ToString(CultureInfo.InvariantCulture), ["installments"] = body.Installments.ToString(CultureInfo.InvariantCulture), ["loanType"] = product.Code,
            });
    }

    private async Task<(LoanProduct Product, LoanPreview Preview, DateOnly First)> CheckAsync(EmployeeInfo employee, LoanBody body, Guid except, CancellationToken ct)
    {
        var product = await db.Set<LoanProduct>().AsNoTracking().SingleOrDefaultAsync(p => p.Id == body.ProductId, ct) ?? throw new NotFoundException("Loan type");
        var (rules, first, thisMonth) = (product.Rules, PayrollModule.MonthOf(body.FirstMonth), PayrollModule.MonthOf(calendar.Today));
        if (!rules.IsActive || body.Amount <= 0 || body.Amount != Money.Round(body.Amount) || body.Installments < 1 || first < thisMonth || first > thisMonth.AddMonths(12))
            throw new DomainException("loan.input", "Check the amount, the number of installments and the first month.");
        if (body.Installments > rules.MaxInstallments)
            throw new DomainException("loan.installments", $"It must be paid back in at most {rules.MaxInstallments} months.");
        if (employee.HireDate.AddMonths(rules.MinServiceMonths) > calendar.Today)
            throw new DomainException("loan.service", $"This is possible after {rules.MinServiceMonths} months of service.");

        var others = await db.Set<Loan>().AsNoTracking().Where(l => l.EmploymentId == employee.Id && l.Id != except && l.State != LoanState.Closed && l.State != LoanState.Cancelled).ToListAsync(ct);
        var statuses = await workflow.StatusesAsync(others.Where(l => l.State == LoanState.Requested).Select(l => l.RequestId).ToList(), ct);
        others.RemoveAll(l => l.State == LoanState.Requested && statuses.GetValueOrDefault(l.RequestId) == RequestStatus.Rejected);
        if (rules.OneAtATime && others.Any(l => l.ProductId == product.Id))
            throw new DomainException("loan.running", "There is already one of this kind that is not paid back.");

        var interest = Money.Round(body.Amount * rules.InterestPercent / 100 * body.Installments / 12);
        var installment = Math.Ceiling((body.Amount + interest) / body.Installments);
        var today = calendar.Today;
        var gross = (await db.Set<Salary>().AsNoTracking().Where(s => s.EmploymentId == employee.Id && s.From <= today).OrderByDescending(s => s.From).FirstOrDefaultAsync(ct))?.Gross;
        if (gross is null && rules.MaxTimesGross > 0)
            throw new DomainException("loan.no_salary", "No salary is recorded for this employee, so the limit is not known.");
        var limit = Math.Min(rules.MaxAmount ?? decimal.MaxValue, rules.MaxTimesGross > 0 ? gross!.Value * rules.MaxTimesGross : decimal.MaxValue);
        if (body.Amount > limit)
            throw new DomainException("loan.too_much", $"At most {limit:0.00} is possible.");
        var share = (await db.Set<PaySettings>().AsNoTracking().SingleAsync(ct)).Data.MaxDeductionPercent;
        if (installment + others.Sum(l => l.Installment) > gross * share / 100)
            throw new DomainException("loan.too_heavy", $"All installments together may take at most {share:0.##}% of the salary. Choose more months or a smaller amount.");

        var balances = await BalancesAsync(others.Select(l => l.Id).ToList(), ct);
        // Whole installments, and what is left in the last month.
        var months = (int)Math.Ceiling((body.Amount + interest) / installment);
        return (product, new(interest, installment, body.Amount + interest - installment * (months - 1), first.AddMonths(months - 1), balances.Values.Sum()), first);
    }
}
