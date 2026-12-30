using Hrms.Contracts;
using Hrms.Platform;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;

namespace Hrms.Employees;

public enum ChecklistKind { Onboarding, Offboarding, Other }

public enum TaskOwner { Hr, Manager, Employee }

/// <summary>Something to do for everybody who joins or leaves, counted in days from the first or the last day.</summary>
public sealed class TaskTemplate : TenantEntity
{
    private TaskTemplate() { }

    public TaskTemplate(ChecklistKind kind, string title, string? titleBn, TaskOwner owner, int days)
    {
        if (kind == ChecklistKind.Other)
            throw new DomainException("task.kind", "Choose joining or leaving.");
        Kind = kind;
        Set(title, titleBn, owner, days, true);
    }

    public ChecklistKind Kind { get; private set; }
    public string Title { get; private set; } = "";
    public string? TitleBn { get; private set; }
    public TaskOwner Owner { get; private set; }
    public int Days { get; private set; }
    public bool IsActive { get; private set; }

    public void Set(string title, string? titleBn, TaskOwner owner, int days, bool isActive)
    {
        if (days is < -90 or > 365 || !Enum.IsDefined(owner))
            throw new DomainException("task.days", "Give -90 to 365 days.");
        (Title, TitleBn, Owner, Days, IsActive) = (EmployeeTask.Text(title), string.IsNullOrWhiteSpace(titleBn) ? null : EmployeeTask.Text(titleBn), owner, days, isActive);
    }
}

/// <summary>One thing to do for one employee. A later change of the template leaves it alone.</summary>
public sealed class EmployeeTask : TenantEntity
{
    private EmployeeTask() { }

    public EmployeeTask(Guid employmentId, ChecklistKind kind, string title, string? titleBn, TaskOwner owner, DateOnly dueOn) =>
        (EmploymentId, Kind, Title, TitleBn, Owner, DueOn) = (employmentId, kind, Text(title), titleBn, owner, dueOn);

    public Guid EmploymentId { get; private set; }
    public ChecklistKind Kind { get; private set; }
    public string Title { get; private set; } = "";
    public string? TitleBn { get; private set; }
    public TaskOwner Owner { get; private set; }
    public DateOnly DueOn { get; private set; }
    public DateTimeOffset? DoneAt { get; private set; }
    public string? DoneByName { get; private set; }

    /// <summary>The owner has been told that the day has come.</summary>
    public bool IsReminded { get; internal set; }

    public void Mark(bool done, ICurrentUser user, DateTimeOffset now) => (DoneAt, DoneByName) = (done ? now : null, done ? user.DisplayName : null);

    internal static string Text(string? text) => text?.Trim() is { Length: > 0 and <= 200 } value
        ? value : throw new DomainException("text.invalid", "Enter a name and a code, up to 200 characters.");
}

public sealed record TemplateBody(ChecklistKind Kind, string Title, string? TitleBn, TaskOwner Owner, int Days, bool IsActive = true);
public sealed record TaskBody(string Title, TaskOwner Owner, DateOnly DueOn);
public sealed record DoneBody(bool IsDone);

public sealed class EmployeeTasks(HrmsDbContext db, ICurrentUser user, BusinessCalendar calendar, INotifications notifications, IAccountDirectory accounts) : IBackgroundWork
{
    /// <summary>Copies the list for somebody who joins or leaves. The caller saves.</summary>
    public async Task StartAsync(Guid employmentId, ChecklistKind kind, DateOnly day, CancellationToken ct)
    {
        // Somebody entered long after the day is history being written down, not a person to welcome.
        if (day < calendar.Today.AddDays(-60))
            return;
        db.AddRange((await db.Set<TaskTemplate>().Where(t => t.Kind == kind && t.IsActive).ToListAsync(ct))
            .Select(t => new EmployeeTask(employmentId, kind, t.Title, t.TitleBn, t.Owner, day.AddDays(t.Days))));
    }

