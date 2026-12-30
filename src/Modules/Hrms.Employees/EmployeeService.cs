using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using Hrms.Contracts;
using Hrms.Platform;
using Microsoft.EntityFrameworkCore;

namespace Hrms.Employees;

public sealed record EmployeeChange(
    Guid EmploymentId, EmployeeEvent Event, Guid NewPositionId, Guid? NewManagerId, DateOnly EffectiveFrom, string ReasonCode, string? Note = null);

public sealed record JobSnapshot(string Position, string Department, string Grade, string? Manager);

/// <summary>What the approvers see and approve: the change, and the job before and after it in words.</summary>
public sealed record ChangePayload(EmployeeChange Change, JobSnapshot Before, JobSnapshot After);

/// <summary>A confirmation, a longer probation or a separation.</summary>
/// <param name="Date">The day of confirmation, the day an extension is decided, or the last working day.</param>
/// <param name="NoticeOn">For a separation: when the letter came or was given.</param>
public sealed record StatusChange(Guid EmploymentId, EmployeeEvent Event, DateOnly Date, DateOnly? Until, string ReasonCode, string? Note, DateOnly? NoticeOn = null);

/// <param name="Reports">People who report to somebody who leaves. They go on to that person's own manager.</param>
public sealed record StatusPayload(StatusChange Status, JobSnapshot Job, DateOnly HireDate, DateOnly? ProbationUntil, IReadOnlyList<string> Reports);

public sealed record FieldChange(string Field, JsonNode? Before, JsonNode? After);
public sealed record ProfilePayload(IReadOnlyList<FieldChange> Changes);

