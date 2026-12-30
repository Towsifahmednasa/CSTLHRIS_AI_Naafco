using Hrms.Contracts;
using Hrms.Platform;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;

namespace Hrms.Compliance;

public sealed record ActionDoneBody(bool IsDone);

internal static class Endpoints
{
    private const int PageSize = 50;

    private static async Task<object> Done(Guid id, Task work)
    {
        await work;
        return new { Id = id };
    }

    private static IResult Created(object body) => Results.Json(body, statusCode: StatusCodes.Status201Created);

    internal static async Task<IResult> AddFileAsync(FileOwner owner, Guid id, IFormFile file, bool isShared, HrmsDbContext db, ICurrentUser user, BusinessCalendar calendar, CancellationToken ct)
    {
        if (await db.Set<ComplianceFile>().CountAsync(f => f.Owner == owner && f.OwnerId == id, ct) >= 30)
            throw new DomainException("comp.files", "At most 30 files belong to one record.");
        var upload = await Uploads.ReadAsync(file, ct);
        var added = new ComplianceFile(owner, id, upload.Name, upload.ContentType, upload.Content, isShared, user.DisplayName, calendar.Now);
        db.Add(added);
        await db.SaveChangesAsync(ct);
        return Created(new { added.Id });
    }

    internal static async Task<IResult> SendAsync(FileOwner owner, Guid id, Guid fileId, bool onlyShared, HrmsDbContext db, HttpContext http, CancellationToken ct) =>
        await db.Set<ComplianceFile>().AsNoTracking().SingleOrDefaultAsync(f => f.Id == fileId && f.Owner == owner && f.OwnerId == id && (!onlyShared || f.IsShared), ct) is { } file
            ? Uploads.Send(http, file.Name, file.ContentType, file.Content) : throw new NotFoundException("File");

    internal static async Task<object> FilesAsync(FileOwner owner, Guid id, bool onlyShared, HrmsDbContext db, CancellationToken ct) =>
        await db.Set<ComplianceFile>().Where(f => f.Owner == owner && f.OwnerId == id && (!onlyShared || f.IsShared)).OrderBy(f => f.Id).Select(f => new { f.Id, f.Name, f.AddedBy, f.IsShared }).ToListAsync(ct);

