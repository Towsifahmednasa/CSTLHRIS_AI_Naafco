using System.Globalization;
using System.Text.Json;
using Hrms.Contracts;
using Hrms.Platform;
using Microsoft.EntityFrameworkCore;

namespace Hrms.Payroll;

/// <summary>What the approvers see. Their yes is for exactly this sheet.</summary>
public sealed record SettlementPayload(SettlementSheet Sheet, decimal Net, string? Note);

/// <summary>From the last day to the last payment. One person works it out, others approve it, and then nothing in it can change.</summary>
public sealed class SettlementService(
    HrmsDbContext db, ICurrentUser user, BusinessCalendar calendar, ILeavers leavers, IUnusedLeave leave, IWorkflowService workflow, IEnumerable<IPayrollSource> sources,
    LoanService loans) : IApprovedChangeHandler
{
    public const string RequestType = "payroll.settlement";

    public bool Handles(string transactionType) => transactionType == RequestType;
    public bool ShowsSalaries(string transactionType) => true;
    public IReadOnlyList<WorkflowFact> Facts(string transactionType) => [new("net", true), new("reason", false)];

    /// <summary>What it would come to now, with what was entered before or with these entries.</summary>
    public async Task<(SettlementSheet Sheet, IReadOnlyList<UnusedLeave> Leave)> WorkOutAsync(Guid employmentId, SettlementEntry entry, bool hasOpenPoints, CancellationToken ct)
    {
        var person = (await leavers.SinceAsync(default, employmentId, ct)).SingleOrDefault() ?? throw new DomainException("settlement.stays", "This employee has no last working day.");
        var settings = (await db.Set<PaySettings>().AsNoTracking().SingleAsync(ct)).Data;
        var rules = (await db.Set<SettlementSettings>().AsNoTracking().SingleAsync(ct)).Data;
        var components = new Components(await db.Set<PayComponent>().AsNoTracking().ToListAsync(ct));
        var salary = await db.Set<Salary>().AsNoTracking().Where(s => s.EmploymentId == employmentId && s.From <= person.LastDay).OrderByDescending(s => s.From).FirstOrDefaultAsync(ct);
        var profile = await db.Set<PayProfile>().AsNoTracking().SingleOrDefaultAsync(p => p.EmploymentId == employmentId, ct);
        var month = PayrollModule.MonthOf(person.LastDay);
        var isDone = await db.Set<PayrollRun>().AnyAsync(r => r.Month >= month && (r.State == RunState.Approved || r.State == RunState.Paid), ct);

        var items = new List<PayrollItem>();
        foreach (var source in sources)
            items.AddRange((await source.ApprovedAsync(ct)).Where(i => i.EmploymentId == employmentId));
        var ids = items.Select(i => i.Id).ToList();
        var paid = await db.Set<PaidItem>().Where(p => ids.Contains(p.ItemId)).Select(p => p.ItemId).ToListAsync(ct);
        var running = await db.Set<Loan>().AsNoTracking().Where(l => l.EmploymentId == employmentId && l.State == LoanState.Running).OrderBy(l => l.Id).Select(l => l.Id).ToListAsync(ct);
        var balances = await loans.BalancesAsync(running, ct);
        var slips = await (from r in db.Set<PayResult>().AsNoTracking() join run in db.Set<PayrollRun>() on r.RunId equals run.Id
                           where r.EmploymentId == employmentId && !run.IsInFund && (run.State == RunState.Approved || run.State == RunState.Paid) select r.Lines).ToListAsync(ct);
        var (own, employer) = (components.For(ComponentUse.Fund), components.For(ComponentUse.EmployerFund));
        var inFund = await db.Set<FundEntry>().Where(e => e.EmploymentId == employmentId).SumAsync(e => e.Own + e.Employer, ct);
        var unused = await leave.LeftAsync(employmentId, person.LastDay, ct);
        var sheet = SettlementCalculator.Calculate(new(person, salary, components.For(ComponentUse.Basic), profile, settings, rules, unused, items.Where(i => !paid.Contains(i.Id)).OrderBy(i => i.Id).ToList(),
            running.Where(l => balances.GetValueOrDefault(l) > 0).Select(l => new LoanDue(l, balances[l], balances[l])).ToList(),
            inFund + slips.SelectMany(l => l).Where(l => l.ComponentId == own || l.ComponentId == employer).Sum(l => l.Amount), isDone, hasOpenPoints, entry));
        return (sheet, unused);
    }

    /// <summary>Keeps what was entered, and works everything out with it.</summary>
    public Task SaveAsync(Guid employmentId, SettlementEntry body, bool hasOpenPoints, CancellationToken ct) => HoldingAsync(employmentId, async settlement =>
    {
        var entry = Checked(body);
        settlement ??= db.Add(new Settlement(employmentId)).Entity;
        await RequireOpenAsync(settlement, ct);
        await FillAsync(settlement, entry, hasOpenPoints, ct);
        settlement.State = SettlementState.Draft;
    }, ct);

    public async Task<Guid> SubmitAsync(Guid employmentId, bool hasOpenPoints, CancellationToken ct)
    {
        Guid request = default;
        await HoldingAsync(employmentId, async settlement =>
        {
            settlement ??= db.Add(new Settlement(employmentId)).Entity;
            await RequireOpenAsync(settlement, ct);
            await FillAsync(settlement, settlement.Entry, hasOpenPoints, ct);
            var sheet = settlement.Sheet;
            if (sheet.LastDay > calendar.Today)
                throw new DomainException("settlement.early", "Send it when the last working day is over.");
            if (sheet.Issues.Contains(SettlementIssue.NoSalary))
                throw new DomainException("settlement.no_salary", "No salary is recorded for this employee.");
            if (sheet.Issues.Contains(SettlementIssue.SalaryOpen))
                throw new DomainException("settlement.salary_open", "Finish the payroll of the last month first.");
            if (sheet.Lines.Any(l => l.IsChanged) && settlement.Entry.Note is null)
                throw new DomainException("settlement.why", "Days were changed. Say why in the note.");
            settlement.State = SettlementState.Submitted;
            await db.SaveChangesAsync(ct);
            var submission = new WorkflowSubmission(RequestType, sheet.Name, employmentId, employmentId, JsonSerializer.Serialize(new SettlementPayload(sheet, settlement.Net, settlement.Entry.Note), JsonSerializerOptions.Web), null, null,
                Facts: new Dictionary<string, string> { ["net"] = settlement.Net.ToString(CultureInfo.InvariantCulture), ["reason"] = sheet.ReasonCode ?? "" });
            if (settlement.RequestId is { } earlier && (await workflow.StatusesAsync([earlier], ct)).GetValueOrDefault(earlier) == RequestStatus.Returned)
                await workflow.ResubmitAsync(earlier, submission, ct);
            else
                settlement.RequestId = await workflow.SubmitAsync(submission, ct);
            request = settlement.RequestId!.Value;
        }, ct);
        return request;
    }

    public async Task ApplyAsync(WorkflowRequestInfo request, CancellationToken ct)
    {
        await db.HoldAsync("payroll", ct);
        var settlement = await db.Set<Settlement>().SingleAsync(s => s.EmploymentId == request.SubjectId, ct);
        var sheet = JsonSerializer.Deserialize<SettlementPayload>(request.PayloadJson, JsonSerializerOptions.Web)!;
        var stale = new DomainException("settlement.stale", "Something changed after this was worked out. Send it back, so that it is worked out again.");
        // The last day, a salary, leave or a claim may have changed since. Papers and things still to be given back do not change the sum.
        var (now, _) = await WorkOutAsync(settlement.EmploymentId, settlement.Entry, false, ct);
        if (settlement.State != SettlementState.Submitted || sheet.Net != settlement.Net || now.LastDay != sheet.Sheet.LastDay || !now.Lines.SequenceEqual(settlement.Sheet.Lines) || !sheet.Sheet.Lines.SequenceEqual(settlement.Sheet.Lines))
            throw stale;
        await loans.SettleAsync(settlement.Sheet.Lines.Where(l => l.Kind == SettlementKind.Loan).ToDictionary(l => l.SourceId!.Value, l => -l.Amount), ct);
        var kept = settlement.Sheet.Lines.Where(l => l.SourceId is not null && l.Kind is SettlementKind.Expense or SettlementKind.LeaveDays).Select(l => l.SourceId!.Value).ToHashSet();
        foreach (var source in sources)
            db.AddRange((await source.ApprovedAsync(ct)).Where(i => kept.Contains(i.Id)).Select(i => new PaidItem(settlement.Id, i.Id, PayrollModule.MonthOf(calendar.Today))));
        settlement.State = SettlementState.Approved;
    }

    public async Task WithdrawnAsync(WorkflowRequestInfo request, CancellationToken ct) =>
        (await db.Set<Settlement>().SingleAsync(s => s.EmploymentId == request.SubjectId, ct)).State = SettlementState.Draft;

    public Task PayAsync(Guid employmentId, DateOnly on, CancellationToken ct) => HoldingAsync(employmentId, settlement =>
    {
        if (settlement?.State != SettlementState.Approved)
            throw new ConflictException("Only an approved settlement can be paid.");
        if (on > calendar.Today || on < settlement.Sheet.LastDay)
            throw new DomainException("payroll.paid_on", "Choose the day on which it was paid.");
        (settlement.State, settlement.PaidOn) = (SettlementState.Paid, on);
        return Task.CompletedTask;
    }, ct);

    public async Task<bool> IsOpenAsync(Settlement? settlement, CancellationToken ct) => settlement is null || settlement.State == SettlementState.Draft
        || (settlement.State == SettlementState.Submitted && (await workflow.StatusesAsync([settlement.RequestId!.Value], ct)).GetValueOrDefault(settlement.RequestId.Value) is RequestStatus.Returned or RequestStatus.Rejected);

    private async Task FillAsync(Settlement settlement, SettlementEntry entry, bool hasOpenPoints, CancellationToken ct)
    {
        var (sheet, _) = await WorkOutAsync(settlement.EmploymentId, entry, hasOpenPoints, ct);
        (settlement.Entry, settlement.Sheet, settlement.Net) = (entry, sheet, sheet.Lines.Sum(l => l.Amount));
    }

    private static SettlementEntry Checked(SettlementEntry e)
    {
        static bool IsDays(decimal? days) => days is null or (>= 0 and <= 10_000);
        var others = (e.Others ?? []).Select(o => o with { Name = PayrollModule.Text(o.Name) }).ToList();
        if (!IsDays(e.ServiceDays) || !IsDays(e.NoticeDays) || (e.Leave ?? []).Any(l => !IsDays(l.Days)) || (e.Leave ?? []).Select(l => l.LeaveTypeId).Distinct().Count() != (e.Leave ?? []).Count
            || others.Count > 30 || others.Any(o => o.Amount == 0 || o.Amount != Money.Round(o.Amount) || Math.Abs(o.Amount) > 1_000_000_000) || e.Tax < 0 || e.Tax != Money.Round(e.Tax) || e.Tax > 1_000_000_000)
            throw new DomainException("settlement.entry", "Check the days and the amounts.");
        return e with { Others = others, Note = PayrollModule.Optional(e.Note) };
    }

    private async Task RequireOpenAsync(Settlement settlement, CancellationToken ct)
    {
        if (!await IsOpenAsync(settlement, ct))
            throw new ConflictException("This settlement is waiting for approval or finished, so it cannot change.");
    }

    private async Task HoldingAsync(Guid employmentId, Func<Settlement?, Task> change, CancellationToken ct)
    {
        user.RequireRole(Roles.Payroll);
        if (employmentId == user.EmploymentId)
            throw new ForbiddenException("Somebody else has to do this for you.");
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await db.HoldAsync("payroll", ct);
        await change(await db.Set<Settlement>().SingleOrDefaultAsync(s => s.EmploymentId == employmentId, ct));
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
    }
}

