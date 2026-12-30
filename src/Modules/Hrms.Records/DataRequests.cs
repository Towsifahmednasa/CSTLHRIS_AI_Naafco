using Hrms.Contracts;
using Hrms.Platform;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;

namespace Hrms.Records;

public enum DataWish { Copy, Correct, Delete, Stop }
public enum DataRequestState { Open, Done, Refused }

/// <summary>Somebody asks what is known about them, or wants it corrected or deleted. The register shows that everybody got an answer, and in time.</summary>
public sealed class DataRequest(Guid? employmentId, string name, DataWish wish, string text, DateOnly on, DateOnly due) : TenantEntity
{
    /// <summary>Days to answer. It can be changed for each request.</summary>
    public const int DaysToAnswer = 30;

    /// <summary>Null for somebody who never worked here, such as an applicant.</summary>
    public Guid? EmploymentId { get; private set; } = employmentId;
    [Sensitive] public string Name { get; private set; } = name;
    public DataWish Wish { get; private set; } = wish;
    [Sensitive] public string Text { get; private set; } = text;
    public DateOnly On { get; private set; } = on;
    public DateOnly Due { get; internal set; } = due;
    public DataRequestState State { get; private set; }
    public string? Answer { get; private set; }
    public DateOnly? ClosedOn { get; private set; }
    public string? ClosedBy { get; private set; }

    public void Close(DataRequestState state, string answer, DateOnly on, string by) =>
        (State, Answer, ClosedOn, ClosedBy) = state != DataRequestState.Open && Enum.IsDefined(state) ? (state, answer, on, by) : throw new DomainException("data.state", "Say whether it was done or refused.");
}

/// <param name="Name">Only for somebody without an employee record.</param>
/// <param name="On">When it came. Null: today.</param>
public sealed record DataRequestBody(DataWish Wish, string? Text, Guid? EmploymentId = null, string? Name = null, DateOnly? On = null);
public sealed record DataAnswerBody(DataRequestState State, string? Answer);
public sealed record DataDueBody(DateOnly Due);

internal sealed class DueDataRequests(HrmsDbContext db, ICurrentUser user) : IOpenMatters
{
    public async Task<IReadOnlyList<Matter>> MattersAsync(DateOnly until, CancellationToken ct) => !user.IsHr() ? []
        : (await db.Set<DataRequest>().AsNoTracking().Where(r => r.State == DataRequestState.Open && r.Due <= until && (user.EmploymentId == null || r.EmploymentId != user.EmploymentId)).ToListAsync(ct))
            .Select(r => new Matter("DataRequest", r.Name, null, null, r.Due, "/documents-admin?tab=requests")).ToList();
}

internal static class DataRequestEndpoints
{
    public static void MapDataRequests(this RouteGroupBuilder requests)
    {
        // The own requests, or the whole register for HR.
        requests.MapGet("/", async (HrmsDbContext db, ICurrentUser user, CancellationToken ct, bool all = false) =>
        {
            if (all && !user.IsHr())
                throw new ForbiddenException("You do not have permission for this action.");
            var me = user.EmploymentId;
            return (await db.Set<DataRequest>().AsNoTracking().Where(r => all || (me != null && r.EmploymentId == me)).OrderBy(r => r.State != DataRequestState.Open).ThenBy(r => r.State == DataRequestState.Open ? r.Due : DateOnly.MinValue).ThenByDescending(r => r.ClosedOn).Take(1000).ToListAsync(ct))
                .Select(r => new { r.Id, r.EmploymentId, r.Name, Wish = r.Wish.ToString(), r.Text, r.On, r.Due, State = r.State.ToString(), r.Answer, r.ClosedOn, r.ClosedBy, CanAnswer = all && r.State == DataRequestState.Open && (me == null || r.EmploymentId != me) });
        });
        requests.MapPost("/", async (DataRequestBody body, HrmsDbContext db, IEmployeeDirectory employees, INotifications notifications, IAccountDirectory accounts, ICurrentUser user, BusinessCalendar calendar, CancellationToken ct) =>
        {
            var isMine = body.EmploymentId is null && body.Name is null;
            if (!isMine && !user.IsHr())
                throw new ForbiddenException("You do not have permission for this action.");
            var person = isMine ? user.EmploymentId ?? throw new DomainException("time.no_employee", "This account is not linked to an employee.") : body.EmploymentId;
            var name = person is { } id ? (await employees.NamesAsync([id], ct)).GetValueOrDefault(id) ?? throw new NotFoundException("Employee") : Words.Text(body.Name);
            var on = isMine ? calendar.Today : body.On ?? calendar.Today;
            if (on > calendar.Today || !Enum.IsDefined(body.Wish))
                throw new DomainException("data.day", "Check the day. It cannot be in the future.");
            var request = new DataRequest(person, name, body.Wish, Words.Text(body.Text, 4000), on, on.AddDays(DataRequest.DaysToAnswer));
            db.Add(request);
            if (isMine)
                notifications.Send(new("DataRequestNew", "", name, "/documents-admin?tab=requests"), (await accounts.FindAsync([], [Roles.HrAdmin, Roles.HrHead], ct)).Where(a => a.EmploymentId != person).Select(a => a.UserId).ToList());
            await db.SaveChangesAsync(ct);
            return Results.Json(new { request.Id }, statusCode: StatusCodes.Status201Created);
        });
        requests.MapPost("/{id:guid}/close", async (Guid id, DataAnswerBody body, HrmsDbContext db, INotifications notifications, ICurrentUser user, BusinessCalendar calendar, CancellationToken ct) =>
        {
            var request = await OpenAsync(id, db, user, ct);
            request.Close(body.State, Words.Text(body.Answer, 4000), calendar.Today, user.DisplayName);
            if (request.EmploymentId is { } person)
                await notifications.SendAsync(new("DataRequestAnswered", "", "", "/documents?tab=data"), [person], ct);
            await db.SaveChangesAsync(ct);
            return new { Id = id };
        });
        requests.MapPut("/{id:guid}/due", async (Guid id, DataDueBody body, HrmsDbContext db, ICurrentUser user, CancellationToken ct) =>
        {
            var request = await OpenAsync(id, db, user, ct);
            request.Due = body.Due >= request.On && body.Due <= request.On.AddYears(1) ? body.Due : throw new DomainException("data.due", "The day must be within a year of the request.");
            await db.SaveChangesAsync(ct);
            return new { Id = id };
        });
        requests.MapGet("/register.xlsx", async (HrmsDbContext db, ICurrentUser user, CancellationToken ct) =>
        {
            user.RequireRole(Roles.HrAdmin, Roles.HrHead);
            return Excel.File("data-requests", ["Received", "Name", "Wish", "Text", "Answer by", "Status", "Answered on", "Answered by", "Answer"],
                (await db.Set<DataRequest>().AsNoTracking().OrderBy(r => r.On).ToListAsync(ct)).Select(r => new object?[] { r.On, r.Name, r.Wish.ToString(), r.Text, r.Due, r.State.ToString(), r.ClosedOn, r.ClosedBy, r.Answer }));
        });
    }

    private static async Task<DataRequest> OpenAsync(Guid id, HrmsDbContext db, ICurrentUser user, CancellationToken ct)
    {
        user.RequireRole(Roles.HrAdmin, Roles.HrHead);
        var request = await db.Set<DataRequest>().SingleOrDefaultAsync(r => r.Id == id && r.State == DataRequestState.Open, ct) ?? throw new NotFoundException("Request");
        return request.EmploymentId is null || request.EmploymentId != user.EmploymentId ? request : throw new ForbiddenException("Somebody else has to answer your own request.");
    }
}