    public static void MapDuties(this RouteGroupBuilder compliance)
    {
        // What everybody has here: own duties, reports and cases, and which parts are open to them.
        compliance.MapGet("/", async (HrmsDbContext db, DutyService duties, DisciplineService cases, IEmployeeDirectory employees, ICurrentUser user, BusinessCalendar calendar, CancellationToken ct) =>
        {
            var (me, rules, today) = (user.EmploymentId, await duties.DutiesAsync(ct), calendar.Today);
            var until = today.AddDays(90);
            var tasks = await db.Set<DutyTask>().AsNoTracking().Where(t => t.OwnerId == me && t.State == DutyState.Open && t.Due <= until).OrderBy(t => t.Due).ToListAsync(ct);
            var incidents = me is null ? [] : (await db.Set<Incident>().AsNoTracking().OrderByDescending(i => i.At).ToListAsync(ct)).Where(i => i.ReportedById == me || i.Actions.Any(a => a.OwnerId == me)).Take(100).ToList();
            var mine = await db.Set<Discipline>().AsNoTracking().Where(d => d.EmploymentId == me && d.NoticedOn != null).OrderByDescending(d => d.Id).ToListAsync(ct);
            return new
            {
                duties.IsOfficer, cases.IsHandler, CanRaise = cases.IsHandler || (me is { } id && await employees.HasReportsAsync(id, ct)), IsManagement = user.IsInRole(Roles.Management),
                Tasks = tasks.Select(t => new { t.Id, Title = rules[t.DutyId].In(duties.IsBangla), t.Due, IsLate = t.Due < today }),
                Incidents = incidents.Select(i => new { i.Id, i.Number, Kind = i.Kind.ToString(), i.At, i.Place, State = i.State.ToString(), ToDo = i.Actions.Count(a => a.OwnerId == me && a.DoneOn is null) }),
                Cases = mine.Select(d => new { d.Id, d.Number, State = d.State == DisciplineState.Proposed ? nameof(DisciplineState.Answered) : d.State.ToString(), d.NoticedOn, d.AnswerBy, d.AppealBy }),
            };
        });
        compliance.MapGet("/calendar", async (HrmsDbContext db, DutyService duties, IEmployeeDirectory employees, BusinessCalendar calendar, CancellationToken ct, DateOnly? from = null, DateOnly? to = null) =>
        {
            duties.RequireOfficer();
            var rows = await CalendarAsync(from, to, db, duties, employees, calendar, ct);
            return new { Items = rows, Late = await db.Set<DutyTask>().CountAsync(t => t.State == DutyState.Open && t.Due < calendar.Today, ct) };
        });
        compliance.MapGet("/calendar.xlsx", async (HrmsDbContext db, DutyService duties, IEmployeeDirectory employees, BusinessCalendar calendar, CancellationToken ct, DateOnly? from = null, DateOnly? to = null) =>
        {
            duties.RequireOfficer();
            return Excel.File("compliance", ["Due", "Duty", "Area", "Source", "Owner", "Status", "Late", "Done on", "Done by", "Proof", "Note"],
                (await CalendarAsync(from, to, db, duties, employees, calendar, ct)).Select(t => new object?[] { t.Due, t.Title, t.Area, t.Source, t.Owner, t.State, t.IsLate ? "Yes" : "", t.DoneOn, t.DoneBy, t.Files, t.Note }));
        });
        compliance.MapGet("/duties", async (DutyService duties, IEmployeeDirectory employees, CancellationToken ct) =>
        {
            duties.RequireOfficer();
            var all = await duties.DutiesAsync(ct);
            var names = await employees.NamesAsync(all.Values.Select(d => d.OwnerId).Distinct().ToList(), ct);
            return all.OrderBy(d => d.Value.IsRetired).ThenBy(d => d.Value.Area).ThenBy(d => d.Value.Title).Select(d => new { Id = d.Key, Data = d.Value, Owner = names.GetValueOrDefault(d.Value.OwnerId) });
        });
        // A start for companies in Bangladesh, in the language of the reader.
        compliance.MapGet("/duties/ready", async (DutyService duties, BusinessCalendar calendar, CancellationToken ct) =>
        {
            duties.RequireOfficer();
            var known = (await duties.DutiesAsync(ct)).Values.Select(d => d.Title).ToHashSet(StringComparer.OrdinalIgnoreCase);
            return ReadyDuties.All.Select(d => new { d.Key, Title = duties.IsBangla ? d.TitleBn : d.Title, About = duties.IsBangla ? d.AboutBn : d.About, d.Source, Area = d.Area.ToString(), Frequency = d.Frequency.ToString(), FirstDue = d.Next(calendar.Today), IsThere = known.Contains(d.Title) });
        });
        compliance.MapPost("/duties/ready", async (List<ReadyDutyChoice> body, DutyService duties, CancellationToken ct) => Created(new { Added = await duties.TakeAsync(body, ct) }));
        compliance.MapPost("/duties", async (DutyData body, DutyService duties, CancellationToken ct) => Created(new { Id = await duties.SaveAsync(null, body, ct) }));
        compliance.MapPut("/duties/{id:guid}", (Guid id, DutyData body, DutyService duties, CancellationToken ct) => Done(id, duties.SaveAsync(id, body, ct)));
        compliance.MapGet("/tasks/{id:guid}", async (Guid id, HrmsDbContext db, DutyService duties, IEmployeeDirectory employees, BusinessCalendar calendar, CancellationToken ct) =>
        {
            var t = await duties.OpenAsync(id, ct);
            var duty = (await duties.DutiesAsync(ct))[t.DutyId];
            return new
            {
                t.Id, Title = duty.In(duties.IsBangla), duty.About, duty.Source, Area = duty.Area.ToString(), duty.NeedsProof, t.Due, State = t.State.ToString(), IsLate = t.State == DutyState.Open && t.Due < calendar.Today, t.DoneOn, t.DoneBy, t.Note, duties.IsOfficer,
                Owner = (await employees.NamesAsync([t.OwnerId], ct)).GetValueOrDefault(t.OwnerId), Files = await FilesAsync(FileOwner.DutyTask, id, false, db, ct),
            };
        });
        compliance.MapPut("/tasks/{id:guid}", (Guid id, DutyDoneBody body, DutyService duties, CancellationToken ct) => Done(id, duties.MarkAsync(id, body, ct)));
        compliance.MapPost("/tasks/{id:guid}/files", async (Guid id, IFormFile file, HrmsDbContext db, DutyService duties, ICurrentUser user, BusinessCalendar calendar, CancellationToken ct) =>
        {
            await duties.OpenAsync(id, ct);
            return await AddFileAsync(FileOwner.DutyTask, id, file, false, db, user, calendar, ct);
        }).DisableAntiforgery(); // signed in by a header, which no other site can send
        compliance.MapGet("/tasks/{id:guid}/files/{fileId:guid}", async (Guid id, Guid fileId, HrmsDbContext db, DutyService duties, HttpContext http, CancellationToken ct) =>
        {
            await duties.OpenAsync(id, ct);
            return await SendAsync(FileOwner.DutyTask, id, fileId, false, db, http, ct);
        });
        compliance.MapDelete("/tasks/{id:guid}/files/{fileId:guid}", async (Guid id, Guid fileId, HrmsDbContext db, DutyService duties, CancellationToken ct) =>
        {
            if ((await duties.OpenAsync(id, ct)).State != DutyState.Open)
                throw new ConflictException("The proof of something that is done stays.");
            db.Remove(await db.Set<ComplianceFile>().SingleOrDefaultAsync(f => f.Id == fileId && f.Owner == FileOwner.DutyTask && f.OwnerId == id, ct) ?? throw new NotFoundException("File"));
            await db.SaveChangesAsync(ct);
            return new { Id = fileId };
        });
    }

