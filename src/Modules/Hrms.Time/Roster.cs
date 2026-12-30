using System.Globalization;
using System.Text.Json;
using Hrms.Contracts;
using Hrms.Platform;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;

namespace Hrms.Time;

/// <summary>How many people of a department a shift needs. Without a day of the week it holds for each day on which the shift is planned at all.</summary>
public sealed record StaffNeed(Guid DepartmentId, Guid ShiftId, DayOfWeek? Day, int People);

/// <param name="MinRestHours">Between the end of one shift and the start of the next one. Zero: not watched.</param>
/// <param name="MaxDaysInRow">Zero: not watched.</param>
/// <param name="TeamAwayPercent">From this part of a team on, leave shows a warning. Zero: never.</param>
/// <param name="CompHalfHours">So many hours on a free day earn half a day off.</param>
/// <param name="CompFullHours">So many hours earn a whole one.</param>
public sealed record RosterRules(int MinRestHours = 10, int MaxDaysInRow = 6, int TeamAwayPercent = 30, bool AllowsSwap = true, bool GivesComp = true, int CompHalfHours = 3, int CompFullHours = 6, List<StaffNeed>? Needs = null)
{
    public RosterRules Checked()
    {
        if (MinRestHours is < 0 or > 24 || MaxDaysInRow is < 0 or > 31 || TeamAwayPercent is < 0 or > 100 || CompHalfHours is < 1 or > 24 || CompFullHours is < 1 or > 24 || CompFullHours < CompHalfHours
            || Needs is { Count: > 500 } || (Needs ?? []).Any(n => n.People is < 1 or > 10_000) || (Needs ?? []).DistinctBy(n => (n.DepartmentId, n.ShiftId, n.Day)).Count() != (Needs ?? []).Count)
            throw new DomainException("roster.rules", "One of the numbers is outside what is possible, or a line stands there twice.");
        return this;
    }

    public decimal CompFor(int workedMinutes) => workedMinutes >= CompFullHours * 60 ? 1 : workedMinutes >= CompHalfHours * 60 ? 0.5m : 0;
}

public enum RosterProblem { Rest, InRow, TooFew, Away }

/// <param name="Value">Hours of rest, days in a row, or how many are planned.</param>
/// <param name="Limit">What the rules ask for.</param>
public sealed record RosterWarning(RosterProblem Kind, DateOnly Date, string? Employee, string? Department, string? Shift, int Value, int Limit);

/// <summary>Two people exchange what is planned for them on one day, or on two days.</summary>
public sealed class ShiftSwap(Guid askerId, Guid partnerId, DateOnly date, DateOnly otherDate) : TenantEntity
{
    public Guid AskerId { get; private set; } = askerId;
    public Guid PartnerId { get; private set; } = partnerId;
    public DateOnly Date { get; private set; } = date;
    public DateOnly OtherDate { get; private set; } = otherDate;
    public string? Note { get; internal set; }
    /// <summary>What the colleague said. Null: nothing yet.</summary>
    public bool? IsAgreed { get; internal set; }
    public bool IsTakenBack { get; internal set; }
    public Guid? RequestId { get; internal set; }
}

/// <summary>A day off for work on a free day.</summary>
public sealed class CompClaim(Guid employmentId, DateOnly date) : TenantEntity
{
    public Guid EmploymentId { get; private set; } = employmentId;
    public DateOnly Date { get; private set; } = date;
    public Guid RequestId { get; internal set; }
    public decimal? ApprovedDays { get; internal set; }
}

public sealed record SwapBody(Guid PartnerId, DateOnly Date, DateOnly? OtherDate, string? Note);
public sealed record SwapDay(DateOnly Date, Guid? AskerShiftId, string? AskerShift, Guid? PartnerShiftId, string? PartnerShift);
public sealed record SwapPayload(Guid PartnerId, string Partner, List<SwapDay> Days, string? Note, List<RosterWarning> Warnings);
public sealed record CompBody(Guid? EmploymentId, DateOnly Date, string? Reason);
public sealed record CompPayload(DateOnly Date, string? Holiday, DateTime? In, DateTime? Out, int Worked, decimal Days, string Reason);