    /// <summary>
    /// The tasks of the people that the caller has to do with: everybody for HR, otherwise the caller and those whose
    /// latest manager the caller is. That includes people who have not started yet and people who have left.
    /// </summary>
    private IQueryable<Row> Visible()
    {
        var (isHr, me, within) = (user.IsHr(), user.EmploymentId, user.PositionsAs(Roles.HrAdmin, Roles.HrHead));
        return from t in db.Set<EmployeeTask>()
               join e in db.Set<Employment>() on t.EmploymentId equals e.Id
               let manager = e.Assignments.OrderByDescending(a => a.EffectiveFrom).First().ManagerId
               let hrHere = isHr || within.Contains(e.Assignments.OrderByDescending(a => a.EffectiveFrom).First().PositionId)
               where hrHere || (me != null && (e.Id == me || manager == me))
               select new Row { Task = t, FullName = e.Person.FullName, ManagerId = manager, IsHr = hrHere };
    }

    private sealed class Row
    {
        public required EmployeeTask Task { get; init; }
        public required string FullName { get; init; }
        public Guid? ManagerId { get; init; }

        /// <summary>Whether the caller is HR for this person.</summary>
        public bool IsHr { get; init; }
    }

    private bool IsMine(Row row) => row.Task.Owner switch
    {
        TaskOwner.Hr => row.IsHr,
        TaskOwner.Manager => row.ManagerId is { } manager && manager == user.EmploymentId,
        _ => row.Task.EmploymentId == user.EmploymentId,
    };

    private object View(Row row) => new
    {
        row.Task.Id, row.Task.EmploymentId, row.FullName, row.Task.Kind, Title = user.Language == "bn" ? row.Task.TitleBn ?? row.Task.Title : row.Task.Title,
        row.Task.Owner, row.Task.DueOn, row.Task.DoneAt, row.Task.DoneByName, CanMark = row.IsHr || IsMine(row),
    };

    public async Task<IEnumerable<object>> OfAsync(Guid employmentId, CancellationToken ct) =>
        (await Visible().Where(r => r.Task.EmploymentId == employmentId).OrderBy(r => r.Task.DueOn).ThenBy(r => r.Task.Title).ToListAsync(ct)).Select(View);

    /// <summary>What the caller has to do in the coming month, and what is late.</summary>
    public async Task<IEnumerable<object>> MineAsync(CancellationToken ct)
    {
        var until = calendar.Today.AddDays(30);
        return (await Visible().Where(r => r.Task.DoneAt == null && r.Task.DueOn <= until).OrderBy(r => r.Task.DueOn).Take(500).ToListAsync(ct))
            .Where(r => IsMine(r)).Select(View);
    }

    /// <summary>What is late or due until that day: for HR every task, otherwise the caller's own.</summary>
    internal async Task<List<Matter>> MattersAsync(DateOnly until, CancellationToken ct) =>
        (await Visible().Where(r => r.Task.DoneAt == null && r.Task.DueOn <= until).OrderBy(r => r.Task.DueOn).Take(1000).ToListAsync(ct))
            .Where(r => r.IsHr || IsMine(r)).Select(r => new Matter("Task", user.Language == "bn" ? r.Task.TitleBn ?? r.Task.Title : r.Task.Title, r.FullName,
                IsMine(r) ? null : r.Task.Owner == TaskOwner.Manager ? "Manager" : r.FullName, r.Task.DueOn, $"/employees/{r.Task.EmploymentId}?tab=tasks")).ToList();

    public async Task<Guid> AddAsync(Guid employmentId, TaskBody body, CancellationToken ct)
    {
        var within = user.PositionsAs(Roles.HrAdmin, Roles.HrHead);
        var isManager = user.EmploymentId is { } me && await db.Set<Employment>().AnyAsync(e => e.Id == employmentId
            && e.Assignments.OrderByDescending(a => a.EffectiveFrom).First().ManagerId == me, ct);
        if (!isManager && !await db.Set<Employment>().AnyAsync(e => e.Id == employmentId && within.Contains(e.Assignments.OrderByDescending(a => a.EffectiveFrom).First().PositionId), ct))
            user.RequireRole(Roles.HrAdmin, Roles.HrHead);
        if (!await db.Set<Employment>().AnyAsync(e => e.Id == employmentId, ct))
            throw new NotFoundException("Employee");
        if (!Enum.IsDefined(body.Owner))
            throw new DomainException("task.days", "Choose who does it.");
        var task = new EmployeeTask(employmentId, ChecklistKind.Other, body.Title, null, body.Owner, body.DueOn);
        db.Add(task);
        await db.SaveChangesAsync(ct);
        return task.Id;
    }