    private sealed record CalendarRow(Guid Id, Guid DutyId, string Title, string Area, string? Source, DateOnly Due, string? Owner, string State, bool IsLate, DateOnly? DoneOn, string? DoneBy, string? Note, int Files, bool NeedsProof);

    /// <summary>The days of that time, and with them whatever is late.</summary>
    private static async Task<List<CalendarRow>> CalendarAsync(DateOnly? from, DateOnly? to, HrmsDbContext db, DutyService duties, IEmployeeDirectory employees, BusinessCalendar calendar, CancellationToken ct)
    {
        var today = calendar.Today;
        var (first, last) = (from ?? new(today.Year, today.Month, 1), to ?? today.AddDays(90));
        if (last < first || last.DayNumber - first.DayNumber > 1100)
            throw new DomainException("help.report", "Choose at most three years.");
        var rules = await duties.DutiesAsync(ct);
        var tasks = await db.Set<DutyTask>().AsNoTracking().Where(t => (t.Due >= first && t.Due <= last) || (t.State == DutyState.Open && t.Due < today && t.Due <= last)).OrderBy(t => t.Due).ToListAsync(ct);
        var files = await db.Set<ComplianceFile>().Where(f => f.Owner == FileOwner.DutyTask).GroupBy(f => f.OwnerId).Select(g => new { g.Key, Count = g.Count() }).ToDictionaryAsync(g => g.Key, g => g.Count, ct);
        var names = await employees.NamesAsync(tasks.Select(t => t.OwnerId).Distinct().ToList(), ct);
        return tasks.Select(t => new CalendarRow(t.Id, t.DutyId, rules[t.DutyId].In(duties.IsBangla), rules[t.DutyId].Area.ToString(), rules[t.DutyId].Source, t.Due, names.GetValueOrDefault(t.OwnerId), t.State.ToString(), t.State == DutyState.Open && t.Due < today, t.DoneOn, t.DoneBy, t.Note, files.GetValueOrDefault(t.Id), rules[t.DutyId].NeedsProof)).ToList();
    }

