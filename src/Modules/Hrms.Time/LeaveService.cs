using System.Globalization;
using System.Text.Json;
using Hrms.Contracts;
using Hrms.Platform;
using Microsoft.EntityFrameworkCore;

namespace Hrms.Time;

public sealed record LeaveBody(Guid? EmploymentId, Guid LeaveTypeId, DateOnly From, DateOnly To, bool IsHalfDay, string? Reason, Guid? DocumentId = null, LeaveMore? More = null);
public sealed record EncashBody(Guid? EmploymentId, Guid LeaveTypeId, decimal Days, string? Note);

/// <summary>What the approver sees and approves.</summary>
/// <param name="BalanceAfter">Null for leave without a limit.</param>
/// <param name="AlsoAway">How many others with the same manager are on leave in these days.</param>
/// <param name="IsMany">With this leave, more of the team are away than the company set as its limit.</param>
public sealed record LeavePayload(
    Guid LeaveTypeId, string LeaveType, string? LeaveTypeBn, bool IsPaid, DateOnly From, DateOnly To, bool IsHalfDay, decimal Days, decimal? BalanceAfter,
    string Reason, Guid? DocumentId, int AlsoAway, LeaveMore? More = null, string? StandIn = null, int TeamSize = 0, bool IsMany = false);

public sealed record EncashPayload(Guid LeaveTypeId, string LeaveType, string? LeaveTypeBn, int Year, decimal Days, decimal BalanceAfter, string? Note);

/// <summary>What a request would come to, before anybody sends it.</summary>
public sealed record LeavePreview(decimal Days, decimal? BalanceAfter, bool NeedsDocument, int AlsoAway, int TeamSize, bool IsMany);

public sealed record LeaveBalance(
    Guid LeaveTypeId, string Code, string Name, bool IsLimited, decimal Given, decimal Taken, decimal Encashed, decimal Pending, decimal Balance);

/// <summary>Keeps closed months as they are.</summary>
public sealed class Months(HrmsDbContext db)
{
    public async Task<bool> IsClosedAsync(DateOnly from, DateOnly to, CancellationToken ct)
    {
        var first = new DateOnly(from.Year, from.Month, 1);
        return await db.Set<ClosedMonth>().AnyAsync(m => m.Month >= first && m.Month <= to, ct);
    }

    public async Task RequireOpenAsync(DateOnly from, DateOnly to, CancellationToken ct)
    {
        if (await IsClosedAsync(from, to, ct))
            throw new DomainException("time.closed", "The attendance of this month is closed. HR can open it again.");
    }
}

/// <summary>The rules that hold both when leave is asked for and when it is approved.</summary>
public sealed class LeaveRules(HrmsDbContext db)
{
    public const string RequestType = "leave.request";
    public const string EncashType = "leave.encashment";

    public Task HoldAsync(Guid employmentId, CancellationToken ct) => db.HoldAsync($"leave:{employmentId}", ct);

    public async Task<LeaveType> TypeAsync(Guid id, CancellationToken ct) =>
        await db.Set<LeaveType>().SingleOrDefaultAsync(t => t.Id == id, ct) ?? throw new NotFoundException("Leave type");

    public async Task<decimal> CountDaysAsync(Guid employmentId, LeaveType type, DateOnly from, DateOnly to, bool isHalfDay, CancellationToken ct)
    {
        if (to < from || to.DayNumber - from.DayNumber > 366)
            throw new DomainException("leave.dates", "The last day cannot be before the first day.");
        if (from.Year != to.Year && type.IsLimited)
            throw new DomainException("leave.year", "Make one request for each calendar year.");
        if (isHalfDay && (from != to || !type.Rules.AllowsHalfDay))
            throw new DomainException("leave.half_day", "Half a day is possible only for a single day, and only when this leave allows it.");
        var days = to.DayNumber - from.DayNumber + 1;
        if (!type.Rules.CountsEveryDay)
        {
            var off = (await db.Set<TimeSettings>().AsNoTracking().SingleAsync(ct)).WeeklyOff;
            var holidays = await db.Set<Holiday>().Where(h => h.Date >= from && h.Date <= to).Select(h => h.Date).ToListAsync(ct);
            var roster = await db.Set<RosterDay>().Where(r => r.EmploymentId == employmentId && r.Date >= from && r.Date <= to)
                .ToDictionaryAsync(r => r.Date, r => r.ShiftId is null, ct);
            days = Enumerable.Range(0, days).Select(from.AddDays)
                .Count(d => !holidays.Contains(d) && !(roster.TryGetValue(d, out var isOff) ? isOff : off.Contains(d.DayOfWeek)));
        }
        if (days == 0)
            throw new DomainException("leave.no_days", "These days are already free.");
        return isHalfDay ? 0.5m : days;
    }

