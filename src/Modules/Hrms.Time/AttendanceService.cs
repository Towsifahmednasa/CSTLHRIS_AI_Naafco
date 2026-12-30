using System.Globalization;
using System.Text.Json;
using Hrms.Contracts;
using Hrms.Platform;
using Microsoft.EntityFrameworkCore;

namespace Hrms.Time;

/// <param name="OvertimeMinutes">What the clock says.</param>
/// <param name="CountedOvertime">What counts, which can need an approval.</param>
public sealed record AttendanceDay(
    DateOnly Date, DayStatus Status, string? Shift, TimeOnly? ShiftStart, TimeOnly? ShiftEnd, DateTime? In, DateTime? Out, bool IsCorrected, string? Holiday, string? LeaveType,
    decimal Leave, bool IsLeavePaid, int WorkedMinutes, int LateMinutes, int EarlyMinutes, int OvertimeMinutes, int CountedOvertime);

/// <param name="WorkDays">Days on which the employee had to work.</param>
/// <param name="FreeDaysWorked">Weekly days off and holidays on which they worked all the same.</param>
public sealed record AttendanceTotals(
    int WorkDays, decimal Present, int Late, int LateMinutes, int EarlyOut, decimal Absent, decimal PaidLeave, decimal UnpaidLeave, int MissingPunch, int FreeDaysWorked,
    int WorkedMinutes, int OvertimeMinutes, int CountedOvertime)
{
    public static AttendanceTotals Of(IReadOnlyCollection<AttendanceDay> days) => new(
        days.Count(d => !IsFree(d) && d.Status is not (DayStatus.Upcoming or DayStatus.Working)),
        days.Where(d => d.Status == DayStatus.Present).Sum(d => 1 - d.Leave), days.Count(d => d.LateMinutes > 0), days.Sum(d => d.LateMinutes), days.Count(d => d.EarlyMinutes > 0),
        days.Where(d => d.Status == DayStatus.Absent).Sum(d => 1 - d.Leave),
        days.Where(d => d.IsLeavePaid && !IsFree(d)).Sum(d => d.Leave), days.Where(d => !d.IsLeavePaid && !IsFree(d)).Sum(d => d.Leave),
        days.Count(d => d.Status == DayStatus.MissingPunch), days.Count(d => IsFree(d) && d.WorkedMinutes > 0),
        days.Sum(d => d.WorkedMinutes), days.Sum(d => d.OvertimeMinutes), days.Sum(d => d.CountedOvertime));

    /// <summary>A weekend inside ordinary leave uses no leave.</summary>
    private static bool IsFree(AttendanceDay d) => d.Status is DayStatus.Holiday or DayStatus.WeeklyOff;
}

public sealed record CorrectionBody(Guid? EmploymentId, DateOnly Date, TimeOnly In, TimeOnly Out, string? Reason);
public sealed record CorrectionPayload(DateOnly Date, DateTime? OldIn, DateTime? OldOut, DateTime In, DateTime Out, string Reason);
public sealed record OvertimeBody(Guid? EmploymentId, DateOnly Date, int Minutes, string? Reason);
public sealed record OvertimePayload(DateOnly Date, DateTime? In, DateTime? Out, int Worked, int Minutes, string Reason);
public sealed record ImportProblem(int Line, string Text, string Code);
public sealed record ImportResult(int Added, int Repeated, IReadOnlyList<ImportProblem> Problems);

/// <summary>A line of a clock that could be read.</summary>
public sealed record PunchLine(int Line, string Text, string EmployeeNo, DateTimeOffset At);

internal sealed class AttendanceApprovals(HrmsDbContext db, Months months) : IApprovedChangeHandler
{
    public bool IsShort(string transactionType) => true;
    public bool Handles(string transactionType) => transactionType is AttendanceService.CorrectionType or AttendanceService.OvertimeType;

    public IReadOnlyList<WorkflowFact> Facts(string transactionType) => transactionType == AttendanceService.OvertimeType ? [new("minutes", true)] : [];