    public static void MapIncidents(this RouteGroupBuilder compliance)
    {
        compliance.MapGet("/incidents", async (HrmsDbContext db, DutyService duties, BusinessCalendar calendar, CancellationToken ct, IncidentKind? kind = null, IncidentState? state = null, int page = 1) =>
        {
            duties.RequireOfficer();
            var found = db.Set<Incident>().AsNoTracking().Where(i => (kind == null || i.Kind == kind) && (state == null || i.State == state));
            var rows = await found.OrderByDescending(i => i.At).Skip((Math.Max(page, 1) - 1) * PageSize).Take(PageSize).ToListAsync(ct);
            return new { Total = await found.CountAsync(ct), PageSize, Items = rows.Select(i => new { i.Id, i.Number, Kind = i.Kind.ToString(), i.At, i.Place, State = i.State.ToString(), Severity = i.Severity.ToString(), i.Hurt, i.ReportedBy, ActionsOpen = i.Actions.Count(a => a.DoneOn is null), ActionsLate = i.Actions.Count(a => a.DoneOn is null && a.Due < calendar.Today) }) };
        });
        compliance.MapGet("/incidents.xlsx", async (HrmsDbContext db, DutyService duties, CancellationToken ct) =>
        {
            duties.RequireOfficer();
            return Excel.File("incidents", ["Number", "When", "Kind", "Place", "What happened", "Severity", "People hurt", "Days lost", "Status", "Cause", "Result", "Actions", "Actions open", "Reported by", "Closed on"],
                (await db.Set<Incident>().AsNoTracking().OrderByDescending(i => i.At).ToListAsync(ct)).Select(i => new object?[] { i.Number, i.At, i.Kind.ToString(), i.Place, i.Text, i.Severity.ToString(), i.Hurt, i.LostDays, i.State.ToString(), i.Cause, i.Result, i.Actions.Count, i.Actions.Count(a => a.DoneOn is null), i.ReportedBy, i.ClosedOn }));
        });
        compliance.MapPost("/incidents", async (IncidentBody body, IncidentService service, CancellationToken ct) =>
        {
            var (id, number) = await service.ReportAsync(body, ct);
            return Created(new { Id = id, Number = number });
        });
        compliance.MapGet("/incidents/{id:guid}", async (Guid id, HrmsDbContext db, IncidentService service, DutyService duties, IEmployeeDirectory employees, ICurrentUser user, BusinessCalendar calendar, CancellationToken ct) =>
        {
            var i = await service.OpenAsync(id, ct);
            var names = await employees.NamesAsync(i.Actions.Select(a => a.OwnerId).Distinct().ToList(), ct);
            var mine = duties.IsOfficer ? i.Actions : i.Actions.Where(a => a.OwnerId == user.EmploymentId);
            return new
            {
                i.Id, i.Number, Kind = i.Kind.ToString(), i.At, i.Place, i.Text, i.ReportedBy, State = i.State.ToString(), Severity = i.Severity.ToString(), i.Hurt, i.LostDays, More = duties.IsOfficer || i.ReportedById == user.EmploymentId ? i.More : null, Cause = duties.IsOfficer ? i.Cause : null, i.Result, i.ClosedOn, i.ClosedBy, duties.IsOfficer,
                Actions = mine.Select(a => new { a.Id, a.Text, a.OwnerId, Owner = names.GetValueOrDefault(a.OwnerId), a.Due, a.DoneOn, IsLate = a.DoneOn is null && a.Due < calendar.Today, IsMine = a.OwnerId == user.EmploymentId }), Files = await FilesAsync(FileOwner.Incident, id, false, db, ct),
            };
        });
        compliance.MapPut("/incidents/{id:guid}", (Guid id, IncidentWorkBody body, IncidentService service, CancellationToken ct) => Done(id, service.WorkAsync(id, body, ct)));
        compliance.MapPut("/incidents/{id:guid}/actions/{actionId}", (Guid id, string actionId, ActionDoneBody body, IncidentService service, CancellationToken ct) => Done(id, service.ActionDoneAsync(id, actionId, body.IsDone, ct)));
        compliance.MapPost("/incidents/{id:guid}/files", async (Guid id, IFormFile file, HrmsDbContext db, IncidentService service, ICurrentUser user, BusinessCalendar calendar, CancellationToken ct) =>
        {
            await service.OpenAsync(id, ct);
            return await AddFileAsync(FileOwner.Incident, id, file, false, db, user, calendar, ct);
        }).DisableAntiforgery(); // signed in by a header, which no other site can send
        compliance.MapGet("/incidents/{id:guid}/files/{fileId:guid}", async (Guid id, Guid fileId, HrmsDbContext db, IncidentService service, HttpContext http, CancellationToken ct) =>
        {
            await service.OpenAsync(id, ct);
            return await SendAsync(FileOwner.Incident, id, fileId, false, db, http, ct);
        });
    }