    public Task<decimal> BalanceAsync(Guid employmentId, Guid leaveTypeId, int year, CancellationToken ct) =>
        db.Set<LeaveEntry>().Where(e => e.EmploymentId == employmentId && e.LeaveTypeId == leaveTypeId && e.Year == year).SumAsync(e => e.Days, ct);

    public Task<List<LeaveRequest>> OverlappingAsync(Guid employmentId, Guid except, DateOnly from, DateOnly to, CancellationToken ct) =>
        db.Set<LeaveRequest>().AsNoTracking().Where(r => r.EmploymentId == employmentId && r.Id != except && r.State != LeaveState.Cancelled
            && r.From <= to && r.To >= from).ToListAsync(ct);

    /// <summary>That so many days can still be paid out. Gives what is left after it.</summary>
    public async Task<decimal> CheckEncashAsync(Guid employmentId, LeaveType type, int year, decimal days, decimal waiting, CancellationToken ct)
    {
        if (days <= 0 || days * 2 != Math.Truncate(days * 2))
            throw new DomainException("leave.adjustment", "Enter whole or half days, and a reason.");
        var paid = -await db.Set<LeaveEntry>().Where(e => e.EmploymentId == employmentId && e.LeaveTypeId == type.Id && e.Year == year && e.Kind == LeaveEntryKind.Encashed)
            .SumAsync(e => e.Days, ct);
        if (paid + days > type.Rules.EncashLimit)
            throw new DomainException("leave.encash_limit", $"At most {type.Rules.EncashLimit:0.##} days a year can be paid out.");
        var free = await BalanceAsync(employmentId, type.Id, year, ct) - waiting;
        return free >= days ? free - days : throw TooFew(free);
    }

    public static DomainException Overlap() => new("leave.overlap", "There is already leave on these days.");
    public static DomainException TooFew(decimal balance) => new("leave.balance", $"Only {balance:0.##} days are left.");
}

internal sealed class LeaveApprovals(HrmsDbContext db, LeaveRules rules, Months months, BusinessCalendar calendar) : IApprovedChangeHandler
{
    public bool IsShort(string transactionType) => true;
    public bool Handles(string transactionType) => transactionType is LeaveRules.RequestType or LeaveRules.EncashType;

    public IReadOnlyList<WorkflowFact> Facts(string transactionType) => transactionType == LeaveRules.RequestType
        ? [new("days", true), new("leaveType", false), new("isPaid", false), new("manyAway", false)] : [new("days", true), new("leaveType", false)];

    public async Task ApplyAsync(WorkflowRequestInfo request, CancellationToken ct)
    {
        if (request.TransactionType == LeaveRules.EncashType)
        {
            var wish = JsonSerializer.Deserialize<EncashPayload>(request.PayloadJson, JsonSerializerOptions.Web)!;
            await rules.HoldAsync(request.SubjectId, ct);
            await rules.CheckEncashAsync(request.SubjectId, await rules.TypeAsync(wish.LeaveTypeId, ct), wish.Year, wish.Days, 0, ct);
            db.Add(new LeaveEntry(request.SubjectId, wish.LeaveTypeId, wish.Year, LeaveEntryKind.Encashed, -wish.Days, calendar.Now));
            return;
        }
        var leave = await db.Set<LeaveRequest>().SingleAsync(r => r.Id == request.SubjectId, ct);
        await rules.HoldAsync(leave.EmploymentId, ct);
        await months.RequireOpenAsync(leave.From, leave.To, ct);
        var type = await rules.TypeAsync(leave.LeaveTypeId, ct);
        if (await rules.CountDaysAsync(leave.EmploymentId, type, leave.From, leave.To, leave.IsHalfDay, ct) != leave.Days)
            throw new DomainException("leave.calendar_changed", "The holidays or the roster changed, so the number of days is no longer right. Send the request back.");
        if ((await rules.OverlappingAsync(leave.EmploymentId, leave.Id, leave.From, leave.To, ct)).Any(r => r.State == LeaveState.Approved))
            throw LeaveRules.Overlap();
        var balance = await rules.BalanceAsync(leave.EmploymentId, type.Id, leave.From.Year, ct);
        if (type.IsLimited && balance < leave.Days)
            throw LeaveRules.TooFew(balance);
        leave.Approve();
        db.Add(new LeaveEntry(leave.EmploymentId, type.Id, leave.From.Year, LeaveEntryKind.Taken, -leave.Days, calendar.Now, leave.Id));
    }