    public async Task MarkAsync(Guid id, bool done, CancellationToken ct)
    {
        var row = await Visible().SingleOrDefaultAsync(r => r.Task.Id == id, ct) ?? throw new NotFoundException("Task");
        if (!row.IsHr && !IsMine(row))
            throw new ForbiddenException("This task belongs to somebody else.");
        row.Task.Mark(done, user, calendar.Now);
        await db.SaveChangesAsync(ct);
    }

    public async Task RunAsync(CancellationToken ct)
    {
        var today = calendar.Today;
        foreach (var row in await Visible().Where(r => r.Task.DoneAt == null && !r.Task.IsReminded && r.Task.DueOn <= today).Take(1000).ToListAsync(ct))
        {
            var (task, manager) = (row.Task, row.ManagerId);
            var people = task.Owner == TaskOwner.Employee ? [task.EmploymentId] : task.Owner == TaskOwner.Manager && manager is { } m ? new[] { m } : [];
            // Without a manager HR hears of it.
            var owners = await accounts.FindAsync(people, people.Length == 0 ? [Roles.HrAdmin] : [], ct);
            notifications.Send(new("TaskDue", task.Title, row.FullName, $"/employees/{task.EmploymentId}?tab=tasks"), owners.Select(o => o.UserId).ToList());
            task.IsReminded = true;
        }
        await db.SaveChangesAsync(ct);
    }
}

internal static class TaskEndpoints
{
    public static void MapEmployeeTasks(this IEndpointRouteBuilder api)
    {
        var tasks = api.MapGroup("").WithTags("Employee tasks");
        tasks.MapGet("/employees/{id:guid}/tasks", (Guid id, EmployeeTasks service, CancellationToken ct) => service.OfAsync(id, ct));
        tasks.MapPost("/employees/{id:guid}/tasks", async (Guid id, TaskBody body, EmployeeTasks service, CancellationToken ct) =>
            Results.Json(new { Id = await service.AddAsync(id, body, ct) }, statusCode: StatusCodes.Status201Created));
        tasks.MapGet("/tasks/mine", (EmployeeTasks service, CancellationToken ct) => service.MineAsync(ct));
        tasks.MapPut("/tasks/{id:guid}", async (Guid id, DoneBody body, EmployeeTasks service, CancellationToken ct) =>
        {
            await service.MarkAsync(id, body.IsDone, ct);
            return new { Id = id };
        });

        tasks.MapGet("/task-templates", async (HrmsDbContext db, ICurrentUser user, CancellationToken ct) =>
        {
            user.RequireRole(Roles.HrAdmin, Roles.HrHead);
            return await db.Set<TaskTemplate>().AsNoTracking().OrderBy(t => t.Kind).ThenBy(t => t.Days).ThenBy(t => t.Title)
                .Select(t => new { t.Id, t.Kind, t.Title, t.TitleBn, t.Owner, t.Days, t.IsActive }).ToListAsync(ct);
        });
        tasks.MapPost("/task-templates", async (TemplateBody body, HrmsDbContext db, ICurrentUser user, CancellationToken ct) =>
        {
            user.RequireRole(Roles.HrAdmin);
            var template = new TaskTemplate(body.Kind, body.Title, body.TitleBn, body.Owner, body.Days);
            db.Add(template);
            await db.SaveChangesAsync(ct);
            return Results.Json(new { template.Id }, statusCode: StatusCodes.Status201Created);
        });
        tasks.MapPut("/task-templates/{id:guid}", async (Guid id, TemplateBody body, HrmsDbContext db, ICurrentUser user, CancellationToken ct) =>
        {
            user.RequireRole(Roles.HrAdmin);
            (await db.Set<TaskTemplate>().SingleOrDefaultAsync(t => t.Id == id, ct) ?? throw new NotFoundException("Template"))
                .Set(body.Title, body.TitleBn, body.Owner, body.Days, body.IsActive);
            await db.SaveChangesAsync(ct);
            return new { Id = id };
        });
    }
}