    public static void MapCases(this RouteGroupBuilder compliance)
    {
        var cases = compliance.MapGroup("/cases");
        cases.MapGet("/", async (HrmsDbContext db, DisciplineService service, IEmployeeDirectory employees, ICurrentUser user, BusinessCalendar calendar, CancellationToken ct, Guid? employmentId = null) =>
        {
            if (!service.IsHandler)
                throw new ForbiddenException("You do not have permission for this action.");
            var rows = await db.Set<Discipline>().AsNoTracking().Where(d => (user.EmploymentId == null || d.EmploymentId != user.EmploymentId) && (employmentId == null || d.EmploymentId == employmentId)).OrderByDescending(d => d.Id).Take(500).ToListAsync(ct);
            var names = await employees.NamesAsync(rows.Select(d => d.EmploymentId).Distinct().ToList(), ct);
            return new { Settings = await service.SettingsAsync(ct), CanSet = user.IsInRole(Roles.HrHead), Items = rows.Select(d => new { d.Id, d.Number, Name = names.GetValueOrDefault(d.EmploymentId), d.On, State = d.State.ToString(), Outcome = d.Outcome?.ToString(), d.AnswerBy, d.CountsUntil, IsLate = d.State == DisciplineState.Noticed && d.AnswerBy < calendar.Today }) };
        });
        cases.MapPost("/", async (RaiseBody body, DisciplineService service, CancellationToken ct) =>
        {
            var (id, number) = await service.RaiseAsync(body, ct);
            return Created(new { Id = service.IsHandler ? id : (Guid?)null, Number = number });
        });
        cases.MapPut("/settings", async (ComplianceSettingsData body, HrmsDbContext db, ICurrentUser user, CancellationToken ct) =>
        {
            user.RequireRole(Roles.HrHead);
            (await db.Set<ComplianceSettings>().SingleAsync(ct)).Set(body);
            await db.SaveChangesAsync(ct);
            return body;
        });
        cases.MapGet("/{id:guid}", async (Guid id, HrmsDbContext db, DisciplineService service, IEmployeeDirectory employees, IWorkflowService workflow, ICurrentUser user, BusinessCalendar calendar, CancellationToken ct) =>
        {
            var (d, isMine) = await service.OpenAsync(id, ct);
            var isDecided = d.State is DisciplineState.Decided or DisciplineState.Appealed or DisciplineState.Final;
            var shows = !isMine || isDecided; // a proposal is not for the employee
            var today = calendar.Today;
            var earlier = isMine ? [] : await db.Set<Discipline>().AsNoTracking().Where(e => e.EmploymentId == d.EmploymentId && e.Id != id && e.CountsUntil >= today).Select(e => new { e.Id, e.Number, Outcome = e.Outcome.ToString(), e.DecidedOn, e.CountsUntil }).ToArrayAsync(ct);
            var status = !isMine && d.RequestId is { } request && (await workflow.StatusesAsync([request], ct)).TryGetValue(request, out var s) ? s.ToString() : null;
            return new
            {
                d.Id, d.Number, d.EmploymentId, Name = (await employees.NamesAsync([d.EmploymentId], ct)).GetValueOrDefault(d.EmploymentId), IsMine = isMine, State = isMine && d.State == DisciplineState.Proposed ? nameof(DisciplineState.Answered) : d.State.ToString(), d.On, Text = isMine ? null : d.Text, RaisedBy = isMine ? null : d.RaisedBy,
                d.Notice, d.NoticedOn, d.AnswerBy, d.Answer, d.AnsweredOn, d.HearingAt, d.HearingPlace, HearingNotes = isMine ? null : d.HearingNotes, Outcome = shows ? d.Outcome?.ToString() : null, Reason = shows || d.State == DisciplineState.Dropped ? d.Reason : null, RequestId = isMine ? null : d.RequestId, RequestStatus = status,
                d.DecidedOn, d.CountsUntil, d.AppealBy, CanAppeal = isMine && d.State == DisciplineState.Decided && d.AppealBy >= today && d.Outcome != DisciplineOutcome.NoAction, d.Appeal, d.AppealAnswer, AppealDecidedBy = d.AppealDecidedBy, CanAnswerAppeal = !isMine && d.State == DisciplineState.Appealed && d.ProposedByUserId != user.UserId,
                Earlier = earlier, Files = await FilesAsync(FileOwner.Discipline, id, isMine, db, ct),
            };
        });
        cases.MapPost("/{id:guid}/notice", (Guid id, NoticeBody body, DisciplineService service, CancellationToken ct) => Done(id, service.NoticeAsync(id, body, ct)));
        cases.MapPost("/{id:guid}/drop", (Guid id, TextBody body, DisciplineService service, CancellationToken ct) => Done(id, service.DropAsync(id, body, ct)));
        cases.MapPost("/{id:guid}/answer", (Guid id, TextBody body, DisciplineService service, CancellationToken ct) => Done(id, service.AnswerAsync(id, body, ct)));
        cases.MapPost("/{id:guid}/hearing", (Guid id, HearingBody body, DisciplineService service, CancellationToken ct) => Done(id, service.HearingAsync(id, body, ct)));
        cases.MapPost("/{id:guid}/propose", (Guid id, ProposalBody body, DisciplineService service, CancellationToken ct) => Done(id, service.ProposeAsync(id, body, ct)));
        cases.MapPost("/{id:guid}/appeal", (Guid id, TextBody body, DisciplineService service, CancellationToken ct) => Done(id, service.AppealAsync(id, body, ct)));
        cases.MapPost("/{id:guid}/appeal-answer", (Guid id, AppealAnswerBody body, DisciplineService service, CancellationToken ct) => Done(id, service.AnswerAppealAsync(id, body, ct)));
        cases.MapPost("/{id:guid}/files", async (Guid id, IFormFile file, [FromForm] bool? isShared, HrmsDbContext db, DisciplineService service, ICurrentUser user, BusinessCalendar calendar, CancellationToken ct) =>
        {
            var (_, isMine) = await service.OpenAsync(id, ct);
            return await AddFileAsync(FileOwner.Discipline, id, file, isMine || isShared == true, db, user, calendar, ct);
        }).DisableAntiforgery(); // signed in by a header, which no other site can send
        cases.MapGet("/{id:guid}/files/{fileId:guid}", async (Guid id, Guid fileId, HrmsDbContext db, DisciplineService service, HttpContext http, CancellationToken ct) =>
        {
            var (_, isMine) = await service.OpenAsync(id, ct);
            return await SendAsync(FileOwner.Discipline, id, fileId, isMine, db, http, ct);
        });
    }