/// <summary>What is planned for people, whether it keeps to the rules, and how two of them exchange it.</summary>
public sealed class RosterService(
    HrmsDbContext db, ICurrentUser user, BusinessCalendar calendar, IEmployeeDirectory employees, IWorkflowService workflow, INotifications notifications, Months months, LeaveService leaves, AttendanceService attendance) : IApprovedChangeHandler
{
    public const string SwapType = "attendance.swap";
    public const string CompType = "attendance.comp";
    public const string CompLeave = "COMP";
    private const string Page = "/attendance?tab=swaps";

    public bool IsShort(string transactionType) => transactionType == CompType;
    public bool Handles(string transactionType) => transactionType is SwapType or CompType;
    public IReadOnlyList<WorkflowFact> Facts(string transactionType) => transactionType == CompType ? [new("days", true)] : [];
    public Task ApplyAsync(WorkflowRequestInfo request, CancellationToken ct) => request.TransactionType == SwapType ? ApplySwapAsync(request, ct) : ApplyCompAsync(request, ct);

    public async Task<RosterRules> RulesAsync(CancellationToken ct) => (await db.Set<TimeSettings>().AsNoTracking().SingleAsync(ct)).Roster;

    /// <summary>The shift of each of these people on each day. Null is a day off, and so is a holiday, unless the roster says otherwise.</summary>
    public async Task<Dictionary<(Guid Who, DateOnly On), Guid?>> PlanAsync(IReadOnlyCollection<Guid> ids, DateOnly from, DateOnly to, CancellationToken ct)
    {
        var settings = await db.Set<TimeSettings>().AsNoTracking().SingleAsync(ct);
        var planned = (await db.Set<RosterDay>().AsNoTracking().Where(r => ids.Contains(r.EmploymentId) && r.Date >= from && r.Date <= to).ToListAsync(ct)).ToDictionary(r => (r.EmploymentId, r.Date), r => r.ShiftId);
        var usual = (await db.Set<ShiftAssignment>().AsNoTracking().Where(a => ids.Contains(a.EmploymentId) && a.From <= to).OrderByDescending(a => a.From).ToListAsync(ct)).ToLookup(a => a.EmploymentId);
        var holidays = (await db.Set<Holiday>().Where(h => h.Date >= from && h.Date <= to).Select(h => h.Date).ToListAsync(ct)).ToHashSet();
        var plan = new Dictionary<(Guid, DateOnly), Guid?>();
        foreach (var id in ids)
        {
            for (var day = from; day <= to; day = day.AddDays(1))
                plan[(id, day)] = planned.TryGetValue((id, day), out var shift) ? shift : settings.WeeklyOff.Contains(day.DayOfWeek) || holidays.Contains(day) ? null
                    : usual[id].FirstOrDefault(a => a.From <= day)?.ShiftId ?? settings.DefaultShiftId;
        }
        return plan;
    }

    /// <summary>Too little rest and too many days in a row, for one person. The plan must begin before the first day that is asked about.</summary>
    public static IEnumerable<(RosterProblem Kind, DateOnly Date, int Value)> Check(IReadOnlyDictionary<DateOnly, Guid?> plan, IReadOnlyDictionary<Guid, Shift> shifts, RosterRules rules, DateOnly from, DateOnly to)
    {
        var (row, before) = (0, (DateTime?)null);
        foreach (var (day, shiftId) in plan.OrderBy(p => p.Key))
        {
            if (shiftId is not { } id)
            {
                row = 0;
                continue;
            }
            row++;
            var (start, end) = shifts[id].On(day);
            if (day >= from && day <= to)
            {
                if (rules.MinRestHours > 0 && before is { } e && start - e < TimeSpan.FromHours(rules.MinRestHours))
                    yield return (RosterProblem.Rest, day, Math.Max(0, (int)(start - e).TotalHours));
                if (rules.MaxDaysInRow > 0 && row > rules.MaxDaysInRow)
                    yield return (RosterProblem.InRow, day, row);
            }
            before = end;
        }
    }

    public async Task<List<RosterWarning>> WarningsAsync(DateOnly from, DateOnly to, CancellationToken ct)
    {
        if (to.DayNumber - from.DayNumber is < 0 or > 31)
            throw new DomainException("time.range", "Choose up to 31 days.");
        var rules = await RulesAsync(ct);
        var seen = (await employees.VisibleBetweenAsync(from, to, null, 0, int.MaxValue, ct)).Items;
        var hr = await employees.HrScopeAsync(ct);
        seen = seen.Where(p => hr.Has(p.Id) || (p.ManagerId is { } m && m == user.EmploymentId)).ToList();
        var bangla = user.Language == "bn";
        var shifts = await db.Set<Shift>().AsNoTracking().ToDictionaryAsync(s => s.Id, ct);
        string ShiftName(Guid id) => bangla ? shifts[id].NameBn ?? shifts[id].Name : shifts[id].Name;
        var departments = seen.Select(p => p.DepartmentId).ToHashSet();
        var needs = (rules.Needs ?? []).Where(n => departments.Contains(n.DepartmentId) && shifts.ContainsKey(n.ShiftId)).ToList();
        // Whether enough are there counts the whole department, not only the team of one manager.
        var all = needs.Count == 0 ? seen : (await employees.EveryoneAsync(ct)).Where(p => departments.Contains(p.DepartmentId)).Concat(seen).DistinctBy(p => p.Id).ToList();
        var ids = all.Select(p => p.Id).ToList();
        var plan = await PlanAsync(ids, from.AddDays(-Math.Max(1, rules.MaxDaysInRow)), to, ct);
        var away = (await db.Set<LeaveRequest>().Where(r => ids.Contains(r.EmploymentId) && r.State == LeaveState.Approved && !r.IsHalfDay && r.From <= to && r.To >= from).Select(r => new { r.EmploymentId, r.From, r.To }).ToListAsync(ct))
            .ToLookup(r => r.EmploymentId);
        var planned = (await db.Set<RosterDay>().AsNoTracking().Where(r => ids.Contains(r.EmploymentId) && r.Date >= from && r.Date <= to && r.ShiftId != null).Select(r => new { r.EmploymentId, r.Date }).ToListAsync(ct)).ToLookup(r => r.EmploymentId, r => r.Date);
        var result = new List<RosterWarning>();
        var byPerson = plan.ToLookup(p => p.Key.Who);
        foreach (var person in seen)
        {
            var own = byPerson[person.Id].Where(p => p.Key.On >= person.HireDate && (person.LastDay is null || p.Key.On <= person.LastDay)).ToDictionary(p => p.Key.On, p => away[person.Id].Any(a => a.From <= p.Key.On && a.To >= p.Key.On) ? null : p.Value);
            result.AddRange(Check(own, shifts, rules, from, to).Select(x => new RosterWarning(x.Kind, x.Date, person.FullName, person.Department, null, x.Value, x.Kind == RosterProblem.Rest ? rules.MinRestHours : rules.MaxDaysInRow)));
            result.AddRange(planned[person.Id].Where(d => away[person.Id].Any(a => a.From <= d && a.To >= d)).Select(d => new RosterWarning(RosterProblem.Away, d, person.FullName, person.Department, null, 0, 0)));
        }
        foreach (var need in needs)
        {
            var people = all.Where(p => p.DepartmentId == need.DepartmentId).ToList();
            for (var day = from; day <= to; day = day.AddDays(1))
            {
                var on = people.Count(p => p.HireDate <= day && (p.LastDay is null || p.LastDay >= day) && plan[(p.Id, day)] == need.ShiftId && !away[p.Id].Any(a => a.From <= day && a.To >= day));
                if (on < need.People && (need.Day is { } wanted ? wanted == day.DayOfWeek : on > 0))
                    result.Add(new(RosterProblem.TooFew, day, null, people.FirstOrDefault()?.Department, ShiftName(need.ShiftId), on, need.People));
            }
        }
        return result.OrderBy(w => w.Date).ThenBy(w => w.Kind).ThenBy(w => w.Employee).ToList();
    }

    /// <summary>People of the same department, and what is planned for them on that day.</summary>
    public async Task<object> ColleaguesAsync(DateOnly date, DateOnly otherDate, CancellationToken ct)
    {
        var me = await leaves.SubjectAsync(null, ct);
        var people = (await employees.EveryoneAsync(ct)).Where(p => p.DepartmentId == me.DepartmentId).ToList();
        var (names, first, second) = (await NamesAsync(ct), await PlanAsync(people.Select(p => p.Id).ToList(), date, date, ct), await PlanAsync(people.Select(p => p.Id).ToList(), otherDate, otherDate, ct));
        return people.OrderByDescending(p => p.Id == me.Id).ThenBy(p => p.FullName).Select(p => new { p.Id, p.FullName, IsMe = p.Id == me.Id, Shift = Name(first[(p.Id, date)]), OtherShift = Name(second[(p.Id, otherDate)]) }).ToList();

        string? Name(Guid? id) => id is { } x ? names[x] : null;
    }

    public async Task<Guid> AskAsync(SwapBody body, CancellationToken ct)
    {
        var me = await leaves.SubjectAsync(null, ct);
        var other = body.OtherDate ?? body.Date;
        if (!(await RulesAsync(ct)).AllowsSwap)
            throw new DomainException("roster.no_swap", "Shifts are not exchanged in this company.");
        if (body.Date < calendar.Today || other < calendar.Today || body.Date > calendar.Today.AddMonths(3) || other > calendar.Today.AddMonths(3) || body.PartnerId == me.Id)
            throw new DomainException("roster.swap", "Choose a colleague, and days from today until three months from now.");
        if ((await employees.EveryoneAsync(ct)).FirstOrDefault(p => p.Id == body.PartnerId) is not { } partner || partner.DepartmentId != me.DepartmentId)
            throw new NotFoundException("Employee");
        await DaysAsync(me.Id, body.PartnerId, body.Date, other, ct);
        var swap = new ShiftSwap(me.Id, body.PartnerId, body.Date, other) { Note = TimeModule.Optional(body.Note) };
        db.Add(swap);
        await notifications.SendAsync(new("SwapAsked", "", me.FullName, Page), [body.PartnerId], ct);
        await db.SaveChangesAsync(ct);
        return swap.Id;
    }

    /// <summary>The colleague says yes, and then the manager of the one who asked decides.</summary>
    public async Task AnswerAsync(Guid id, bool isYes, CancellationToken ct)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await db.HoldAsync($"swap:{id}", ct);
        var swap = await db.Set<ShiftSwap>().SingleOrDefaultAsync(s => s.Id == id && s.PartnerId == user.EmploymentId, ct) ?? throw new NotFoundException("Swap");
        if (swap.IsAgreed is not null || swap.IsTakenBack)
            throw new ConflictException("This was answered or taken back already.");
        swap.IsAgreed = isYes;
        if (isYes)
        {
            if (swap.Date < calendar.Today || swap.OtherDate < calendar.Today)
                throw new DomainException("roster.swap", "Choose a colleague, and days from today until three months from now.");
            var everyone = await employees.EveryoneAsync(ct);
            var (asker, partner) = (everyone.FirstOrDefault(p => p.Id == swap.AskerId), everyone.FirstOrDefault(p => p.Id == swap.PartnerId));
            if (asker is null || partner is null)
                throw new NotFoundException("Employee");
            var days = await DaysAsync(asker.Id, partner.Id, swap.Date, swap.OtherDate, ct);
            var payload = new SwapPayload(partner.Id, partner.FullName, days, swap.Note, await AfterSwapAsync(asker, partner, days, ct));
            swap.RequestId = await workflow.SubmitAsync(new WorkflowSubmission(SwapType, asker.FullName, swap.Id, asker.Id, JsonSerializer.Serialize(payload, JsonSerializerOptions.Web), asker.ManagerId, null, null, asker.DepartmentId), ct);
        }
        else
            await notifications.SendAsync(new("SwapDeclined", "", user.DisplayName, Page), [swap.AskerId], ct);
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
    }

    public async Task TakeBackAsync(Guid id, CancellationToken ct)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await db.HoldAsync($"swap:{id}", ct);
        var swap = await db.Set<ShiftSwap>().SingleOrDefaultAsync(s => s.Id == id && s.AskerId == user.EmploymentId, ct) ?? throw new NotFoundException("Swap");
        if (swap.IsTakenBack || swap.IsAgreed == false)
            throw new ConflictException("This was answered or taken back already.");
        if (swap.RequestId is { } request)
            await workflow.WithdrawAsync(request, null, ct);
        swap.IsTakenBack = true;
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
    }

    public async Task<object> MineAsync(CancellationToken ct)
    {
        var me = user.EmploymentId ?? throw new ForbiddenException("Only an employee can do this.");
        var since = calendar.Today.AddMonths(-3);
        var swaps = await db.Set<ShiftSwap>().AsNoTracking().Where(s => (s.AskerId == me || s.PartnerId == me) && s.Date >= since).OrderByDescending(s => s.Date).ToListAsync(ct);
        var people = await employees.NamesAsync(swaps.SelectMany(s => new[] { s.AskerId, s.PartnerId }).Distinct().ToList(), ct);
        var states = await workflow.StatusesAsync(swaps.Select(s => s.RequestId).OfType<Guid>().ToList(), ct);
        return new
        {
            IsOn = (await RulesAsync(ct)).AllowsSwap,
            Items = swaps.Select(s => new
            {
                s.Id, IsMine = s.AskerId == me, With = people.GetValueOrDefault(s.AskerId == me ? s.PartnerId : s.AskerId), s.Date, s.OtherDate, s.Note,
                State = s.IsTakenBack ? "Withdrawn" : s.IsAgreed switch { null => "Asked", false => "Declined", _ => states.GetValueOrDefault(s.RequestId!.Value).ToString() },
            }),
        };
    }

    private async Task ApplySwapAsync(WorkflowRequestInfo request, CancellationToken ct)
    {
        var payload = JsonSerializer.Deserialize<SwapPayload>(request.PayloadJson, JsonSerializerOptions.Web)!;
        var swap = await db.Set<ShiftSwap>().SingleAsync(s => s.Id == request.SubjectId, ct);
        var now = await DaysAsync(swap.AskerId, swap.PartnerId, swap.Date, swap.OtherDate, ct);
        if (!now.Select(d => (d.Date, d.AskerShiftId, d.PartnerShiftId)).SequenceEqual(payload.Days.Select(d => (d.Date, d.AskerShiftId, d.PartnerShiftId))))
            throw new DomainException("roster.swap_changed", "The roster changed since this was asked for. Reject it, so that they can ask again.");
        var dates = now.Select(d => d.Date).ToList();
        var have = (await db.Set<RosterDay>().Where(r => (r.EmploymentId == swap.AskerId || r.EmploymentId == swap.PartnerId) && dates.Contains(r.Date)).ToListAsync(ct)).ToDictionary(r => (r.EmploymentId, r.Date));
        foreach (var day in now)
        {
            Set(swap.AskerId, day.Date, day.PartnerShiftId);
            Set(swap.PartnerId, day.Date, day.AskerShiftId);
        }
        await notifications.SendAsync(new("SwapDone", "", (await employees.NamesAsync([swap.AskerId], ct)).GetValueOrDefault(swap.AskerId, ""), Page), [swap.PartnerId], ct);

        void Set(Guid who, DateOnly on, Guid? shift)
        {
            if (have.TryGetValue((who, on), out var old))
                old.ShiftId = shift;
            else
                db.Add(new RosterDay(who, on, shift));
        }
    }

    private async Task<List<SwapDay>> DaysAsync(Guid asker, Guid partner, DateOnly date, DateOnly other, CancellationToken ct)
    {
        var (from, to) = (date < other ? date : other, date < other ? other : date);
        await months.RequireOpenAsync(from, to, ct);
        var (plan, names) = (await PlanAsync([asker, partner], from, to, ct), await NamesAsync(ct));
        var days = new[] { date, other }.Distinct().Select(d => new SwapDay(d, plan[(asker, d)], Name(plan[(asker, d)]), plan[(partner, d)], Name(plan[(partner, d)]))).ToList();
        if (days.All(d => d.AskerShiftId == d.PartnerShiftId))
            throw new DomainException("roster.swap_same", "Both have the same plan on these days, so there is nothing to exchange.");
        if (await db.Set<LeaveRequest>().AnyAsync(r => (r.EmploymentId == asker || r.EmploymentId == partner) && r.State == LeaveState.Approved && ((r.From <= date && r.To >= date) || (r.From <= other && r.To >= other)), ct))
            throw new DomainException("roster.swap_leave", "One of you is on leave on these days.");
        return days;

        string? Name(Guid? id) => id is { } x ? names[x] : null;
    }

    /// <summary>What the manager should know: whether somebody would have too little rest.</summary>
    private async Task<List<RosterWarning>> AfterSwapAsync(EmployeeInfo asker, EmployeeInfo partner, List<SwapDay> days, CancellationToken ct)
    {
        var (rules, shifts) = (await RulesAsync(ct), await db.Set<Shift>().AsNoTracking().ToDictionaryAsync(s => s.Id, ct));
        var (from, to) = (days.Min(d => d.Date), days.Max(d => d.Date).AddDays(Math.Max(1, rules.MaxDaysInRow)));
        var plan = await PlanAsync([asker.Id, partner.Id], from.AddDays(-Math.Max(1, rules.MaxDaysInRow)), to, ct);
        foreach (var d in days)
            (plan[(asker.Id, d.Date)], plan[(partner.Id, d.Date)]) = (d.PartnerShiftId, d.AskerShiftId);
        return new[] { asker, partner }.SelectMany(p => Check(plan.Where(x => x.Key.Who == p.Id).ToDictionary(x => x.Key.On, x => x.Value), shifts, rules, from, to)
            .Select(x => new RosterWarning(x.Kind, x.Date, p.FullName, null, null, x.Value, x.Kind == RosterProblem.Rest ? rules.MinRestHours : rules.MaxDaysInRow))).ToList();
    }

    private async Task<Dictionary<Guid, string>> NamesAsync(CancellationToken ct) => (await db.Set<Shift>().AsNoTracking().ToListAsync(ct)).ToDictionary(s => s.Id, s => user.Language == "bn" ? s.NameBn ?? s.Name : s.Name);

    /// <summary>A day off for a free day on which somebody worked. For the same work there is either this or overtime.</summary>
    public async Task<Guid> ClaimCompAsync(CompBody body, CancellationToken ct)
    {
        var (employee, submission) = await PrepareCompAsync(body, ct);
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await db.HoldAsync($"overtime:{employee.Id}", ct);
        var claim = await db.Set<CompClaim>().SingleOrDefaultAsync(c => c.EmploymentId == employee.Id && c.Date == body.Date, ct);
        if (claim is null)
            db.Add(claim = new CompClaim(employee.Id, body.Date));
        else if (claim.ApprovedDays is not null || (await workflow.StatusesAsync([claim.RequestId], ct))[claim.RequestId] is RequestStatus.Pending or RequestStatus.Returned)
            throw new DomainException("roster.comp_open", "A day off for this day was already asked for.");
        if (await db.Set<OvertimeClaim>().SingleOrDefaultAsync(c => c.EmploymentId == employee.Id && c.Date == body.Date, ct) is { } overtime
            && (overtime.ApprovedMinutes is not null || (await workflow.StatusesAsync([overtime.RequestId], ct))[overtime.RequestId] is RequestStatus.Pending or RequestStatus.Returned))
            throw new DomainException("roster.comp_overtime", "For this day overtime was asked for. It is paid or given as a day off, not both.");
        claim.RequestId = await workflow.SubmitAsync(submission with { SubjectId = claim.Id }, ct);
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return claim.RequestId;
    }

    public async Task ReClaimCompAsync(Guid requestId, CompBody body, CancellationToken ct)
    {
        var claim = await db.Set<CompClaim>().SingleOrDefaultAsync(c => c.RequestId == requestId, ct) ?? throw new NotFoundException("Request");
        var (_, submission) = await PrepareCompAsync(body with { EmploymentId = claim.EmploymentId, Date = claim.Date }, ct);
        await workflow.ResubmitAsync(requestId, submission with { SubjectId = claim.Id }, ct);
    }

    private async Task ApplyCompAsync(WorkflowRequestInfo request, CancellationToken ct)
    {
        var claim = await db.Set<CompClaim>().SingleAsync(c => c.Id == request.SubjectId, ct);
        var payload = JsonSerializer.Deserialize<CompPayload>(request.PayloadJson, JsonSerializerOptions.Web)!;
        await months.RequireOpenAsync(claim.Date, claim.Date, ct);
        claim.ApprovedDays = payload.Days;
        db.Add(new LeaveEntry(claim.EmploymentId, (await CompTypeAsync(ct)).Id, claim.Date.Year, LeaveEntryKind.Adjustment, payload.Days, calendar.Now, null, claim.Date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)));
    }

    private async Task<LeaveType> CompTypeAsync(CancellationToken ct) => await db.Set<LeaveType>().AsNoTracking().SingleOrDefaultAsync(t => t.Code == CompLeave, ct) is { IsLimited: true, Rules.IsActive: true } type ? type
        : throw new DomainException("roster.no_comp", "Days off for work on free days are not given in this company.");

    private async Task<(EmployeeInfo, WorkflowSubmission)> PrepareCompAsync(CompBody body, CancellationToken ct)
    {
        var rules = await RulesAsync(ct);
        if (!rules.GivesComp)
            throw new DomainException("roster.no_comp", "Days off for work on free days are not given in this company.");
        await CompTypeAsync(ct);
        var employee = await leaves.SubjectAsync(body.EmploymentId, ct);
        if (body.Reason?.Trim() is not { Length: > 0 and <= 1000 } reason)
            throw new DomainException("time.reason", "Write a reason, up to 1000 characters.");
        await months.RequireOpenAsync(body.Date, body.Date, ct);
        var day = (await attendance.DaysAsync([employee], body.Date, body.Date, ct))[employee.Id].SingleOrDefault() ?? throw new DomainException("time.not_judged", "Attendance is not kept for this day.");
        var days = day.Status is DayStatus.Holiday or DayStatus.WeeklyOff ? rules.CompFor(day.WorkedMinutes) : 0;
        if (days == 0)
            throw new DomainException("roster.comp", $"A day off is earned with at least {rules.CompHalfHours} hours of work on a free day.");
        return (employee, new WorkflowSubmission(CompType, employee.FullName, employee.Id, employee.Id,
            JsonSerializer.Serialize(new CompPayload(body.Date, day.Holiday, day.In, day.Out, day.WorkedMinutes, days, reason), JsonSerializerOptions.Web), employee.ManagerId, null, null, employee.DepartmentId,
            new Dictionary<string, string> { ["days"] = days.ToString(CultureInfo.InvariantCulture) }));
    }
}