    public async Task ApplyAsync(WorkflowRequestInfo request, CancellationToken ct)
    {
        if (request.TransactionType == AttendanceService.OvertimeType)
        {
            var claim = await db.Set<OvertimeClaim>().SingleAsync(c => c.Id == request.SubjectId, ct);
            await months.RequireOpenAsync(claim.Date, claim.Date, ct);
            claim.ApprovedMinutes = JsonSerializer.Deserialize<OvertimePayload>(request.PayloadJson, JsonSerializerOptions.Web)!.Minutes;
            return;
        }
        var payload = JsonSerializer.Deserialize<CorrectionPayload>(request.PayloadJson, JsonSerializerOptions.Web)!;
        await months.RequireOpenAsync(payload.Date, payload.Date, ct);
        var day = await db.Set<DayCorrection>().SingleOrDefaultAsync(c => c.EmploymentId == request.SubjectId && c.Date == payload.Date, ct);
        if (day is null)
            db.Add(day = new DayCorrection(request.SubjectId, payload.Date));
        (day.In, day.Out, day.RequestId) = (payload.In, payload.Out, request.Id);
    }
}

public sealed class AttendanceService(
    HrmsDbContext db, ICurrentUser user, BusinessCalendar calendar, IEmployeeDirectory employees, IWorkflowService workflow, LeaveService leaves, Months months)
{
    public const string CorrectionType = "attendance.correction";
    public const string OvertimeType = "attendance.overtime";
    public const int MaxLines = 20_000;

    public async Task<IReadOnlyDictionary<Guid, List<AttendanceDay>>> DaysAsync(IReadOnlyCollection<EmployeeInfo> people, DateOnly from, DateOnly to, CancellationToken ct)
    {
        var ids = people.Select(p => p.Id).ToList();
        var settings = await db.Set<TimeSettings>().AsNoTracking().SingleAsync(ct);
        if (settings.StartsOn is not { } start || start > to)
            return people.ToDictionary(p => p.Id, _ => new List<AttendanceDay>());
        var bangla = user.Language == "bn";
        var shifts = await db.Set<Shift>().AsNoTracking().ToDictionaryAsync(s => s.Id, ct);
        var holidays = await db.Set<Holiday>().Where(h => h.Date >= from && h.Date <= to).ToDictionaryAsync(h => h.Date, h => bangla ? h.NameBn ?? h.Name : h.Name, ct);
        // A day of margin on each side for night shifts.
        var (dayBefore, dayAfter) = (from.AddDays(-1), to.AddDays(1));
        var assigned = (await db.Set<ShiftAssignment>().AsNoTracking().Where(a => ids.Contains(a.EmploymentId) && a.From <= dayAfter).ToListAsync(ct)).ToLookup(a => a.EmploymentId);
        var roster = await db.Set<RosterDay>().AsNoTracking().Where(r => ids.Contains(r.EmploymentId) && r.Date >= dayBefore && r.Date <= dayAfter)
            .ToDictionaryAsync(r => (r.EmploymentId, r.Date), ct);
        var corrections = await db.Set<DayCorrection>().AsNoTracking().Where(c => ids.Contains(c.EmploymentId) && c.Date >= from && c.Date <= to)
            .ToDictionaryAsync(c => (c.EmploymentId, c.Date), ct);
        var overtime = await db.Set<OvertimeClaim>().AsNoTracking().Where(c => ids.Contains(c.EmploymentId) && c.Date >= from && c.Date <= to && c.ApprovedMinutes != null)
            .ToDictionaryAsync(c => (c.EmploymentId, c.Date), c => c.ApprovedMinutes!.Value, ct);
        var types = await db.Set<LeaveType>().AsNoTracking().ToDictionaryAsync(t => t.Id, ct);
        var approved = (await db.Set<LeaveRequest>().AsNoTracking().Where(r => ids.Contains(r.EmploymentId) && r.State == LeaveState.Approved && r.From <= to && r.To >= from)
            .Select(r => new { r.EmploymentId, r.From, r.To, r.IsHalfDay, r.LeaveTypeId }).ToListAsync(ct)).ToLookup(r => r.EmploymentId);
        var (first, last) = (calendar.Moment(dayBefore.ToDateTime(default)), calendar.Moment(to.AddDays(3).ToDateTime(default)));
        var punches = (await db.Set<Punch>().Where(p => ids.Contains(p.EmploymentId) && p.At >= first && p.At < last)
            .Select(p => new { p.EmploymentId, p.At }).ToListAsync(ct)).ToLookup(p => p.EmploymentId, p => calendar.Local(p.At));
        var now = calendar.LocalNow;

        return people.ToDictionary(person => person.Id, person =>
        {
            var own = assigned[person.Id].OrderByDescending(a => a.From).ToList();
            Shift ShiftOn(DateOnly date) => shifts[roster.GetValueOrDefault((person.Id, date))?.ShiftId ?? own.FirstOrDefault(a => a.From <= date)?.ShiftId ?? settings.DefaultShiftId];
            // Each day takes the punches from shortly before its shift until shortly before the next one, so none is lost or counted twice.
            DateTime Opens(DateOnly date) => DayRules.Opens(ShiftOn(date).On(date).Start, ShiftOn(date.AddDays(-1)).On(date.AddDays(-1)).End);
            var times = punches[person.Id].ToList();
            var result = new List<AttendanceDay>();
            var end = person.LastDay is { } leaving && leaving < to ? leaving : to;
            for (var date = new[] { from, person.HireDate, start }.Max(); date <= end; date = date.AddDays(1))
            {
                var shift = ShiftOn(date);
                var isOff = roster.TryGetValue((person.Id, date), out var planned) ? planned.ShiftId is null : settings.WeeklyOff.Contains(date.DayOfWeek);
                var corrected = corrections.GetValueOrDefault((person.Id, date));
                var (opens, closes) = (Opens(date), Opens(date.AddDays(1)));
                var (arrived, left) = corrected is null ? DayRules.Span(times.Where(t => t >= opens && t < closes).ToList()) : (corrected.In, corrected.Out);
                var leave = approved[person.Id].FirstOrDefault(r => r.From <= date && r.To >= date);
                var type = leave is null ? null : types[leave.LeaveTypeId];
                var share = leave is null ? 0 : leave.IsHalfDay ? 0.5m : 1;
                var day = DayRules.Evaluate(new(date, shift, isOff, holidays.ContainsKey(date), share, type?.Rules.CountsEveryDay ?? false, arrived, left, now));
                var counted = settings.OvertimeNeedsApproval ? Math.Min(day.OvertimeMinutes, overtime.GetValueOrDefault((person.Id, date))) : day.OvertimeMinutes;
                result.Add(new(date, day.Status, isOff ? null : bangla ? shift.NameBn ?? shift.Name : shift.Name, isOff ? null : shift.Start, isOff ? null : shift.End,
                    arrived, left, corrected is not null, holidays.GetValueOrDefault(date), type is null ? null : leaves.Name(type), share, type?.Rules.IsPaid ?? false,
                    day.WorkedMinutes, day.LateMinutes, day.EarlyMinutes, day.OvertimeMinutes, counted));
            }
            return result;
        });
    }

    /// <param name="latitude">Where the browser says it is. Used once to find the site, and not kept.</param>
    public async Task PunchAsync(double? latitude, double? longitude, byte[]? photo, CancellationToken ct)
    {
        var settings = await db.Set<TimeSettings>().AsNoTracking().SingleAsync(ct);
        var allowed = settings.WebPunch;
        if (allowed == WebPunch.Off)
            throw new DomainException("time.no_web_punch", "Clocking in from the browser is switched off.");
        var me = await leaves.SubjectAsync(null, ct);
        Guid? site = null;
        if (allowed == WebPunch.AtSites)
        {
            if (latitude is not { } lat || longitude is not { } lon)
                throw new DomainException("time.no_position", "Allow the browser to use your location to clock in.");
            site = (await db.Set<WorkSite>().AsNoTracking().Where(s => s.IsActive).ToListAsync(ct))
                .FirstOrDefault(s => s.DistanceTo(lat, lon) <= s.RadiusMetres)?.Id ?? throw new DomainException("time.not_at_site", "You are not at one of the company's sites.");
        }
        // The browser always sends a JPEG. Anything else did not come from our page.
        if (settings.WantsPhoto && (photo is not { Length: > 100 and <= PunchPhoto.MostBytes } || photo[0] != 0xFF || photo[1] != 0xD8 || photo[2] != 0xFF))
            throw new DomainException("time.no_photo", "Allow the browser to use the camera, and take a photo of yourself to clock in.");
        var (now, shortly) = (calendar.Now, calendar.Now.AddMinutes(-1));
        if (await db.Set<Punch>().AnyAsync(p => p.EmploymentId == me.Id && p.At > shortly && p.At <= now, ct))
            return; // a double click
        var punch = new Punch(me.Id, now, PunchSource.Web, site);
        db.Add(punch);
        if (settings.WantsPhoto)
            db.Add(new PunchPhoto(punch.Id, me.Id, now, photo!));
        await db.SaveChangesAsync(ct);
    }

    /// <summary>Lines of "employee number, date and time" as clocks export them. Good lines are saved even when others are wrong.</summary>
    public async Task<ImportResult> ImportAsync(string text, CancellationToken ct)
    {
        user.RequireRole(Roles.HrAdmin);
        var lines = text.Split('\n').Select((line, index) => (No: index + 1, Text: line.Trim())).Where(l => l.Text.Length > 0).ToList();
        if (lines.Count is 0 or > MaxLines)
            throw new DomainException("time.import_size", $"A file needs 1 to {MaxLines} lines.");
        var problems = new List<ImportProblem>();
        var good = new List<PunchLine>();
        foreach (var (no, line) in lines)
        {
            var parts = line.Split([',', ';', '\t'], 2);
            if (parts.Length == 2 && Moment(parts[1].Split([',', ';', '\t'])[0]) is { } at)
                good.Add(new(no, line, parts[0].Trim().Trim('"'), at));
            else if (no > 1) // the first line may hold the names of the columns
                problems.Add(new(no, line, "format"));
        }
        return await SaveAsync(good, problems, PunchSource.Import, null, ct);
    }

    /// <summary>What a clock writes, on the wall time of the customer.</summary>
    public DateTimeOffset? Moment(string? text) =>
        DateTime.TryParseExact(text?.Trim().Trim('"').Replace('T', ' '), ["yyyy-MM-dd HH:mm", "yyyy-MM-dd HH:mm:ss"], CultureInfo.InvariantCulture, DateTimeStyles.None, out var at)
            ? calendar.Moment(at) : null;

    public async Task<ImportResult> SaveAsync(IReadOnlyList<PunchLine> lines, List<ImportProblem> problems, PunchSource source, Guid? deviceId, CancellationToken ct)
    {
        var ids = await employees.IdsByNumberAsync(lines.Select(r => r.EmployeeNo).Distinct().ToList(), ct);
        var closed = (await db.Set<ClosedMonth>().Select(m => m.Month).ToListAsync(ct)).ToHashSet();
        var wanted = new List<(Guid Id, DateTimeOffset At)>();
        foreach (var line in lines)
        {
            var day = calendar.Local(line.At);
            var problem = line.At > calendar.Now.AddMinutes(5) ? "future" : !ids.ContainsKey(line.EmployeeNo) ? "employee"
                : closed.Contains(new DateOnly(day.Year, day.Month, 1)) ? "closed" : null;
            if (problem is null)
                wanted.Add((ids[line.EmployeeNo], line.At));
            else
                problems.Add(new(line.Line, line.Text, problem));
        }
        problems.Sort((a, b) => a.Line.CompareTo(b.Line));
        if (wanted.Count == 0)
            return new(0, 0, problems);

        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await db.HoldAsync("punch-import", ct);
        var (first, last, known) = (wanted.Min(w => w.At), wanted.Max(w => w.At), ids.Values.ToList());
        var have = (await db.Set<Punch>().Where(p => known.Contains(p.EmploymentId) && p.At >= first && p.At <= last)
            .Select(p => new { p.EmploymentId, p.At }).ToListAsync(ct)).Select(p => (p.EmploymentId, p.At)).ToHashSet();
        var added = 0;
        foreach (var (id, at) in wanted.Where(have.Add))
        {
            db.Add(new Punch(id, at, source, deviceId));
            added++;
        }
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return new(added, wanted.Count - added, problems);
    }

    public async Task<Guid> CorrectAsync(CorrectionBody body, CancellationToken ct) => await workflow.SubmitAsync(await Prepare(body, ct), ct);

    public async Task ReCorrectAsync(Guid requestId, CorrectionBody body, CancellationToken ct) => await workflow.ResubmitAsync(requestId, await Prepare(body, ct), ct);

    public async Task<Guid> ClaimAsync(OvertimeBody body, CancellationToken ct)
    {
        var (employee, submission) = await Prepare(body, ct);
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await db.HoldAsync($"overtime:{employee.Id}", ct);
        var claim = await db.Set<OvertimeClaim>().SingleOrDefaultAsync(c => c.EmploymentId == employee.Id && c.Date == body.Date, ct);
        if (claim is null)
            db.Add(claim = new OvertimeClaim(employee.Id, body.Date));
        else if (claim.ApprovedMinutes is not null || (await workflow.StatusesAsync([claim.RequestId], ct))[claim.RequestId] is RequestStatus.Pending or RequestStatus.Returned)
            throw new DomainException("time.overtime_open", "Overtime for this day was already asked for.");
        if (await db.Set<CompClaim>().SingleOrDefaultAsync(c => c.EmploymentId == employee.Id && c.Date == body.Date, ct) is { } comp
            && (comp.ApprovedDays is not null || (await workflow.StatusesAsync([comp.RequestId], ct))[comp.RequestId] is RequestStatus.Pending or RequestStatus.Returned))
            throw new DomainException("roster.overtime_comp", "For this day a day off was asked for. It is paid or given as a day off, not both.");
        claim.RequestId = await workflow.SubmitAsync(submission with { SubjectId = claim.Id }, ct);
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return claim.RequestId;
    }

    public async Task ReClaimAsync(Guid requestId, OvertimeBody body, CancellationToken ct)
    {
        var claim = await db.Set<OvertimeClaim>().SingleOrDefaultAsync(c => c.RequestId == requestId, ct) ?? throw new NotFoundException("Request");
        var (_, submission) = await Prepare(body with { EmploymentId = claim.EmploymentId, Date = claim.Date }, ct);
        await workflow.ResubmitAsync(requestId, submission with { SubjectId = claim.Id }, ct);
    }

    private async Task<WorkflowSubmission> Prepare(CorrectionBody body, CancellationToken ct)
    {
        var (employee, reason) = await Check(body.EmploymentId, body.Date, body.Reason, ct);
        var arrived = body.Date.ToDateTime(body.In);
        var left = arrived + (body.Out - body.In); // past midnight when the second time is the earlier one
        if (left == arrived || left > calendar.LocalNow)
            throw new DomainException("time.correction", "Enter two different times that have already passed.");
        var day = await DayAsync(employee, body.Date, ct);
        return new WorkflowSubmission(CorrectionType, employee.FullName, employee.Id, employee.Id,
            JsonSerializer.Serialize(new CorrectionPayload(body.Date, day.In, day.Out, arrived, left, reason), JsonSerializerOptions.Web),
            employee.ManagerId, null, null, employee.DepartmentId);
    }

    private async Task<(EmployeeInfo, WorkflowSubmission)> Prepare(OvertimeBody body, CancellationToken ct)
    {
        var (employee, reason) = await Check(body.EmploymentId, body.Date, body.Reason, ct);
        var day = await DayAsync(employee, body.Date, ct);
        if (body.Minutes <= 0 || body.Minutes > day.OvertimeMinutes)
            throw new DomainException("time.overtime", $"The clock shows {day.OvertimeMinutes} minutes of overtime on this day.");
        return (employee, new WorkflowSubmission(OvertimeType, employee.FullName, employee.Id, employee.Id,
            JsonSerializer.Serialize(new OvertimePayload(body.Date, day.In, day.Out, day.OvertimeMinutes, body.Minutes, reason), JsonSerializerOptions.Web),
            employee.ManagerId, null, null, employee.DepartmentId, new Dictionary<string, string> { ["minutes"] = body.Minutes.ToString(CultureInfo.InvariantCulture) }));
    }

    private async Task<(EmployeeInfo, string Reason)> Check(Guid? employmentId, DateOnly date, string? reason, CancellationToken ct)
    {
        var employee = await leaves.SubjectAsync(employmentId, ct);
        if (reason?.Trim() is not { Length: > 0 and <= 1000 } text)
            throw new DomainException("time.reason", "Write a reason, up to 1000 characters.");
        await months.RequireOpenAsync(date, date, ct);
        return (employee, text);
    }

    private async Task<AttendanceDay> DayAsync(EmployeeInfo employee, DateOnly date, CancellationToken ct) =>
        (await DaysAsync([employee], date, date, ct))[employee.Id].SingleOrDefault()
        ?? throw new DomainException("time.not_judged", "Attendance is not kept for this day.");
}