    public async Task WithdrawnAsync(WorkflowRequestInfo request, CancellationToken ct)
    {
        if (request.TransactionType == LeaveRules.RequestType)
            (await db.Set<LeaveRequest>().SingleAsync(r => r.Id == request.SubjectId, ct)).Cancel();
    }
}

public sealed class LeaveService(
    HrmsDbContext db, ICurrentUser user, BusinessCalendar calendar, IEmployeeDirectory employees, IWorkflowService workflow, LeaveRules rules, Months months)
{
    public async Task<(Guid Id, Guid RequestId)> ApplyAsync(LeaveBody body, CancellationToken ct)
    {
        var employee = await SubjectAsync(body.EmploymentId, ct);
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        var leave = new LeaveRequest(employee.Id);
        var submission = await Prepare(leave, body, employee, ct);
        db.Add(leave);
        leave.RequestId = await workflow.SubmitAsync(submission, ct);
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return (leave.Id, leave.RequestId);
    }

    public async Task ResubmitAsync(Guid id, LeaveBody body, CancellationToken ct)
    {
        var leave = await Load(id, ct);
        var employee = await SubjectAsync(leave.EmploymentId, ct);
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await workflow.ResubmitAsync(leave.RequestId, await Prepare(leave, body, employee, ct), ct);
        await transaction.CommitAsync(ct);
    }

    /// <summary>Takes back a request, or gives back approved days. After it has begun, only HR can do that, and not for themselves.</summary>
    public async Task CancelAsync(Guid id, CancellationToken ct)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        var leave = await Load(id, ct);
        await rules.HoldAsync(leave.EmploymentId, ct);
        await db.Entry(leave).ReloadAsync(ct);
        switch (leave.State)
        {
            case LeaveState.Submitted:
                await workflow.WithdrawAsync(leave.RequestId, null, ct); // which cancels the leave
                break;
            case LeaveState.Approved when leave.EmploymentId == user.EmploymentId && leave.From <= calendar.Today:
                throw new DomainException("leave.started", "This leave has begun. Ask HR to change it.");
            case LeaveState.Approved:
                await months.RequireOpenAsync(leave.From, leave.To, ct);
                GiveBack(leave, leave.Days);
                leave.Cancel();
                break;
            default:
                throw new ConflictException("This leave is already cancelled.");
        }
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
    }

    /// <summary>Confirms that somebody is back. Whoever came back early gets the unused days again.</summary>
    public async Task ReturnAsync(Guid id, DateOnly backOn, CancellationToken ct)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        var leave = await db.Set<LeaveRequest>().SingleOrDefaultAsync(r => r.Id == id, ct) ?? throw new NotFoundException("Leave");
        await employees.GetVisibleAsync(leave.EmploymentId, calendar.Today, ct);
        if (leave.EmploymentId == user.EmploymentId)
            throw new ForbiddenException("Your manager or HR confirms that you are back.");
        await rules.HoldAsync(leave.EmploymentId, ct);
        await db.Entry(leave).ReloadAsync(ct);
        if (leave.State != LeaveState.Approved || leave.ReturnedOn is not null || backOn <= leave.From || backOn > calendar.Today)
            throw new DomainException("leave.return", "Give the first day back at work: after the leave began, and not in the future.");
        var days = leave.Days;
        if (backOn <= leave.To)
        {
            await months.RequireOpenAsync(backOn, leave.To, ct);
            var type = await rules.TypeAsync(leave.LeaveTypeId, ct);
            // Zero when every day until then was free anyway.
            try
            {
                days = await rules.CountDaysAsync(leave.EmploymentId, type, leave.From, backOn.AddDays(-1), false, ct);
            }
            catch (DomainException e) when (e.Code == "leave.no_days")
            {
                days = 0;
            }
            if (leave.Days > days)
                GiveBack(leave, leave.Days - days);
        }
        leave.Return(backOn, days);
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
    }

    public async Task<Guid> EncashAsync(EncashBody body, CancellationToken ct)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        var id = await workflow.SubmitAsync(await Prepare(body, ct), ct);
        await transaction.CommitAsync(ct);
        return id;
    }

    public async Task ReEncashAsync(Guid requestId, EncashBody body, CancellationToken ct)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await workflow.ResubmitAsync(requestId, await Prepare(body, ct), ct);
        await transaction.CommitAsync(ct);
    }

    public async Task<IReadOnlyList<LeaveBalance>> BalancesAsync(Guid employmentId, int year, CancellationToken ct) =>
        (await BalancesAsync([employmentId], year, ct))[employmentId];

    public async Task<IReadOnlyDictionary<Guid, IReadOnlyList<LeaveBalance>>> BalancesAsync(IReadOnlyCollection<Guid> ids, int year, CancellationToken ct)
    {
        var types = await db.Set<LeaveType>().AsNoTracking().OrderBy(t => t.Code).ToListAsync(ct);
        var entries = (await db.Set<LeaveEntry>().AsNoTracking().Where(e => ids.Contains(e.EmploymentId) && e.Year == year).ToListAsync(ct)).ToLookup(e => (e.EmploymentId, e.LeaveTypeId));
        var waiting = (await WaitingAsync(ids, year, null, ct)).ToLookup(r => (r.EmploymentId, r.LeaveTypeId), r => r.Days);
        var hr = await employees.HrScopeAsync(ct);
        return ids.ToDictionary(id => id, id => (IReadOnlyList<LeaveBalance>)types.Select(t =>
            {
                var own = entries[(id, t.Id)].ToList();
                decimal Of(params LeaveEntryKind[] kinds) => own.Where(e => kinds.Contains(e.Kind)).Sum(e => e.Days);
                return (Type: t, HasEntries: own.Count > 0, Balance: new LeaveBalance(t.Id, t.Code, Name(t), t.IsLimited,
                    Of(LeaveEntryKind.Entitlement, LeaveEntryKind.CarryForward, LeaveEntryKind.Adjustment), -Of(LeaveEntryKind.Taken, LeaveEntryKind.GivenBack),
                    -Of(LeaveEntryKind.Encashed), waiting[(id, t.Id)].Sum(), own.Sum(e => e.Days)));
            })
            .Where(r => r.HasEntries || (r.Type.Rules.IsActive && (hr.Has(id) || !r.Type.Rules.OnlyThroughHr))).Select(r => r.Balance).ToList());
    }

    /// <summary>
    /// Gives everybody the days they have earned of a year. Safe to run again: it adds only what is missing, such as for people who joined since.
    /// Unused days move over only when the earlier year has ended.
    /// </summary>
    public async Task<(int Given, int Carried)> OpenYearAsync(int year, CancellationToken ct)
    {
        user.RequireRole(Roles.HrAdmin);
        var today = calendar.Today;
        if (year < today.Year || year > today.Year + 1)
            throw new DomainException("leave.open_year", "Only this year and the next can be opened.");
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await db.HoldAsync($"leave-year:{year}", ct);
        var first = new DateOnly(year, 1, 1);
        var (_, people) = await employees.VisibleAsync(today > first ? today : first, null, 0, int.MaxValue, ct);
        var types = await db.Set<LeaveType>().AsNoTracking().ToListAsync(ct);
        var sums = (await db.Set<LeaveEntry>().Where(e => e.Year == year && (e.Kind == LeaveEntryKind.Entitlement || e.Kind == LeaveEntryKind.CarryForward))
            .GroupBy(e => new { e.EmploymentId, e.LeaveTypeId, e.Kind }).Select(g => new { g.Key, Days = g.Sum(e => e.Days) }).ToListAsync(ct))
            .ToDictionary(g => (g.Key.EmploymentId, g.Key.LeaveTypeId, g.Key.Kind), g => g.Days);
        var before = today < first ? [] : (await db.Set<LeaveEntry>().Where(e => e.Year == year - 1).GroupBy(e => new { e.EmploymentId, e.LeaveTypeId })
            .Select(g => new { g.Key, Days = g.Sum(e => e.Days) }).ToListAsync(ct)).ToDictionary(g => (g.Key.EmploymentId, g.Key.LeaveTypeId), g => g.Days);
        var (given, carried) = (0, 0);
        foreach (var person in people)
        {
            foreach (var type in types.Where(t => t.Rules.IsActive && t.IsLimited))
            {
                var isNew = !sums.TryGetValue((person.Id, type.Id, LeaveEntryKind.Entitlement), out var had);
                var missing = type.EarnedBy(today, year, person.HireDate) - had;
                if (missing > 0 && (isNew || type.Rules.Accrual == Accrual.Monthly))
                {
                    db.Add(new LeaveEntry(person.Id, type.Id, year, LeaveEntryKind.Entitlement, missing, calendar.Now));
                    given++;
                }
                var left = Math.Min(type.Rules.CarryForwardLimit, before.GetValueOrDefault((person.Id, type.Id)));
                if (left > 0 && !sums.ContainsKey((person.Id, type.Id, LeaveEntryKind.CarryForward)))
                {
                    db.Add(new LeaveEntry(person.Id, type.Id, year, LeaveEntryKind.CarryForward, left, calendar.Now));
                    carried++;
                }
            }
        }
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return (given, carried);
    }

    public async Task AdjustAsync(AdjustmentBody body, CancellationToken ct)
    {
        if (!(await employees.HrScopeAsync(ct, true)).Has(body.EmploymentId))
            throw new ForbiddenException("Your role does not allow this.");
        if (body.EmploymentId == user.EmploymentId)
            throw new ForbiddenException("Somebody else must change your own leave account.");
        if (body.Days == 0 || Math.Abs(body.Days) > 366 || body.Days * 2 != Math.Truncate(body.Days * 2) || body.Note?.Trim() is not { Length: > 0 and <= 200 } note)
            throw new DomainException("leave.adjustment", "Enter whole or half days, and a reason.");
        if (body.Year < calendar.Today.Year - 1 || body.Year > calendar.Today.Year + 1)
            throw new DomainException("leave.open_year", "Only this year and the next can be opened.");
        await employees.GetVisibleAsync(body.EmploymentId, calendar.Today, ct);
        if (!(await rules.TypeAsync(body.LeaveTypeId, ct)).IsLimited)
            throw new DomainException("leave.type_closed", "This kind of leave has no account.");
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await rules.HoldAsync(body.EmploymentId, ct);
        var balance = await rules.BalanceAsync(body.EmploymentId, body.LeaveTypeId, body.Year, ct);
        if (balance + body.Days < 0)
            throw LeaveRules.TooFew(balance);
        db.Add(new LeaveEntry(body.EmploymentId, body.LeaveTypeId, body.Year, LeaveEntryKind.Adjustment, body.Days, calendar.Now, null, note));
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
    }

    /// <summary>The employee the request is for: the caller, or anybody when the caller is HR.</summary>
    public async Task<EmployeeInfo> SubjectAsync(Guid? employmentId, CancellationToken ct)
    {
        var id = employmentId ?? user.EmploymentId ?? throw new DomainException("time.no_employee", "This account is not linked to an employee. Choose one.");
        if (id != user.EmploymentId && !(await employees.HrScopeAsync(ct)).Has(id))
            throw new ForbiddenException("Only HR can ask for somebody else.");
        return await employees.GetVisibleAsync(id, calendar.Today, ct);
    }

    public string Name(LeaveType type) => user.Language == "bn" ? type.Rules.NameBn ?? type.Rules.Name : type.Rules.Name;

    /// <param name="existing">The leave that is being corrected, or an empty id for a new one.</param>
    public async Task<LeavePreview> PreviewAsync(LeaveBody body, Guid existing, CancellationToken ct)
    {
        var who = existing == default ? body.EmploymentId : (await Load(existing, ct)).EmploymentId;
        return (await Check(body, await SubjectAsync(who, ct), existing, ct)).Preview;
    }

    private async Task<(LeaveType Type, LeavePreview Preview)> Check(LeaveBody body, EmployeeInfo employee, Guid except, CancellationToken ct)
    {
        var type = await rules.TypeAsync(body.LeaveTypeId, ct);
        var r = type.Rules;
        if (!r.IsActive)
            throw new DomainException("leave.type_closed", "This kind of leave is no longer given.");
        var isHr = (await employees.HrScopeAsync(ct)).Has(employee.Id);
        if (r.OnlyThroughHr && !isHr)
            throw new DomainException("leave.only_hr", "Ask HR for this kind of leave.");
        if (body.From < employee.HireDate || body.To > employee.LastDay)
            throw new DomainException("time.not_employed", "The employee is not employed on these days.");
        await months.RequireOpenAsync(body.From, body.To, ct);
        var days = await rules.CountDaysAsync(employee.Id, type, body.From, body.To, body.IsHalfDay, ct);
        if (body.From < employee.HireDate.AddMonths(r.AfterMonths))
            throw new DomainException("leave.service", $"This leave is possible after {r.AfterMonths} months of service.");
        if (days > r.MaxAtOnce)
            throw new DomainException("leave.too_long", $"At most {r.MaxAtOnce} days at once.");
        if (r.NoticeDays > 0 && !isHr && body.From < calendar.Today.AddDays(r.NoticeDays))
            throw new DomainException("leave.notice", $"Ask for this leave {r.NoticeDays} days ahead.");

        var overlapping = await rules.OverlappingAsync(employee.Id, except, body.From, body.To, ct);
        var statuses = await workflow.StatusesAsync(overlapping.Select(o => o.RequestId).ToList(), ct);
        if (overlapping.Any(o => o.State == LeaveState.Approved || statuses[o.RequestId] is RequestStatus.Pending or RequestStatus.Returned))
            throw LeaveRules.Overlap();

        decimal? after = null;
        if (type.IsLimited)
        {
            var free = await rules.BalanceAsync(employee.Id, type.Id, body.From.Year, ct)
                - (await WaitingAsync([employee.Id], body.From.Year, except, ct)).Where(w => w.LeaveTypeId == type.Id).Sum(w => w.Days);
            if (free < days)
                throw LeaveRules.TooFew(free);
            after = free - days;
        }
        var (away, team) = await AlsoAwayAsync(employee, body.From, body.To, ct);
        var limit = (await db.Set<TimeSettings>().AsNoTracking().SingleAsync(ct)).Roster.TeamAwayPercent;
        return (type, new(days, after, days > r.DocumentAfterDays, away, team, limit > 0 && away > 0 && (away + 1) * 100 > limit * team));
    }

    /// <summary>Only numbers: who they are, the manager sees in the calendar. The team counts the employee too.</summary>
    private async Task<(int Away, int Team)> AlsoAwayAsync(EmployeeInfo employee, DateOnly from, DateOnly to, CancellationToken ct)
    {
        if (employee.ManagerId is not { } manager)
            return (0, 1);
        var team = (await employees.TeamAsync(manager, ct)).Where(id => id != employee.Id).ToList();
        return (await db.Set<LeaveRequest>().Where(r => team.Contains(r.EmploymentId) && r.State == LeaveState.Approved && r.From <= to && r.To >= from)
            .Select(r => r.EmploymentId).Distinct().CountAsync(ct), team.Count + 1);
    }

    private async Task<WorkflowSubmission> Prepare(LeaveRequest leave, LeaveBody body, EmployeeInfo employee, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(body.Reason) || body.Reason.Length > 1000)
            throw new DomainException("time.reason", "Write a reason, up to 1000 characters.");
        await rules.HoldAsync(employee.Id, ct);
        var (type, preview) = await Check(body, employee, leave.Id, ct);
        if (preview.NeedsDocument && body.DocumentId is null)
            throw new DomainException("leave.document", $"A leave of more than {type.Rules.DocumentAfterDays} days needs a document.");
        if (body.DocumentId is { } document
            && !await db.Set<LeaveDocument>().AnyAsync(d => d.Id == document && (d.AddedBy == user.UserId || leave.DocumentId == document), ct))
            throw new NotFoundException("Document");
        var standIn = body.More?.StandInId is { } other
            ? other == employee.Id ? throw new DomainException("leave.stand_in", "Choose somebody else to stand in.")
                : (await employees.NamesAsync([other], ct)).GetValueOrDefault(other) ?? throw new NotFoundException("Employee") : null;
        leave.Set(body, preview.Days);
        return new WorkflowSubmission(LeaveRules.RequestType, employee.FullName, leave.Id, employee.Id,
            JsonSerializer.Serialize(new LeavePayload(type.Id, type.Rules.Name, type.Rules.NameBn, type.Rules.IsPaid, body.From, body.To, body.IsHalfDay,
                preview.Days, preview.BalanceAfter, leave.Reason, leave.DocumentId, preview.AlsoAway, leave.More, standIn, preview.TeamSize, preview.IsMany), JsonSerializerOptions.Web),
            employee.ManagerId, null, null, employee.DepartmentId, new Dictionary<string, string>
            {
                ["days"] = preview.Days.ToString(CultureInfo.InvariantCulture), ["leaveType"] = type.Code, ["isPaid"] = type.Rules.IsPaid ? "yes" : "no", ["manyAway"] = preview.IsMany ? "yes" : "no",
            });
    }

    private async Task<WorkflowSubmission> Prepare(EncashBody body, CancellationToken ct)
    {
        if (body.Note?.Length > 200)
            throw new DomainException("time.reason", "Write a reason, up to 1000 characters.");
        var employee = await SubjectAsync(body.EmploymentId, ct);
        await rules.HoldAsync(employee.Id, ct);
        var (type, year) = (await rules.TypeAsync(body.LeaveTypeId, ct), calendar.Today.Year);
        var waiting = (await WaitingAsync([employee.Id], year, null, ct)).Where(w => w.LeaveTypeId == type.Id).Sum(w => w.Days);
        var after = await rules.CheckEncashAsync(employee.Id, type, year, body.Days, waiting, ct);
        return new WorkflowSubmission(LeaveRules.EncashType, employee.FullName, employee.Id, employee.Id,
            JsonSerializer.Serialize(new EncashPayload(type.Id, type.Rules.Name, type.Rules.NameBn, year, body.Days, after, body.Note?.Trim()), JsonSerializerOptions.Web),
            employee.ManagerId, null, null, employee.DepartmentId,
            new Dictionary<string, string> { ["days"] = body.Days.ToString(CultureInfo.InvariantCulture), ["leaveType"] = type.Code });
    }

    private void GiveBack(LeaveRequest leave, decimal days) =>
        db.Add(new LeaveEntry(leave.EmploymentId, leave.LeaveTypeId, leave.From.Year, LeaveEntryKind.GivenBack, days, calendar.Now, leave.Id));

    /// <summary>Asked for, and not decided yet.</summary>
    private async Task<List<LeaveRequest>> WaitingAsync(IReadOnlyCollection<Guid> employmentIds, int year, Guid? except, CancellationToken ct)
    {
        var open = await db.Set<LeaveRequest>().AsNoTracking().Where(r => employmentIds.Contains(r.EmploymentId) && r.State == LeaveState.Submitted
            && r.From.Year == year && r.Id != except).ToListAsync(ct);
        var statuses = await workflow.StatusesAsync(open.Select(r => r.RequestId).ToList(), ct);
        return open.Where(r => statuses[r.RequestId] is RequestStatus.Pending or RequestStatus.Returned).ToList();
    }

    private async Task<LeaveRequest> Load(Guid id, CancellationToken ct)
    {
        var leave = await db.Set<LeaveRequest>().SingleOrDefaultAsync(r => r.Id == id, ct);
        return leave is not null && (leave.EmploymentId == user.EmploymentId || (await employees.HrScopeAsync(ct)).Has(leave.EmploymentId)) ? leave : throw new NotFoundException("Leave");
    }
}

/// <summary>Gives new people and new months their days, and forgets documents that no request uses.</summary>
internal sealed class LeaveGrants(HrmsDbContext db, LeaveService leave, BusinessCalendar calendar) : IBackgroundWork
{
    public async Task RunAsync(CancellationToken ct)
    {
        await leave.OpenYearAsync(calendar.Today.Year, ct);
        if (calendar.Today.Month == 12) // so that leave in January can be asked for
            await leave.OpenYearAsync(calendar.Today.Year + 1, ct);
        var old = calendar.Now.AddDays(-1);
        await db.Set<LeaveDocument>().Where(d => d.AddedAt < old && !db.Set<LeaveRequest>().Any(r => r.DocumentId == d.Id)).ExecuteDeleteAsync(ct);
    }
}