    public static void MapReports(this RouteGroupBuilder compliance)
    {
        compliance.MapGet("/policies", async (DutyService duties, IPolicyConfirmations policies, IEmployeeDirectory employees, CancellationToken ct) =>
        {
            duties.RequireOfficer();
            var state = await policies.StateAsync(ct);
            var people = (await employees.EveryoneAsync(ct)).ToDictionary(p => p.Id);
            return state.Select(p => new { p.PolicyId, p.Title, p.Version, p.Since, p.Needed, p.Confirmed, MissingCount = p.Missing.Count, Missing = p.Missing.Select(people.GetValueOrDefault).OfType<EmployeeInfo>().OrderBy(e => e.Department).ThenBy(e => e.FullName).Take(200).Select(e => new { e.Id, e.EmployeeNo, e.FullName, e.Department }) });
        });
        compliance.MapPost("/policies/{id:guid}/remind", async (Guid id, HrmsDbContext db, DutyService duties, IPolicyConfirmations policies, IAccountDirectory accounts, INotifications notifications, CancellationToken ct) =>
        {
            duties.RequireOfficer();
            var policy = (await policies.StateAsync(ct)).SingleOrDefault(p => p.PolicyId == id) ?? throw new NotFoundException("Policy");
            var found = await accounts.FindAsync(policy.Missing, [], ct);
            await notifications.SendUnlessUnreadAsync(new("PolicyToConfirm", policy.Title, "", $"/policies/{id}"), found.Select(a => a.UserId).ToList(), ct);
            await db.SaveChangesAsync(ct);
            return new { Told = found.Count };
        });
        compliance.MapGet("/overview", async (HrmsDbContext db, DutyService duties, DisciplineService cases, IPolicyConfirmations policies, ICurrentUser user, BusinessCalendar calendar, CancellationToken ct) =>
        {
            if (!user.IsInRole(Roles.Management) && !cases.IsHandler)
                duties.RequireOfficer();
            var today = calendar.Today;
            var (yearAgo, moment) = (today.AddYears(-1), calendar.LocalNow.AddYears(-1));
            var tasks = await db.Set<DutyTask>().AsNoTracking().Where(t => t.Due >= yearAgo && t.Due <= today).Select(t => new { t.Due, t.State, t.DoneOn }).ToListAsync(ct);
            var needed = tasks.Where(t => t.State != DutyState.NotNeeded).ToList();
            var incidents = await db.Set<Incident>().AsNoTracking().Where(i => i.At >= moment).ToListAsync(ct);
            var lastAccident = await db.Set<Incident>().Where(i => i.Kind == IncidentKind.Accident).MaxAsync(i => (DateTime?)i.At, ct);
            var state = await policies.StateAsync(ct);
            return new
            {
                Late = await db.Set<DutyTask>().CountAsync(t => t.State == DutyState.Open && t.Due < today, ct), Next30 = await db.Set<DutyTask>().CountAsync(t => t.State == DutyState.Open && t.Due >= today && t.Due <= today.AddDays(30), ct),
                InTime = needed.Count == 0 ? null : (int?)Math.Round(100.0 * needed.Count(t => t.DoneOn <= t.Due) / needed.Count),
                PoliciesConfirmed = state.Sum(p => p.Needed) is > 0 and var all ? (int?)Math.Round(100.0 * state.Sum(p => p.Confirmed) / all) : null,
                Incidents = incidents.Count, IncidentsOpen = incidents.Count(i => i.State != IncidentState.Closed), Hurt = incidents.Sum(i => i.Hurt), LostDays = incidents.Sum(i => i.LostDays), DaysSinceAccident = lastAccident is { } at ? (int?)(today.DayNumber - DateOnly.FromDateTime(at).DayNumber) : null,
                ByKind = incidents.GroupBy(i => i.Kind).OrderByDescending(g => g.Count()).Select(g => new { Kind = g.Key.ToString(), Count = g.Count() }),
                Months = Enumerable.Range(0, 12).Select(n => new DateOnly(today.Year, today.Month, 1).AddMonths(n - 11)).Select(m => new { Month = m, Count = incidents.Count(i => i.At.Year == m.Year && i.At.Month == m.Month) }),
                // Numbers of cases only for those who may read them, and for the management.
                Discipline = cases.IsHandler || user.IsInRole(Roles.Management) ? (await db.Set<Discipline>().Where(d => d.On >= yearAgo).Select(d => new { d.State, d.Outcome }).ToListAsync(ct)) is var found
                    ? new { Total = found.Count, Open = found.Count(d => d.State is not (DisciplineState.Final or DisciplineState.Dropped)), Outcomes = found.Where(d => d.Outcome is not null && d.State is DisciplineState.Decided or DisciplineState.Appealed or DisciplineState.Final).GroupBy(d => d.Outcome).Select(g => new { Outcome = g.Key.ToString(), Count = g.Count() }) } : null : null,
            };
        });
    }
}