/// <summary>Deletes photos whose time is over, except of people about whom nothing may be deleted.</summary>
internal sealed class OldPhotos(HrmsDbContext db, ILegalHolds holds, BusinessCalendar calendar) : IBackgroundWork
{
    public async Task RunAsync(CancellationToken ct)
    {
        if (await db.Set<TimeSettings>().Select(s => (int?)s.PhotoDays).SingleOrDefaultAsync(ct) is not { } days)
            return;
        var before = calendar.Now.AddDays(-days);
        var held = await holds.HeldAsync(ct);
        await db.Set<PunchPhoto>().Where(p => p.At < before && !held.Contains(p.EmploymentId)).ExecuteDeleteAsync(ct);
    }
}

/// <summary>Tells people once a day that a punch of yesterday is missing.</summary>
internal sealed class MissingPunches(HrmsDbContext db, AttendanceService attendance, IEmployeeDirectory employees, IAccountDirectory accounts, INotifications notifications, BusinessCalendar calendar)
    : IBackgroundWork
{
    /// <summary>By then night shifts are over.</summary>
    private const int Hour = 10;

    public async Task RunAsync(CancellationToken ct)
    {
        var today = calendar.Today;
        if (calendar.LocalNow.Hour < Hour || !await db.Set<TimeSettings>().AnyAsync(s => s.StartsOn < today && (s.RemindedOn == null || s.RemindedOn < today), ct))
            return;
        var yesterday = today.AddDays(-1);
        var (_, people) = await employees.VisibleAsync(yesterday, null, 0, int.MaxValue, ct);
        var missing = (await attendance.DaysAsync(people, yesterday, yesterday, ct)).Where(p => p.Value.Any(d => d.Status == DayStatus.MissingPunch)).Select(p => p.Key).ToList();
        if (missing.Count > 0)
            notifications.Send(new("MissingPunch", "", yesterday.ToString("yyyy-MM-dd"), $"/attendance?month={yesterday:yyyy-MM}"),
                (await accounts.FindAsync(missing, [], ct)).Select(a => a.UserId).ToList());
        await db.Set<TimeSettings>().ExecuteUpdateAsync(set => set.SetProperty(s => s.RemindedOn, today), ct);
        await db.SaveChangesAsync(ct);
    }
}