/// <summary>Who has left and was not paid their last money yet.</summary>
internal sealed class DueSettlements(HrmsDbContext db, ICurrentUser user, BusinessCalendar calendar, ILeavers leavers, IWorkDays days) : IOpenMatters
{
    public async Task<IReadOnlyList<Matter>> MattersAsync(DateOnly until, CancellationToken ct)
    {
        // Who left long before is history that was written down, not work.
        var since = calendar.Today.AddDays(-180);
        if (!user.SeesSalaries() || !await db.Set<PayrollRun>().AnyAsync(r => r.State == RunState.Paid, ct))
            return [];
        var rules = (await db.Set<SettlementSettings>().AsNoTracking().SingleAsync(ct)).Data;
        var off = await days.DaysOffAsync(since, ct);
        var paid = (await db.Set<Settlement>().Where(s => s.State == SettlementState.Paid).Select(s => s.EmploymentId).ToListAsync(ct)).ToHashSet();
        return (await leavers.SinceAsync(since, null, ct)).Where(l => !paid.Contains(l.Id) && l.LastDay < calendar.Today)
            .Select(l => new Matter("Settlement", "", l.FullName, null, DueOn(l.LastDay, rules.DueInDays, off), $"/payroll/settlements/{l.Id}")).Where(m => m.Due <= until).ToList();
    }

    public static DateOnly DueOn(DateOnly lastDay, int workDays, DaysOff off)
    {
        var day = lastDay;
        // The limit is for a company that says every day is off.
        for (var (left, tries) = (workDays, 0); left > 0 && tries < 1000; tries++)
        {
            day = day.AddDays(1);
            if (!off.Includes(day))
                left--;
        }
        return day;
    }
}