/// <summary>Finished disciplinary cases of people who left.</summary>
internal sealed class CaseRetention(HrmsDbContext db, IEmployeeDirectory employees) : IRetention
{
    public IReadOnlyList<string> Kinds => ["discipline"];

    public async Task<int> CountAsync(string kind, DateOnly before, IReadOnlySet<Guid> held, CancellationToken ct) => await (await DueAsync(before, held, ct)).CountAsync(ct);

    public async Task<int> DeleteAsync(string kind, DateOnly before, IReadOnlySet<Guid> held, CancellationToken ct)
    {
        var due = await DueAsync(before, held, ct);
        await db.Set<ComplianceFile>().Where(f => f.Owner == FileOwner.Discipline && due.Any(d => d.Id == f.OwnerId)).ExecuteDeleteAsync(ct);
        return await due.ExecuteDeleteAsync(ct);
    }

    private async Task<IQueryable<Discipline>> DueAsync(DateOnly before, IReadOnlySet<Guid> held, CancellationToken ct)
    {
        var left = (await employees.LeftBeforeAsync(before, ct)).Except(held).ToList();
        return db.Set<Discipline>().Where(d => left.Contains(d.EmploymentId) && (d.State == DisciplineState.Final || d.State == DisciplineState.Dropped));
    }
}
