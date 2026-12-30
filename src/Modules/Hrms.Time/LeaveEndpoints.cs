using Hrms.Contracts;
using Hrms.Platform;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;

namespace Hrms.Time;

public sealed record AdjustmentBody(Guid EmploymentId, Guid LeaveTypeId, int Year, decimal Days, string? Note);
public sealed record ReturnBody(DateOnly BackOn);
public sealed record NewLeaveType(string Code, LeaveTypeRules Rules);

internal static class LeaveEndpoints
{
    public static void MapLeave(this RouteGroupBuilder leave)
    {
        // For the form: what the caller may ask for. HR also sees what only HR enters.
        leave.MapGet("/types", async (HrmsDbContext db, LeaveService service, IEmployeeDirectory employees, CancellationToken ct) =>
        {
            var hr = await employees.HrScopeAsync(ct);
            return (await db.Set<LeaveType>().AsNoTracking().OrderBy(t => t.Code).ToListAsync(ct))
                .Where(t => t.Rules.IsActive && (hr.IsAll || hr.People.Count > 0 || !t.Rules.OnlyThroughHr))
                .Select(t => new { t.Id, t.Code, Name = service.Name(t), t.IsLimited, t.Rules.IsPaid, t.Rules.AllowsHalfDay, t.Rules.DocumentAfterDays, t.Rules.NoticeDays, t.Rules.EncashLimit });
        });

        leave.MapPost("/types", (NewLeaveType body, HrmsDbContext db, ICurrentUser user, CancellationToken ct) =>
            TimeSetup.Add(new LeaveType(TimeModule.Text(body.Code), Clean(body.Rules)), db, user, ct));
        leave.MapPut("/types/{id:guid}", (Guid id, LeaveTypeRules body, HrmsDbContext db, ICurrentUser user, CancellationToken ct) =>
            TimeSetup.Change<LeaveType>(id, t => t.Set(Clean(body)), db, user, ct));

        leave.MapGet("/balances", async (
            LeaveService service, IEmployeeDirectory employees, ICurrentUser user, BusinessCalendar calendar, CancellationToken ct, Guid? employmentId = null, int? year = null) =>
        {
            var person = await employees.GetVisibleAsync(employmentId ?? user.EmploymentId ?? default, calendar.Today, ct);
            return await service.BalancesAsync(person.Id, year ?? calendar.Today.Year, ct);
        });

        // The lines behind one balance.
        leave.MapGet("/entries", async (
            Guid leaveTypeId, HrmsDbContext db, IEmployeeDirectory employees, ICurrentUser user, BusinessCalendar calendar, CancellationToken ct, Guid? employmentId = null, int? year = null) =>
        {
            var person = await employees.GetVisibleAsync(employmentId ?? user.EmploymentId ?? default, calendar.Today, ct);
            var of = year ?? calendar.Today.Year;
            return await db.Set<LeaveEntry>().Where(e => e.EmploymentId == person.Id && e.LeaveTypeId == leaveTypeId && e.Year == of).OrderBy(e => e.At).ThenBy(e => e.Id)
                .Select(e => new { e.Id, e.Kind, e.Days, e.At, e.Note }).ToListAsync(ct);
        });

        // Everybody that the caller may see, a page at a time.
        leave.MapGet("/balances/all", async (
            LeaveService service, IEmployeeDirectory employees, BusinessCalendar calendar, CancellationToken ct, int? year = null, string? search = null, int page = 1) =>
        {
            const int pageSize = 50;
            var (total, people) = await employees.VisibleAsync(calendar.Today, search, (Math.Max(page, 1) - 1) * pageSize, pageSize, ct);
            var balances = await service.BalancesAsync(people.Select(p => p.Id).ToList(), year ?? calendar.Today.Year, ct);
            return new { Total = total, PageSize = pageSize, Items = people.Select(p => new { p.Id, p.EmployeeNo, p.FullName, p.Department, Balances = balances[p.Id] }) };
        });

        leave.MapGet("/balances.xlsx", async (LeaveService service, IEmployeeDirectory employees, ICurrentUser user, BusinessCalendar calendar, CancellationToken ct, int? year = null) =>
        {
            if (user.PositionsAs(Roles.HrAdmin, Roles.HrHead).Count == 0)
                user.RequireRole(Roles.HrAdmin, Roles.HrHead);
            var of = year ?? calendar.Today.Year;
            var (_, people) = await employees.VisibleAsync(calendar.Today, null, 0, int.MaxValue, ct);
            var balances = await service.BalancesAsync(people.Select(p => p.Id).ToList(), of, ct);
            var rows = people.SelectMany(p => balances[p.Id].Where(b => b.IsLimited || b.Taken != 0)
                .Select(b => new object?[] { p.EmployeeNo, p.FullName, p.Department, b.Name, b.Given, b.Taken, b.Encashed, b.Pending, b.IsLimited ? b.Balance : null }));
            return Excel.File($"leave-{of}", ["Employee no.", "Name", "Department", "Leave", "Given", "Taken", "Paid out", "Asked for", "Balance"], rows);
        });

        // Without an employee: everybody this person may see. For lists and for the calendar.
        leave.MapGet("/requests", async (
            DateOnly from, DateOnly to, HrmsDbContext db, IEmployeeDirectory employees, IWorkflowService workflow, LeaveService service, ICurrentUser user, BusinessCalendar calendar,
            CancellationToken ct, Guid? employmentId = null) =>
        {
            if (to.DayNumber - from.DayNumber is < 0 or > 400)
                throw new DomainException("leave.dates", "The last day cannot be before the first day.");
            var people = employmentId is { } one
                ? [await employees.GetVisibleAsync(one, calendar.Today, ct)]
                : (await employees.VisibleBetweenAsync(from, to, null, 0, int.MaxValue, ct)).Items;
            var names = people.ToDictionary(p => p.Id, p => p.FullName);
            var hr = await employees.HrScopeAsync(ct);
            var all = hr.IsAll && employmentId is null;
            var ids = all ? [] : names.Keys.ToList();
            var types = await db.Set<LeaveType>().AsNoTracking().ToDictionaryAsync(t => t.Id, ct);
            var rows = await db.Set<LeaveRequest>().AsNoTracking().Where(r => (all || ids.Contains(r.EmploymentId)) && r.From <= to && r.To >= from)
                .OrderByDescending(r => r.From).Take(1000).ToListAsync(ct);
            var statuses = await workflow.StatusesAsync(rows.Select(r => r.RequestId).ToList(), ct);
            return rows.Where(r => names.ContainsKey(r.EmploymentId)).Select(r => new
            {
                r.Id, r.EmploymentId, Employee = names[r.EmploymentId], r.LeaveTypeId, Type = service.Name(types[r.LeaveTypeId]), r.From, r.To, r.IsHalfDay, r.Days, r.RequestId,
                r.ReturnedOn, HasDocument = r.DocumentId is not null,
                Status = r.State == LeaveState.Cancelled ? "Cancelled" : statuses[r.RequestId].ToString(),
                // The reason can be private, such as an illness: a manager reads it only in the request they decide.
                Reason = hr.Has(r.EmploymentId) || r.EmploymentId == user.EmploymentId ? r.Reason : null,
                CanCancel = r.State != LeaveState.Cancelled && statuses[r.RequestId] is not RequestStatus.Rejected
                    && (hr.Has(r.EmploymentId) || (r.EmploymentId == user.EmploymentId && (r.State == LeaveState.Submitted || r.From > calendar.Today))),
                CanReturn = r.State == LeaveState.Approved && r.ReturnedOn is null && r.From < calendar.Today && r.EmploymentId != user.EmploymentId,
            });
        });

        leave.MapPost("/requests/check", (LeaveBody body, LeaveService service, CancellationToken ct, Guid? except = null) => service.PreviewAsync(body, except ?? default, ct));

        leave.MapPost("/requests", async (LeaveBody body, LeaveService service, CancellationToken ct) =>
        {
            var (id, requestId) = await service.ApplyAsync(body, ct);
            return Results.Accepted(value: new { Id = id, RequestId = requestId });
        });

        leave.MapPut("/requests/{id:guid}", async (Guid id, LeaveBody body, LeaveService service, CancellationToken ct) =>
        {
            await service.ResubmitAsync(id, body, ct);
            return new { Id = id };
        });

        leave.MapPost("/requests/{id:guid}/cancel", async (Guid id, LeaveService service, CancellationToken ct) =>
        {
            await service.CancelAsync(id, ct);
            return new { Id = id };
        });

        leave.MapPost("/requests/{id:guid}/return", async (Guid id, ReturnBody body, LeaveService service, CancellationToken ct) =>
        {
            await service.ReturnAsync(id, body.BackOn, ct);
            return new { Id = id };
        });

        leave.MapPost("/documents", async (IFormFile file, HrmsDbContext db, ICurrentUser user, BusinessCalendar calendar, CancellationToken ct) =>
        {
            using var memory = new MemoryStream();
            if (file.Length <= LeaveDocument.MaxBytes)
                await file.CopyToAsync(memory, ct);
            var (content, name) = (memory.ToArray(), Path.GetFileName(file.FileName));
            if (content.Length == 0 || name.Length > 200 || (DocumentText.PictureTypeOf(name, content) ?? DocumentText.TypeOf(name, content)) is not { } type || type == DocumentText.Plain)
                throw new DomainException("leave.file", "Choose a PDF, Word (.docx), JPG or PNG file of up to 5 MB.");
            var document = new LeaveDocument(user.EmploymentId, user.UserId, name, type, content, calendar.Now);
            db.Add(document);
            await db.SaveChangesAsync(ct);
            return Results.Json(new { document.Id }, statusCode: StatusCodes.Status201Created);
        }).DisableAntiforgery(); // signed in by a header, which no other site can send

        leave.MapGet("/requests/{id:guid}/document", async (Guid id, HrmsDbContext db, IEmployeeDirectory employees, ICurrentUser user, HttpContext http, CancellationToken ct) =>
        {
            var found = await (from r in db.Set<LeaveRequest>() join d in db.Set<LeaveDocument>() on r.DocumentId equals d.Id
                               where r.Id == id select new { r.EmploymentId, Document = d }).AsNoTracking().SingleOrDefaultAsync(ct);
            if (found is null || (found.EmploymentId != user.EmploymentId && !(await employees.HrScopeAsync(ct)).Has(found.EmploymentId)))
                throw new NotFoundException("Document");
            var document = found.Document;
            http.Response.Headers.XContentTypeOptions = "nosniff";
            return Results.File(document.Content, document.ContentType, document.FileName);
        });

        leave.MapPost("/encashments", async (EncashBody body, LeaveService service, CancellationToken ct) => Results.Accepted(value: new { RequestId = await service.EncashAsync(body, ct) }));
        leave.MapPut("/encashments/{requestId:guid}", async (Guid requestId, EncashBody body, LeaveService service, CancellationToken ct) =>
        {
            await service.ReEncashAsync(requestId, body, ct);
            return new { RequestId = requestId };
        });

        leave.MapPost("/years/{year:int}", async (int year, LeaveService service, CancellationToken ct) =>
        {
            var (given, carried) = await service.OpenYearAsync(year, ct);
            return new { Given = given, Carried = carried };
        });

        leave.MapPost("/adjustments", async (AdjustmentBody body, LeaveService service, CancellationToken ct) =>
        {
            await service.AdjustAsync(body, ct);
            return new { body.EmploymentId };
        });
    }

    private static LeaveTypeRules Clean(LeaveTypeRules rules) => rules with { Name = TimeModule.Text(rules.Name), NameBn = TimeModule.Optional(rules.NameBn) };
}