public sealed class EmployeeService(
    HrmsDbContext db, ICurrentUser user, BusinessCalendar calendar, IPositionDirectory positions, IWorkflowService workflow, EmployeeTasks tasks, IEvents events)
    : IApprovedChangeHandler, IEmployeeDirectory, IHiring
{
    private const string Prefix = "employee.";
    /// <summary>The reason somebody gives who resigns by themselves. The program needs it.</summary>
    public const string Resigned = "RESIGNED";

    public const string ProfileType = Prefix + "profile";

    public static string TransactionType(EmployeeEvent @event) => Prefix + @event.ToString().ToLowerInvariant();

    public Task<Guid> HireAsync(NewHire body, CancellationToken ct) => HireAsync(body, null, null, null, ct);

    /// <summary>With everything that the entry page asks for, so that nobody has to come back for the rest.</summary>
    public async Task<Guid> HireAsync(NewHire body, PersonalDetails? personal, ContractTerms? terms, WorkDetails? work, CancellationToken ct)
    {
        if (db.Database.CurrentTransaction is null)
            throw new InvalidOperationException("HireAsync needs an open transaction.");
        RequireSeat(body.PositionId);
        if (string.IsNullOrWhiteSpace(body.EmployeeNo) || string.IsNullOrWhiteSpace(body.FullName))
            throw new DomainException("employee.required", "Employee number and full name are required.");
        var person = new Person(body.FullName.Trim(), body.Email?.Trim(), body.Phone?.Trim(), body.FullNameBn?.Trim());
        if (personal is not null)
            person.Set(Fit(personal with { FullName = body.FullName, FullNameBn = body.FullNameBn, Email = body.Email, Phone = body.Phone }, null, await FormAsync(ct)));
        if (work is not null)
            await CheckColleagues(work, ct);
        return await Employ(person, body, EmployeeEvent.Hire, null, ct, terms, work);
    }

    /// <summary>The same person comes back: a new employment with its own number, beside the old one.</summary>
    public async Task<Guid> RehireAsync(Guid earlierId, NewHire body, CancellationToken ct)
    {
        RequireSeat(body.PositionId);
        await RequireEntryAsync(earlierId, ct);
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        var personId = (await Load(earlierId, ct)).PersonId;
        await db.HoldAsync($"person:{personId}", ct);
        if (await db.Set<Employment>().AnyAsync(e => e.PersonId == personId && (e.LastDay == null || e.LastDay >= body.HireDate), ct))
            throw new DomainException("employee.still_employed", "This person is still employed on that date.");
        var id = await Employ(await db.Set<Person>().SingleAsync(p => p.Id == personId, ct), body, EmployeeEvent.Rehire, null, ct);
        await transaction.CommitAsync(ct);
        return id;
    }

    /// <summary>For an import: the job begins when both the employee and the manager were there.</summary>
    internal async Task<Guid> ImportAsync(NewHire body, PersonalDetails details, DateOnly? probationUntil, ContractTerms terms, CancellationToken ct)
    {
        var person = new Person(details.FullName, details.Email, details.Phone);
        // What this customer does not ask for is not taken from a file either. What is missing HR completes later.
        person.Set(Fit(details, null, (await FormAsync(ct)).Where(f => f.Value == FieldUse.Hidden).ToDictionary()));
        return await Employ(person, body, EmployeeEvent.Hire, new(probationUntil), ct, terms);
    }

    private sealed record Imported(DateOnly? ProbationUntil);

    /// <summary>What this customer asks for, field by field.</summary>
    public async Task<Dictionary<string, FieldUse>> FormAsync(CancellationToken ct) =>
        PersonForm.Complete((await db.Set<PersonForm>().AsNoTracking().SingleOrDefaultAsync(ct))?.Uses);

    /// <summary>A hidden field keeps what it held, and a field that this customer demands must be filled in.</summary>
    private static PersonalDetails Fit(PersonalDetails details, PersonalDetails? old, Dictionary<string, FieldUse> form)
    {
        var given = JsonSerializer.SerializeToNode(details, JsonSerializerOptions.Web)!.AsObject();
        var kept = old is null ? null : JsonSerializer.SerializeToNode(old, JsonSerializerOptions.Web)!.AsObject();
        foreach (var (field, _) in form.Where(f => f.Value == FieldUse.Hidden))
            given[field] = kept?[field]?.DeepClone();
        if (form.Where(f => f.Value == FieldUse.Required).Select(f => f.Key).FirstOrDefault(f => given[f] is null or JsonArray { Count: 0 } || given[f] is JsonValue v && v.ToString().Trim() == "") is { } missing)
            throw new DomainException("person.missing", $"Your company asks for this field: {missing}.");
        return given.Deserialize<PersonalDetails>(JsonSerializerOptions.Web)!;
    }

    public async Task<PersonalDetails> PersonalAsync(Guid id, CancellationToken ct)
    {
        var details = JsonSerializer.SerializeToNode((await LoadPrivateAsync(id, ct)).Person.Details, JsonSerializerOptions.Web)!.AsObject();
        foreach (var (field, _) in (await FormAsync(ct)).Where(f => f.Value == FieldUse.Hidden))
            details[field] = null;
        return details.Deserialize<PersonalDetails>(JsonSerializerOptions.Web)!;
    }

    public async Task SetPersonalAsync(Guid id, PersonalDetails details, CancellationToken ct)
    {
        await RequireEntryAsync(id, ct);
        var person = (await LoadPrivateAsync(id, ct)).Person;
        person.Set(Fit(details, person.Details, await FormAsync(ct)));
        await db.SaveChangesAsync(ct);
    }

    public async Task CheckColleagues(WorkDetails work, CancellationToken ct)
    {
        var asked = new[] { work.OtherManagerId, work.HrPartnerId }.OfType<Guid>().Distinct().ToList();
        if (asked.Count > 0 && await db.Set<Employment>().CountAsync(e => asked.Contains(e.Id), ct) != asked.Count)
            throw new NotFoundException("Employee");
    }

    private async Task<Guid> Employ(Person person, NewHire body, EmployeeEvent @event, Imported? import, CancellationToken ct, ContractTerms? terms = null, WorkDetails? work = null)
    {
        if (string.IsNullOrWhiteSpace(body.EmployeeNo))
            throw new DomainException("employee.required", "Employee number and full name are required.");
        await CheckReason(EmployeeEvent.Hire, body.ReasonCode, ct);
        if (!Enum.TryParse<EmploymentType>(body.EmploymentType ?? nameof(EmploymentType.Permanent), out var type) || !Enum.IsDefined(type))
            throw new DomainException("employee.type", "Choose the kind of employment.");
        if (body.ProbationMonths is < 0 or > 36)
            throw new DomainException("employee.probation", "A probation lasts 0 to 36 months.");
        var jobFrom = body.HireDate;
        if (body.ManagerId is { } manager)
        {
            if (import is not null)
                jobFrom = new[] { jobFrom, await db.Set<Employment>().Where(e => e.Id == manager).SelectMany(e => e.Assignments).MinAsync(a => a.EffectiveFrom, ct) }.Max();
            await LoadManager(manager, jobFrom, ct);
        }

        await TakeSeat(body.PositionId, jobFrom, ct);
        var probation = import is not null ? import.ProbationUntil : body.ProbationMonths == 0 ? null : body.HireDate.AddMonths(body.ProbationMonths).AddDays(-1);
        var employment = new Employment(person, body.EmployeeNo.Trim(), body.HireDate, body.PositionId, body.ManagerId, body.ReasonCode,
            type, body.ContractUntil, probation, @event, jobFrom, terms);
        if (work is not null)
            employment.SetWork(work, null, null, null);
        db.Add(employment);
        if (import is null)
            await tasks.StartAsync(employment.Id, ChecklistKind.Onboarding, body.HireDate, ct);
        await events.RaiseAsync(EventKinds.Hired, employment.Id, new { employment.EmployeeNo, body.HireDate }, ct);
        await db.SaveChangesAsync(ct);
        return employment.Id;
    }

    /// <summary>Asks for a change. Nothing about the employee changes until the last approval.</summary>
    public async Task<Guid> RequestChangeAsync(EmployeeChange change, string? idempotencyKey, CancellationToken ct) =>
        await workflow.SubmitAsync(await Prepare(change, idempotencyKey, ct), ct);

    public async Task ResubmitChangeAsync(Guid requestId, EmployeeChange change, CancellationToken ct) =>
        await workflow.ResubmitAsync(requestId, await Prepare(change, null, ct), ct);

    public async Task<Guid> RequestStatusAsync(StatusChange change, string? idempotencyKey, CancellationToken ct) =>
        await workflow.SubmitAsync(await Prepare(change, idempotencyKey, ct), ct);

    public async Task ResubmitStatusAsync(Guid requestId, StatusChange change, CancellationToken ct) =>
        await workflow.ResubmitAsync(requestId, await Prepare(change, null, ct), ct);

    /// <summary>An employee asks HR to correct their own details.</summary>
    public async Task<Guid> RequestProfileAsync(PersonalDetails details, CancellationToken ct) => await workflow.SubmitAsync(await Prepare(details, ct), ct);

    public async Task ResubmitProfileAsync(Guid requestId, PersonalDetails details, CancellationToken ct) =>
        await workflow.ResubmitAsync(requestId, await Prepare(details, ct), ct);

    public async Task<bool> CanSeePrivateAsync(Guid id, CancellationToken ct) => user.EmploymentId == id || await IsHrOfAsync(id, ct);

    /// <summary>The employee, for HR and for the person concerned. A manager has no need of these details.</summary>
    public async Task<Employment> LoadPrivateAsync(Guid id, CancellationToken ct)
    {
        if (!await CanSeePrivateAsync(id, ct))
            throw new NotFoundException("Employee");
        return await db.Set<Employment>().Include(e => e.Person).Include(e => e.Contracts).SingleOrDefaultAsync(e => e.Id == id, ct) ?? throw new NotFoundException("Employee");
    }

    public async Task<IReadOnlyList<Guid>> LeftAsync(IReadOnlyCollection<Guid> employmentIds, CancellationToken ct)
    {
        var today = calendar.Today;
        return await db.Set<Employment>().Where(e => employmentIds.Contains(e.Id) && e.LastDay < today).Select(e => e.Id).ToListAsync(ct);
    }

    public async Task<IReadOnlyList<Guid>> LeftBeforeAsync(DateOnly day, CancellationToken ct) => await db.Set<Employment>().Where(e => e.LastDay < day).Select(e => e.Id).ToListAsync(ct);

    public bool Handles(string transactionType) => transactionType.StartsWith(Prefix, StringComparison.Ordinal);

    public static IReadOnlyList<WorkflowFact> Facts(string transactionType) => transactionType switch
    {
        ProfileType => [],
        "employee.transfer" or "employee.promotion" or "employee.managerchange" => [new("gradeRank", true), new("reason", false), new("otherDepartment", false)],
        _ => [new("gradeRank", true), new("reason", false)],
    };

    public async Task ApplyAsync(WorkflowRequestInfo request, CancellationToken ct)
    {
        if (request.TransactionType == ProfileType)
        {
            await ApplyProfile(request, ct);
            await events.RaiseAsync(EventKinds.Changed, request.SubjectId, new { Change = "Profile" }, ct);
            return;
        }
        if (Read<StatusPayload>(request).Status is { } status)
        {
            await ApplyStatus(status, request.Id, ct);
            return;
        }
        var change = Read<ChangePayload>(request).Change;
        var employment = await Load(change.EmploymentId, ct);
        await CheckChange(employment, change, ct);
        if (change.Event != EmployeeEvent.ManagerChange)
            await TakeSeat(change.NewPositionId, change.EffectiveFrom, ct);
        employment.Change(change.Event, change.NewPositionId, change.NewManagerId, change.EffectiveFrom, change.ReasonCode, request.Id);
        await events.RaiseAsync(EventKinds.Changed, employment.Id, new { employment.EmployeeNo, Change = change.Event.ToString(), From = change.EffectiveFrom }, ct);
    }

    private static T Read<T>(WorkflowRequestInfo request) => JsonSerializer.Deserialize<T>(request.PayloadJson, JsonSerializerOptions.Web)!;

    private async Task ApplyProfile(WorkflowRequestInfo request, CancellationToken ct)
    {
        var person = (await db.Set<Employment>().Include(e => e.Person).SingleAsync(e => e.Id == request.SubjectId, ct)).Person;
        // Only what was asked for: HR may have corrected something else in the meantime.
        var details = JsonSerializer.SerializeToNode(person.Details, JsonSerializerOptions.Web)!.AsObject();
        foreach (var change in Read<ProfilePayload>(request).Changes)
            details[change.Field] = change.After?.DeepClone();
        person.Set(details.Deserialize<PersonalDetails>(JsonSerializerOptions.Web)!);
    }

    private async Task ApplyStatus(StatusChange change, Guid requestId, CancellationToken ct)
    {
        var employment = await Load(change.EmploymentId, ct);
        employment.Happen(change.Event, change.Date, change.Until, change.ReasonCode, requestId, change.NoticeOn);
        var isLeaving = change.Event == EmployeeEvent.Separation;
        await events.RaiseAsync(isLeaving ? EventKinds.Leaving : EventKinds.Changed, employment.Id, isLeaving ? new { employment.EmployeeNo, LastDay = change.Date } : new { employment.EmployeeNo, Change = change.Event.ToString(), From = change.Date }, ct);
        if (!isLeaving)
            return;
        await tasks.StartAsync(employment.Id, ChecklistKind.Offboarding, change.Date, ct);
        var next = change.Date.AddDays(1);
        foreach (var report in await ReportsAfter(employment.Id, change.Date).Include(e => e.Assignments).ToListAsync(ct))
            report.FollowManager(employment.Id, employment.Latest.ManagerId, next, requestId);
    }

    private IQueryable<Employment> ReportsAfter(Guid managerId, DateOnly day) => db.Set<Employment>().Where(e =>
        e.Assignments.Any(a => a.ManagerId == managerId && (a.EffectiveTo == null || a.EffectiveTo > day)));

    public async Task<IReadOnlyDictionary<Guid, string>> NamesAsync(IReadOnlyCollection<Guid> employmentIds, CancellationToken ct) =>
        await db.Set<Employment>().Where(e => employmentIds.Contains(e.Id)).Select(e => new { e.Id, e.Person.FullName })
            .ToDictionaryAsync(e => e.Id, e => e.FullName, ct);

    public async Task<IReadOnlyDictionary<Guid, string>> EmailsAsync(IReadOnlyCollection<Guid> employmentIds, CancellationToken ct) =>
        await db.Set<Employment>().Where(e => employmentIds.Contains(e.Id) && e.Person.Email != null && e.Person.Email != "").Select(e => new { e.Id, e.Person.Email })
            .ToDictionaryAsync(e => e.Id, e => e.Email!, ct);

    public Task<(int Total, IReadOnlyList<EmployeeInfo> Items)> VisibleAsync(DateOnly on, string? search, int skip, int take, CancellationToken ct) =>
        VisibleBetweenAsync(on, on, search, skip, take, ct);

    public async Task<(int Total, IReadOnlyList<EmployeeInfo> Items)> VisibleBetweenAsync(
        DateOnly from, DateOnly to, string? search, int skip, int take, CancellationToken ct)
    {
        var query = Visible().Where(e => e.Assignments.Any(a => a.EffectiveFrom <= to && (a.EffectiveTo == null || a.EffectiveTo >= from)));
        if (!string.IsNullOrWhiteSpace(search))
            query = query.Where(e => e.Person.FullName.Contains(search) || e.EmployeeNo.Contains(search));
        return (await query.CountAsync(ct), await InfoAsync(query.OrderBy(e => e.EmployeeNo).Skip(skip).Take(take), from, to, ct));
    }

    public Task<IReadOnlyList<EmployeeInfo>> EveryoneAsync(CancellationToken ct)
    {
        var today = calendar.Today;
        return InfoAsync(db.Set<Employment>().Where(e => e.Assignments.Any(a => a.EffectiveFrom <= today && (a.EffectiveTo == null || a.EffectiveTo >= today))).OrderBy(e => e.EmployeeNo), today, today, ct);
    }

    public async Task<EmployeeInfo> GetVisibleAsync(Guid employmentId, DateOnly on, CancellationToken ct) =>
        (await InfoAsync(Visible().Where(e => e.Id == employmentId), on, on, ct)).SingleOrDefault() ?? throw new NotFoundException("Employee");

    public async Task<EmployeeInfo> GetLastKnownAsync(Guid employmentId, CancellationToken ct) =>
        (await InfoAsync(Visible().Where(e => e.Id == employmentId), DateOnly.MinValue, calendar.Today, ct)).SingleOrDefault() ?? throw new NotFoundException("Employee");

    /// <summary>The same without asking who wants to know.</summary>
    internal Task<IReadOnlyList<EmployeeInfo>> LastKnownAsync(IReadOnlyCollection<Guid> employmentIds, CancellationToken ct) =>
        InfoAsync(db.Set<Employment>().Where(e => employmentIds.Contains(e.Id)), DateOnly.MinValue, DateOnly.MaxValue, ct);

    public async Task<IReadOnlyDictionary<string, Guid>> IdsByNumberAsync(IReadOnlyCollection<string> employeeNumbers, CancellationToken ct) =>
        await db.Set<Employment>().Where(e => employeeNumbers.Contains(e.EmployeeNo)).Select(e => new { e.EmployeeNo, e.Id })
            .ToDictionaryAsync(e => e.EmployeeNo, e => e.Id, StringComparer.OrdinalIgnoreCase, ct);

    private async Task<IReadOnlyList<EmployeeInfo>> InfoAsync(IQueryable<Employment> employments, DateOnly from, DateOnly to, CancellationToken ct)
    {
        var rows = await employments.AsNoTracking().Select(e => new
        {
            e.Id, e.EmployeeNo, e.Person.FullName, e.HireDate, e.LastDay,
            Job = e.Assignments.Where(a => a.EffectiveFrom <= to && (a.EffectiveTo == null || a.EffectiveTo >= from)).OrderByDescending(a => a.EffectiveFrom).FirstOrDefault(),
        }).Where(e => e.Job != null).ToListAsync(ct);
        var found = await positions.GetAsync(rows.Select(r => r.Job!.PositionId).Distinct().ToList(), ct);
        return rows.Select(r => new EmployeeInfo(r.Id, r.EmployeeNo, r.FullName, r.HireDate, found[r.Job!.PositionId].Title,
            found[r.Job.PositionId].Department, found[r.Job.PositionId].Grade, r.Job.ManagerId, found[r.Job.PositionId].DepartmentId, r.LastDay,
            found[r.Job.PositionId].GradeId, found[r.Job.PositionId].GradeRank, r.Job.PositionId)).ToList();
    }

    public Task<int> SeatsTakenAsync(Guid positionId, CancellationToken ct) => Holders(positionId, calendar.Today, ct);

    public async Task<IReadOnlyList<Guid>> HoldersAsync(Guid positionId, CancellationToken ct)
    {
        var today = calendar.Today;
        return await db.Set<Employment>()
            .Where(e => e.Assignments.Any(a => a.PositionId == positionId && a.EffectiveFrom <= today && (a.EffectiveTo == null || a.EffectiveTo >= today)))
            .OrderBy(e => e.HireDate).ThenBy(e => e.EmployeeNo).Select(e => e.Id).ToListAsync(ct);
    }

    public async Task<IReadOnlyList<Guid>> TeamAsync(Guid managerId, CancellationToken ct)
    {
        var today = calendar.Today;
        return await db.Set<Assignment>().Where(a => a.ManagerId == managerId && a.EffectiveFrom <= today && (a.EffectiveTo == null || a.EffectiveTo >= today))
            .Select(a => a.EmploymentId).ToListAsync(ct);
    }

    public Task<bool> HasReportsAsync(Guid employmentId, CancellationToken ct)
    {
        var today = calendar.Today;
        return db.Set<Assignment>().AnyAsync(a =>
            a.ManagerId == employmentId && a.EffectiveFrom <= today && (a.EffectiveTo == null || a.EffectiveTo >= today), ct);
    }

    /// <summary>The people of the part of the company that an own role is limited to: by the job they have or will have, or had last.</summary>
    private IQueryable<Employment> Within(IReadOnlyCollection<Guid> within)
    {
        var today = calendar.Today;
        return db.Set<Employment>().Where(e => e.Assignments.Any(a => within.Contains(a.PositionId) && (a.EffectiveTo == null || a.EffectiveTo >= today))
            || within.Contains(e.Assignments.OrderByDescending(a => a.EffectiveFrom).First().PositionId));
    }

    public async Task<bool> IsHrOfAsync(Guid id, CancellationToken ct, bool toEnter = false)
    {
        if (toEnter ? user.IsInRole(Roles.HrAdmin) : user.IsHr())
            return true;
        var within = Limits(toEnter);
        return within.Count > 0 && await Within(within).AnyAsync(e => e.Id == id, ct);
    }

    public async Task<HrScope> HrScopeAsync(CancellationToken ct, bool toEnter = false)
    {
        if (toEnter ? user.IsInRole(Roles.HrAdmin) : user.IsHr())
            return new(true, new HashSet<Guid>());
        var within = Limits(toEnter);
        return new(false, within.Count == 0 ? new HashSet<Guid>() : await Within(within).Select(e => e.Id).ToHashSetAsync(ct));
    }

    /// <summary>Lets the HR administrator through, of the company or of the part where this person works.</summary>
    public async Task RequireEntryAsync(Guid id, CancellationToken ct)
    {
        if (!await IsHrOfAsync(id, ct, true))
            throw new ForbiddenException("Your role does not allow this.");
    }

    private void RequireSeat(Guid positionId)
    {
        if (!Limits(true).Contains(positionId))
            user.RequireRole(Roles.HrAdmin);
    }

    private IReadOnlyCollection<Guid> Limits(bool toEnter) => toEnter ? user.PositionsAs(Roles.HrAdmin) : user.PositionsAs(Roles.HrAdmin, Roles.HrHead);

    /// <summary>HR and payroll see everybody. Others see themselves, the people who report to them today, and the part that an own role gives them.</summary>
    public IQueryable<Employment> Visible()
    {
        var all = db.Set<Employment>();
        if (user.IsHr() || user.IsInRole(Roles.Payroll))
            return all;
        var (me, today, within) = (user.EmploymentId, calendar.Today, Limits(false));
        var own = all.Where(e => me != null && (e.Id == me || e.Assignments.Any(a =>
            a.ManagerId == me && a.EffectiveFrom <= today && (a.EffectiveTo == null || a.EffectiveTo >= today))));
        if (within.Count == 0)
            return own;
        var part = Within(within);
        return all.Where(e => own.Any(o => o.Id == e.Id) || part.Any(p => p.Id == e.Id));
    }

    private async Task<WorkflowSubmission> Prepare(EmployeeChange change, string? idempotencyKey, CancellationToken ct)
    {
        var employment = await Visible().Include(e => e.Person).Include(e => e.Assignments)
            .SingleOrDefaultAsync(e => e.Id == change.EmploymentId, ct) ?? throw new NotFoundException("Employee");
        if (employment.On(calendar.Today)?.ManagerId != user.EmploymentId && !await IsHrOfAsync(employment.Id, ct))
            throw new ForbiddenException("Only HR or the manager can ask for this change.");
        await CheckChange(employment, change, ct);
        if (change.Note?.Length > 1000)
            throw new DomainException("person.length", "A text is too long: at most 1000 characters.");
        var latest = employment.Latest;
        var found = await positions.GetAsync([latest.PositionId, change.NewPositionId], ct);
        var names = await NamesAsync(new[] { latest.ManagerId, change.NewManagerId }.OfType<Guid>().ToList(), ct);
        JobSnapshot Job(Guid position, Guid? manager) => new(
            found[position].Title, found[position].Department, found[position].Grade, manager is { } id ? names[id] : null);
        var payload = new ChangePayload(change, Job(latest.PositionId, latest.ManagerId), Job(change.NewPositionId, change.NewManagerId));
        return new WorkflowSubmission(
            TransactionType(change.Event), employment.Person.FullName, employment.Id, employment.Id,
            JsonSerializer.Serialize(payload, JsonSerializerOptions.Web),
            latest.ManagerId, change.NewManagerId, idempotencyKey, found[latest.PositionId].DepartmentId, new Dictionary<string, string>
            {
                ["reason"] = change.ReasonCode,
                ["gradeRank"] = found[change.NewPositionId].GradeRank.ToString(CultureInfo.InvariantCulture),
                ["otherDepartment"] = found[latest.PositionId].DepartmentId == found[change.NewPositionId].DepartmentId ? "no" : "yes",
            });
    }

    private async Task<WorkflowSubmission> Prepare(StatusChange change, string? idempotencyKey, CancellationToken ct)
    {
        var employment = await Visible().Include(e => e.Person).Include(e => e.Assignments).SingleOrDefaultAsync(e => e.Id == change.EmploymentId, ct)
            ?? throw new NotFoundException("Employee");
        var isResignation = change.Event == EmployeeEvent.Separation && user.EmploymentId == employment.Id;
        if (!isResignation && employment.On(calendar.Today)?.ManagerId != user.EmploymentId && !await IsHrOfAsync(employment.Id, ct))
            throw new ForbiddenException("Only HR or the manager can ask for this change.");
        if (isResignation && change.ReasonCode != Resigned)
            throw new DomainException("employee.reason", "You can only resign.");
        await CheckReason(change.Event, change.ReasonCode, ct);
        if (change.NoticeOn > change.Date)
            throw new DomainException("employee.notice", "The notice is given on or before the last day.");
        employment.EnsureCanHappen(change.Event, change.Date, change.Until);
        if (change.Note?.Length > 1000)
            throw new DomainException("person.length", "A text is too long: at most 1000 characters.");
        var job = employment.Latest;
        var position = (await positions.GetAsync([job.PositionId], ct))[job.PositionId];
        var manager = job.ManagerId is { } id ? (await NamesAsync([id], ct))[id] : null;
        var reports = change.Event == EmployeeEvent.Separation
            ? await ReportsAfter(employment.Id, change.Date).OrderBy(e => e.Person.FullName).Select(e => e.Person.FullName).ToListAsync(ct) : [];
        var payload = new StatusPayload(change, new(position.Title, position.Department, position.Grade, manager), employment.HireDate, employment.ProbationUntil, reports);
        return new WorkflowSubmission(TransactionType(change.Event), employment.Person.FullName, employment.Id, employment.Id,
            JsonSerializer.Serialize(payload, JsonSerializerOptions.Web), job.ManagerId, null, idempotencyKey, position.DepartmentId,
            new Dictionary<string, string> { ["reason"] = change.ReasonCode, ["gradeRank"] = position.GradeRank.ToString(CultureInfo.InvariantCulture) });
    }

    private async Task<WorkflowSubmission> Prepare(PersonalDetails details, CancellationToken ct)
    {
        var me = user.EmploymentId ?? throw new ForbiddenException("This account is not linked to an employee.");
        var employment = await db.Set<Employment>().Include(e => e.Person).Include(e => e.Assignments).SingleAsync(e => e.Id == me, ct);
        var before = JsonSerializer.SerializeToNode(employment.Person.Details, JsonSerializerOptions.Web)!.AsObject();
        var after = JsonSerializer.SerializeToNode(Person.Clean(Fit(details, employment.Person.Details, await FormAsync(ct))), JsonSerializerOptions.Web)!.AsObject();
        var changes = after.Where(f => !JsonNode.DeepEquals(before[f.Key], f.Value)).Select(f => new FieldChange(f.Key, before[f.Key]?.DeepClone(), f.Value?.DeepClone())).ToList();
        if (changes.Count == 0)
            throw new DomainException("person.same", "Nothing was changed.");
        return new WorkflowSubmission(ProfileType, employment.Person.FullName, me, me,
            JsonSerializer.Serialize(new ProfilePayload(changes), JsonSerializerOptions.Web), employment.On(calendar.Today)?.ManagerId, null);
    }

    private async Task CheckChange(Employment employment, EmployeeChange change, CancellationToken ct)
    {
        employment.EnsureCanChange(change.Event, change.NewPositionId, change.NewManagerId, change.EffectiveFrom);
        await CheckReason(change.Event, change.ReasonCode, ct);
        var found = await positions.GetAsync([employment.Latest.PositionId, change.NewPositionId], ct);
        if (!found.TryGetValue(change.NewPositionId, out var next))
            throw new NotFoundException("Position");
        if (change.Event == EmployeeEvent.Promotion && next.GradeRank <= found[employment.Latest.PositionId].GradeRank)
            throw new DomainException("employee.promotion_grade", "A promotion needs a position with a higher grade.");
        if (change.Event != EmployeeEvent.ManagerChange)
            EnsureSeat(next, await Holders(next.Id, change.EffectiveFrom, ct));

        // Walk up from the new manager: meeting the employee would make a circle.
        var seen = new HashSet<Guid>();
        for (var above = change.NewManagerId; above is { } id && seen.Add(id);)
        {
            if (id == employment.Id)
                throw new DomainException("employee.manager_circle", "The new manager reports to this employee.");
            above = (await LoadManager(id, change.EffectiveFrom, ct)).ManagerId;
        }
    }

    private async Task<Assignment> LoadManager(Guid id, DateOnly on, CancellationToken ct) =>
        await db.Set<Assignment>().AsNoTracking().SingleOrDefaultAsync(a =>
            a.EmploymentId == id && a.EffectiveFrom <= on && (a.EffectiveTo == null || a.EffectiveTo >= on), ct)
        ?? throw new DomainException("employee.manager", "The manager is not employed on that date.");

    private async Task CheckReason(EmployeeEvent @event, string code, CancellationToken ct)
    {
        if (!await db.Set<EventReason>().AnyAsync(r => r.Event == @event && r.Code == code, ct))
            throw new DomainException("employee.reason", "Choose a reason from the list.");
    }

    private async Task TakeSeat(Guid positionId, DateOnly from, CancellationToken ct)
    {
        var position = await positions.LockAsync(positionId, ct) ?? throw new NotFoundException("Position");
        EnsureSeat(position, await Holders(positionId, from, ct));
    }

    private Task<int> Holders(Guid positionId, DateOnly from, CancellationToken ct) =>
        db.Set<Assignment>().CountAsync(a => a.PositionId == positionId && (a.EffectiveTo == null || a.EffectiveTo >= from), ct);

    private static void EnsureSeat(PositionInfo position, int holders)
    {
        if (!position.IsActive)
            throw new DomainException("position.inactive", "This position is closed.");
        if (holders >= position.ApprovedHeadcount)
            throw new DomainException("position.full", $"All {position.ApprovedHeadcount} approved seats of {position.Title} are taken.");
    }

    private async Task<Employment> Load(Guid id, CancellationToken ct) =>
        await db.Set<Employment>().Include(e => e.Assignments).SingleOrDefaultAsync(e => e.Id == id, ct)
        ?? throw new NotFoundException("Employee");
}