/// <summary>Colleagues who ask to exchange a shift wait for an answer until that day.</summary>
internal sealed class AskedSwaps(HrmsDbContext db, ICurrentUser user, IEmployeeDirectory employees) : IOpenMatters
{
    public async Task<IReadOnlyList<Matter>> MattersAsync(DateOnly until, CancellationToken ct)
    {
        if (user.EmploymentId is not { } me)
            return [];
        var asked = await db.Set<ShiftSwap>().AsNoTracking().Where(s => s.PartnerId == me && s.IsAgreed == null && !s.IsTakenBack && s.Date <= until).ToListAsync(ct);
        var names = await employees.NamesAsync(asked.Select(s => s.AskerId).Distinct().ToList(), ct);
        return asked.Select(s => new Matter("Swap", names.GetValueOrDefault(s.AskerId, ""), null, null, s.Date, "/attendance?tab=swaps")).ToList();
    }
}

internal static class RosterEndpoints
{
    private sealed record AnswerBody(bool IsYes);

    public static void MapSwaps(this RouteGroupBuilder attendance)
    {
        attendance.MapGet("/roster/warnings", (DateOnly from, DateOnly to, RosterService service, CancellationToken ct) => service.WarningsAsync(from, to, ct));
        attendance.MapGet("/swaps", (RosterService service, CancellationToken ct) => service.MineAsync(ct));
        attendance.MapGet("/swaps/colleagues", (DateOnly date, RosterService service, CancellationToken ct, DateOnly? otherDate = null) => service.ColleaguesAsync(date, otherDate ?? date, ct));
        attendance.MapPost("/swaps", async (SwapBody body, RosterService service, CancellationToken ct) => Results.Json(new { Id = await service.AskAsync(body, ct) }, statusCode: StatusCodes.Status201Created));
        attendance.MapPost("/swaps/{id:guid}/answer", async (Guid id, AnswerBody body, RosterService service, CancellationToken ct) =>
        {
            await service.AnswerAsync(id, body.IsYes, ct);
            return new { Id = id };
        });
        attendance.MapPost("/swaps/{id:guid}/take-back", async (Guid id, RosterService service, CancellationToken ct) =>
        {
            await service.TakeBackAsync(id, ct);
            return new { Id = id };
        });
        attendance.MapPost("/comp", async (CompBody body, RosterService service, CancellationToken ct) => Results.Accepted(value: new { RequestId = await service.ClaimCompAsync(body, ct) }));
        attendance.MapPut("/comp/{requestId:guid}", async (Guid requestId, CompBody body, RosterService service, CancellationToken ct) =>
        {
            await service.ReClaimCompAsync(requestId, body, ct);
            return new { Id = requestId };
        });
    }
}
