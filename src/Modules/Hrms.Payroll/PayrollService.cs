using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using Hrms.Contracts;
using Hrms.Platform;
using Microsoft.EntityFrameworkCore;

namespace Hrms.Payroll;

/// <summary>What the approvers of a payroll see. The fingerprint ties their yes to exactly these results.</summary>
public sealed record RunPayload(
    DateOnly Month, int People, decimal Gross, decimal Deductions, decimal Net, decimal EmployerCost, string Currency, int? PeopleBefore, decimal? NetBefore, List<RunComponent> Components,
    Dictionary<string, int> Issues, int LeftOut, string Hash);
public sealed record RunComponent(string Name, string? NameBn, ComponentKind Kind, decimal Amount, decimal? Before);
public sealed record ReversalPayload(DateOnly Month, int People, decimal Net, string Currency, string Reason);

/// <summary>From a draft to paid salaries. One person works a month out, others approve it, and then nothing in it can change.</summary>
public sealed class PayrollService(
    HrmsDbContext db, ICurrentUser user, BusinessCalendar calendar, IEmployeeDirectory employees, IWorkflowService workflow, INotifications notifications, ITimesheets timesheets,
    IEnumerable<IPayrollSource> sources, LoanService loans, BenefitService benefits, FundService fund, IEvents events) : IApprovedChangeHandler, ITimesheetUse, IPaidItems
{
    public const string RunType = "payroll.run";
    public const string ReversalType = "payroll.reversal";

    public bool Handles(string transactionType) => transactionType is RunType or ReversalType;
    public bool ShowsSalaries(string transactionType) => true;
    public IReadOnlyList<WorkflowFact> Facts(string transactionType) => [new("net", true), new("people", true)];

    public async Task<Guid> StartAsync(DateOnly any, CancellationToken ct)
    {
        user.RequireRole(Roles.Payroll);
        var month = PayrollModule.MonthOf(any);
        if (month > PayrollModule.MonthOf(calendar.Today))
            throw new DomainException("payroll.future", "This month has not begun yet.");
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await HoldAsync(ct);
        if (await db.Set<PayrollRun>().Where(r => r.State != RunState.Reversed).OrderByDescending(r => r.Month).FirstOrDefaultAsync(ct) is { } last)
        {
            if (last.Month == month)
                throw new ConflictException("There is a payroll for this month already.");
            if (last.Month > month)
                throw new DomainException("payroll.order", "A later month was worked out already. Settle it with an entry in the next month.");
            if (last.State is RunState.Draft or RunState.Submitted)
                throw new DomainException("payroll.unfinished", "Finish the payroll before this one first.");
        }
        var run = new PayrollRun(month);
        db.Add(run);
        await CalculateAsync(run, ct);
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return run.Id;
    }

    public Task RecalculateAsync(Guid id, CancellationToken ct) => ChangeAsync(id, async run =>
    {
        await RequireOpenAsync(run, ct);
        run.State = RunState.Draft;
        await CalculateAsync(run, ct);
    }, ct);

    public Task DiscardAsync(Guid id, CancellationToken ct) => ChangeAsync(id, async run =>
    {
        await RequireOpenAsync(run, ct);
        if (run.RequestId is { } request && (await workflow.StatusesAsync([request], ct))[request] == RequestStatus.Returned)
            throw new DomainException("payroll.returned", "Withdraw the returned request first.");
        db.RemoveRange(await db.Set<PayResult>().Where(r => r.RunId == run.Id).ToListAsync(ct));
        db.Remove(run);
    }, ct);

    /// <summary>Works everything out once more, so that what is approved is never older than the entries behind it.</summary>
    public async Task<Guid> SubmitAsync(Guid id, CancellationToken ct)
    {
        Guid request = default;
        await ChangeAsync(id, async run =>
        {
            await RequireOpenAsync(run, ct);
            await CalculateAsync(run, ct);
            if (run.Totals.People == 0)
                throw new DomainException("payroll.empty", "Nobody has a salary in this month.");
            if (run.Totals.Errors > 0)
                throw new DomainException("payroll.errors", "Solve the errors first.");
            if (await db.Set<ExtraPayment>().AnyAsync(e => e.Month == run.Month && e.State == ExtraState.Submitted, ct))
                throw new DomainException("payroll.extra_open", "A payment outside of the salary still waits for approval in this month. Finish or withdraw it first.");
            var payload = await PayloadAsync(run, ct);
            var submission = new WorkflowSubmission(RunType, run.Month.ToString("yyyy-MM"), run.Id, null, JsonSerializer.Serialize(payload, JsonSerializerOptions.Web), null, null,
                Facts: new Dictionary<string, string> { ["net"] = run.Totals.Net.ToString(CultureInfo.InvariantCulture), ["people"] = run.Totals.People.ToString(CultureInfo.InvariantCulture) });
            run.State = RunState.Submitted;
            await db.SaveChangesAsync(ct);
            if (run.RequestId is { } earlier && (await workflow.StatusesAsync([earlier], ct))[earlier] == RequestStatus.Returned)
                await workflow.ResubmitAsync(earlier, submission, ct);
            else
                run.RequestId = await workflow.SubmitAsync(submission, ct);
            request = run.RequestId!.Value;
        }, ct);
        return request;
    }

    /// <summary>The bank has paid. Only now do people see their payslips.</summary>
    public Task PayAsync(Guid id, DateOnly on, CancellationToken ct) => ChangeAsync(id, async run =>
    {
        if (run.State != RunState.Approved || await IsReversalOpenAsync(run, ct))
            throw new ConflictException("Only an approved payroll can be paid.");
        if (on > calendar.Today || on < run.Month)
            throw new DomainException("payroll.paid_on", "Choose the day on which it was paid.");
        (run.State, run.PaidOn) = (RunState.Paid, on);
        await fund.BookAsync(run, ct);
        await events.RaiseAsync(EventKinds.Paid, run.Id, new { Month = run.Month.ToString("yyyy-MM"), PaidOn = on }, ct);
        var paid = await db.Set<PayResult>().Where(r => r.RunId == run.Id).Select(r => r.EmploymentId).ToListAsync(ct);
        foreach (var some in paid.Chunk(1000))
            await notifications.SendAsync(new("Payslip", "", run.Month.ToString("yyyy-MM"), "/pay"), some, ct);
    }, ct);

    /// <summary>Asks to undo an approved payroll that was not paid yet. After payment only the next month can correct something.</summary>
    public async Task<Guid> ReverseAsync(Guid id, string? reason, CancellationToken ct)
    {
        Guid request = default;
        await ChangeAsync(id, async run =>
        {
            if (run.State != RunState.Approved || await IsReversalOpenAsync(run, ct))
                throw new ConflictException("Only an approved payroll that was not paid can be reversed.");
            if (PayrollModule.Optional(reason) is not { } why)
                throw new DomainException("payroll.reason", "Say why.");
            var payload = new ReversalPayload(run.Month, run.Totals.People, run.Totals.Net, (await SettingsAsync(ct)).Currency, why);
            run.ReversalId = request = await workflow.SubmitAsync(new(ReversalType, run.Month.ToString("yyyy-MM"), run.Id, null, JsonSerializer.Serialize(payload, JsonSerializerOptions.Web), null, null,
                Facts: new Dictionary<string, string> { ["net"] = run.Totals.Net.ToString(CultureInfo.InvariantCulture), ["people"] = run.Totals.People.ToString(CultureInfo.InvariantCulture) }), ct);
        }, ct);
        return request;
    }

    public async Task ApplyAsync(WorkflowRequestInfo request, CancellationToken ct)
    {
        await HoldAsync(ct);
        var run = await db.Set<PayrollRun>().SingleAsync(r => r.Id == request.SubjectId, ct);
        var results = await db.Set<PayResult>().Where(r => r.RunId == run.Id).ToListAsync(ct);
        if (request.TransactionType == ReversalType)
        {
            if (run.State != RunState.Approved)
                throw new ConflictException("Only an approved payroll that was not paid can be reversed.");
            await loans.UnbookAsync(run, ct);
            db.RemoveRange(await db.Set<PaidItem>().Where(p => p.RunId == run.Id).ToListAsync(ct));
            run.State = RunState.Reversed;
            return;
        }
        var payload = JsonSerializer.Deserialize<RunPayload>(request.PayloadJson, JsonSerializerOptions.Web)!;
        if (run.State != RunState.Submitted || payload.Hash != run.Hash || HashOf(results) != run.Hash)
            throw new DomainException("payroll.stale", "The salaries are not the ones that were sent for approval. Send the payroll back.");
        var stillOpen = new HashSet<Guid>();
        foreach (var source in sources)
            stillOpen.UnionWith((await source.ApprovedAsync(ct)).Select(i => i.Id));
        if (results.SelectMany(r => r.Lines).Any(l => l.Source == LineSource.Item && !stillOpen.Contains(l.SourceId!.Value)))
            throw new DomainException("payroll.stale", "Something in this payroll was paid or taken back in the meantime. Send the payroll back, so that it is worked out again.");
        await loans.BookAsync(run, results.SelectMany(r => r.Lines), ct);
        // The unique index on the item stops anything that was paid in another run.
        db.AddRange(results.SelectMany(r => r.Lines).Where(l => l.Source == LineSource.Item).Select(l => new PaidItem(run.Id, l.SourceId!.Value, run.Month)));
        run.State = RunState.Approved;
    }

    public async Task WithdrawnAsync(WorkflowRequestInfo request, CancellationToken ct)
    {
        if (request.TransactionType == RunType)
            (await db.Set<PayrollRun>().SingleAsync(r => r.Id == request.SubjectId, ct)).State = RunState.Draft;
    }

    public Task<bool> IsUsedAsync(DateOnly month, CancellationToken ct) =>
        db.Set<PayrollRun>().AnyAsync(r => r.Month == month && r.State != RunState.Draft && r.State != RunState.Reversed, ct);

    public async Task<string> CurrencyAsync(CancellationToken ct) => (await SettingsAsync(ct)).Currency;

    public async Task<IReadOnlyDictionary<Guid, DateOnly>> MonthsAsync(IReadOnlyCollection<Guid> ids, CancellationToken ct) =>
        await db.Set<PaidItem>().Where(p => ids.Contains(p.ItemId)).ToDictionaryAsync(p => p.ItemId, p => p.Month, ct);

    /// <summary>Whether entries for this month can still change.</summary>
    public async Task RequireOpenMonthAsync(DateOnly month, CancellationToken ct)
    {
        var next = await db.Set<PayrollRun>().Where(r => r.State != RunState.Reversed && r.Month >= month).OrderBy(r => r.Month).FirstOrDefaultAsync(ct);
        if (next is not null && (next.Month > month || !await IsOpenAsync(next, ct)))
            throw new DomainException("payroll.month_closed", "The payroll of this month is on its way or done. Use the next month.");
    }

    public async Task<bool> IsOpenAsync(PayrollRun run, CancellationToken ct) => run.State == RunState.Draft
        || (run.State == RunState.Submitted && (await workflow.StatusesAsync([run.RequestId!.Value], ct))[run.RequestId.Value] is RequestStatus.Returned or RequestStatus.Rejected);

    /// <summary>The payroll before this one, to compare with.</summary>
    public Task<PayrollRun?> BeforeAsync(PayrollRun run, CancellationToken ct) => db.Set<PayrollRun>().AsNoTracking()
        .Where(r => r.Month < run.Month && (r.State == RunState.Approved || r.State == RunState.Paid)).OrderByDescending(r => r.Month).FirstOrDefaultAsync(ct);

    /// <summary>What each component came to in a run.</summary>
    public async Task<Dictionary<Guid, decimal>> SumsAsync(Guid runId, CancellationToken ct) =>
        (await db.Set<PayResult>().AsNoTracking().Where(r => r.RunId == runId).Select(r => r.Lines).ToListAsync(ct)).SelectMany(l => l).GroupBy(l => l.ComponentId).ToDictionary(g => g.Key, g => g.Sum(l => l.Amount));

    public async Task<List<RunComponent>> CompareAsync(PayrollRun run, PayrollRun? before, CancellationToken ct)
    {
        var (now, then) = (await SumsAsync(run.Id, ct), before is null ? null : await SumsAsync(before.Id, ct));
        return (await db.Set<PayComponent>().AsNoTracking().ToListAsync(ct)).Where(c => now.ContainsKey(c.Id) || then?.ContainsKey(c.Id) == true)
            .OrderBy(c => c.Rules.Kind).ThenByDescending(c => c.Use == ComponentUse.Basic).ThenByDescending(c => now.GetValueOrDefault(c.Id))
            .Select(c => new RunComponent(c.Rules.Name, c.Rules.NameBn, c.Rules.Kind, now.GetValueOrDefault(c.Id), then?.GetValueOrDefault(c.Id))).ToList();
    }

    public async Task<SettingsData> SettingsAsync(CancellationToken ct) => (await db.Set<PaySettings>().AsNoTracking().SingleAsync(ct)).Data;

    public async Task<BankFormat> BankFormatAsync(CancellationToken ct) => (await db.Set<PaySettings>().AsNoTracking().SingleAsync(ct)).Bank;

    private async Task<RunPayload> PayloadAsync(PayrollRun run, CancellationToken ct)
    {
        await db.SaveChangesAsync(ct); // the sums below read what was just worked out
        var before = await BeforeAsync(run, ct);
        var issues = (await db.Set<PayResult>().AsNoTracking().Where(r => r.RunId == run.Id).Select(r => r.Issues).ToListAsync(ct)).SelectMany(i => i)
            .GroupBy(i => i.Code).OrderBy(g => g.Key).ToDictionary(g => g.Key.ToString(), g => g.Count());
        return new(run.Month, run.Totals.People, run.Totals.Gross, run.Totals.Deductions, run.Totals.Net, run.Totals.EmployerCost, (await SettingsAsync(ct)).Currency,
            before?.Totals.People, before?.Totals.Net, await CompareAsync(run, before, ct), issues, run.LeftOut.Count, run.Hash);
    }

    private async Task CalculateAsync(PayrollRun run, CancellationToken ct)
    {
        var (month, end) = (run.Month, run.Month.AddMonths(1).AddDays(-1));
        var settings = await SettingsAsync(ct);
        var components = new Components(await db.Set<PayComponent>().AsNoTracking().ToListAsync(ct));
        var time = await timesheets.ClosedAsync(month, ct);
        var (_, people) = await employees.VisibleBetweenAsync(month, end, null, 0, int.MaxValue, ct);
        var salaries = (await db.Set<Salary>().AsNoTracking().Where(s => s.From <= end).OrderBy(s => s.From).ToListAsync(ct)).ToLookup(s => s.EmploymentId);
        var profiles = await db.Set<PayProfile>().AsNoTracking().ToDictionaryAsync(p => p.EmploymentId, ct);
        var inputs = (await db.Set<PayInput>().AsNoTracking().Where(i => i.Month == month).OrderBy(i => i.Id).ToListAsync(ct)).ToLookup(i => i.EmploymentId);
        var due = await loans.DueAsync(month, people, ct);
        var shares = await benefits.DueAsync(month, ct);
        var year = PaySettings.TaxYear(month, settings.TaxYearStart);
        // Without a table for this year the last known one is used, and every payslip says so.
        var tax = settings.WithholdsTax ? await db.Set<TaxTable>().AsNoTracking().Where(t => t.Year <= year).OrderByDescending(t => t.Year).FirstOrDefaultAsync(ct) : null;

        var items = new List<PayrollItem>();
        foreach (var source in sources)
            items.AddRange(await source.ApprovedAsync(ct));
        var paid = (await db.Set<PaidItem>().Select(p => p.ItemId).ToListAsync(ct)).ToHashSet();
        var open = items.Where(i => !paid.Contains(i.Id)).OrderBy(i => i.Id).ToLookup(i => i.EmploymentId);

        var since = month.AddMonths(-12);
        var months = await db.Set<PayrollRun>().AsNoTracking().Where(r => r.Month < month && r.Month >= since && (r.State == RunState.Approved || r.State == RunState.Paid)).OrderBy(r => r.Month).ToListAsync(ct);
        var runIds = months.Select(m => m.Id).ToList();
        var past = (await db.Set<PayResult>().AsNoTracking().Where(r => runIds.Contains(r.RunId)).ToListAsync(ct)).ToDictionary(r => (r.EmploymentId, r.Month));

        var (results, leftOut) = (new List<PayResult>(), new List<LeftOut>());
        foreach (var p in people)
        {
            var profile = profiles.GetValueOrDefault(p.Id);
            var slip = Calculator.Calculate(new(p, month, salaries[p.Id].ToList(), profile, settings, components, tax, time is not null, time?.GetValueOrDefault(p.Id), inputs[p.Id].ToList(),
                open[p.Id].ToList(), due[p.Id].ToList(), months.Select(m => new PastMonth(m.Month, past.GetValueOrDefault((p.Id, m.Month)))).ToList(), shares[p.Id].ToList()));
            if (slip is not var (lines, figures, issues))
            {
                leftOut.Add(new(p.Id, p.EmployeeNo, p.FullName));
                continue;
            }
            var (gross, deductions) = Calculator.Sums(lines, components);
            results.Add(new PayResult(run.Id, p.Id, month, PaidPerson.Of(p, profile?.Data), lines, figures, issues)
            {
                Gross = gross, Deductions = deductions, Net = gross - deductions, EmployerCost = lines.Where(l => components.Kind(l) == ComponentKind.EmployerCost).Sum(l => l.Amount),
            });
        }
        // Two people with one account is either a couple or a fraud.
        foreach (var same in results.Where(r => r.Person.AccountNo is not null).GroupBy(r => (r.Person.BankName, r.Person.AccountNo)).Where(g => g.Count() > 1))
        {
            foreach (var r in same)
                r.Issues.Add(new(IssueCode.SharedAccount, string.Join(", ", same.Where(x => x != r).Take(5).Select(x => x.Person.EmployeeNo)) + (same.Count() > 6 ? " …" : "")));
        }

        await db.Set<PayResult>().Where(r => r.RunId == run.Id).ExecuteDeleteAsync(ct);
        db.AddRange(results);
        run.LeftOut = leftOut;
        run.HasAttendance = time is not null;
        run.CalculatedAt = calendar.Now;
        run.Hash = HashOf(results);
        run.Totals = new(results.Count, results.Sum(r => r.Gross), results.Sum(r => r.Deductions), results.Sum(r => r.Net), results.Sum(r => r.EmployerCost),
            results.Count(r => r.Issues.Any(i => !i.IsError)), results.Count(r => r.Issues.Any(i => i.IsError)));
    }

    /// <summary>The results in a fixed order and form. Amounts are written the same way whether they come from the calculation or from the database.</summary>
    private static string HashOf(IEnumerable<PayResult> results)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        foreach (var r in results.OrderBy(r => r.EmploymentId))
        {
            var text = string.Create(CultureInfo.InvariantCulture, $"{r.EmploymentId}|{r.Net:0.00}|{r.Person.Method}|{r.Person.BankName}|{r.Person.RoutingNo}|{r.Person.AccountNo}|")
                + (r.Person.Second is { } s ? string.Create(CultureInfo.InvariantCulture, $"{s.BankName}|{s.RoutingNo}|{s.AccountNo}|{s.Amount:0.00}|{s.Percent:0.00}|") : "")
                + string.Join('|', r.Lines.Select(l => string.Create(CultureInfo.InvariantCulture, $"{l.ComponentId}:{l.Amount:0.00}:{l.SourceId}:{l.ForMonth:yyyy-MM}"))) + "\n";
            hash.AppendData(System.Text.Encoding.UTF8.GetBytes(text));
        }
        return Convert.ToHexString(hash.GetHashAndReset());
    }

    private Task HoldAsync(CancellationToken ct) => db.HoldAsync("payroll", ct);

    private async Task RequireOpenAsync(PayrollRun run, CancellationToken ct)
    {
        if (!await IsOpenAsync(run, ct))
            throw new ConflictException("This payroll is waiting for approval or finished, so it cannot change.");
    }

    private async Task<bool> IsReversalOpenAsync(PayrollRun run, CancellationToken ct) =>
        run.ReversalId is { } id && (await workflow.StatusesAsync([id], ct))[id] is RequestStatus.Pending or RequestStatus.Returned;

    private async Task ChangeAsync(Guid id, Func<PayrollRun, Task> change, CancellationToken ct)
    {
        user.RequireRole(Roles.Payroll);
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await HoldAsync(ct);
        var run = await db.Set<PayrollRun>().SingleOrDefaultAsync(r => r.Id == id, ct) ?? throw new NotFoundException("Payroll");
        await change(run);
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
    }
}
