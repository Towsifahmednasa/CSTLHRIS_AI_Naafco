using System.Text.Json;
using Hrms.Contracts;
using Hrms.Platform;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Hrms.Workflow;

public sealed class WorkflowModel : IModuleModel
{
    public void Configure(ModelBuilder model)
    {
        model.Entity<WorkflowDefinition>(d =>
        {
            d.ToTable("WorkflowDefinition", "wf");
            d.HasIndex(x => new { x.TenantId, x.TransactionType, x.Version }).IsUnique();
            d.HasIndex(x => new { x.TenantId, x.TransactionType }).IsUnique().HasFilter("[IsActive] = 1")
                .HasDatabaseName("UX_WorkflowDefinition_OneActive");
            d.Property(x => x.Steps).HasMaxLength(-1).HasConversion(
                steps => JsonSerializer.Serialize(steps, JsonSerializerOptions.Default),
                json => JsonSerializer.Deserialize<List<StepRule>>(json, JsonSerializerOptions.Default)!,
                new Microsoft.EntityFrameworkCore.ChangeTracking.ValueComparer<List<StepRule>>(
                    (a, b) => a!.SequenceEqual(b!), steps => steps.Count, steps => steps.ToList()));
        });
        model.Entity<WorkflowRequest>(r =>
        {
            r.ToTable("WorkflowRequest", "wf");
            r.Property(x => x.PayloadJson).HasMaxLength(-1);
            r.Property(x => x.RowVersion).IsRowVersion();
            r.HasIndex(x => new { x.TenantId, x.RequestedBy, x.IdempotencyKey }).IsUnique().HasFilter("[IdempotencyKey] IS NOT NULL");
            r.HasIndex(x => new { x.TenantId, x.Status });
            r.HasOne<WorkflowDefinition>().WithMany().HasForeignKey(x => x.DefinitionId).OnDelete(DeleteBehavior.Restrict);
            r.HasMany(x => x.Tasks).WithOne().HasForeignKey(x => x.RequestId).OnDelete(DeleteBehavior.Restrict);
            r.HasMany(x => x.Events).WithOne().HasForeignKey(x => x.RequestId).OnDelete(DeleteBehavior.Restrict);
            r.Ignore(x => x.ActiveTasks);
        });
        model.Entity<WorkflowTask>(t =>
        {
            t.ToTable("WorkflowTask", "wf");
            t.Property(x => x.Comment).HasMaxLength(1000);
            t.Ignore(x => x.DueAt);
            t.HasIndex(x => new { x.TenantId, x.State });
            t.HasIndex(x => new { x.TenantId, x.DecidedBy });
        });
        model.Entity<WorkflowEvent>(e =>
        {
            e.ToTable("WorkflowEvent", "wf");
            e.Property(x => x.Comment).HasMaxLength(1000);
        });
        model.Entity<Delegation>(d =>
        {
            d.ToTable("Delegation", "wf");
            d.HasIndex(x => new { x.TenantId, x.ToUserId });
            d.HasIndex(x => new { x.TenantId, x.FromUserId });
        });
        model.Entity<NoticeEmailChoice>(c =>
        {
            c.ToTable("NoticeEmailChoice", "wf");
            c.HasIndex(x => new { x.TenantId, x.UserId }).IsUnique();
        });
        model.Entity<Notification>(n =>
        {
            n.ToTable("Notification", "wf");
            n.HasIndex(x => new { x.TenantId, x.UserId, x.ReadAt });
        });
    }
}

public sealed record DecisionBody(string PayloadHash, string? Comment);
public sealed record WithdrawBody(string? Comment);
public sealed record ReassignBody(Guid TaskId, Guid EmploymentId, string? Comment);
public sealed record DefinitionBody(List<StepRule> Steps);
public sealed record TryBody(List<StepRule>? Steps, Guid EmploymentId, bool ByThemselves = true, Dictionary<string, string>? Facts = null);
public sealed record DelegationBody(Guid? FromEmploymentId, Guid ToEmploymentId, DateOnly Start, DateOnly End, string? Note);
public sealed record EmailChoiceBody(bool IsOn);
public sealed record ReadBody(List<Guid>? Ids);

public static class WorkflowModule
{
    public static IServiceCollection AddWorkflow(this IServiceCollection services) => services
        .AddSingleton<IModuleModel, WorkflowModel>()
        .AddScoped<WorkflowService>()
        .AddScoped<INotifications, Notifications>()
        .AddScoped<IBackgroundWork, NoticeEmails>()
        .AddScoped<IBackgroundWork, LateSteps>()
        .AddScoped<IAssistantTools, WorkflowTools>()
        .AddScoped<ISetupSteps, WorkflowChecks>()
        .AddScoped<IOpenMatters, WaitingRequests>()
        .AddScoped<ISearch, RequestSearch>()
        .AddScoped<IWorkflowService>(provider => provider.GetRequiredService<WorkflowService>());

    public static void MapWorkflow(this IEndpointRouteBuilder api)
    {
        api.MapMatters();
        api.MapSearch();
        var approvals = api.MapGroup("/approvals").WithTags("Approvals");

        approvals.MapGet("/inbox", async (WorkflowService service, CancellationToken ct) =>
        {
            var seats = await service.SeatsAsync(ct);
            return (await service.InboxAsync(ct)).Select(r => (Request: r, Turn: r.Turn(seats)!.Value)).Select(x => new
            {
                x.Request.Id, x.Request.TransactionType, x.Request.SubjectName, x.Request.RequestedByName, x.Request.RequestedAt,
                x.Request.PayloadHash, Short = service.IsShort(x.Request) ? JsonSerializer.Deserialize<JsonElement>(x.Request.PayloadJson) : (JsonElement?)null,
                x.Turn.Task.DueAt, ForName = x.Turn.Seat == seats[0] ? null : x.Turn.Seat.Name,
            });
        });

        approvals.MapGet("/decided", async (HrmsDbContext db, ICurrentUser user, CancellationToken ct) =>
            await db.Set<WorkflowRequest>().Where(r => r.Tasks.Any(t => t.DecidedBy == user.UserId))
                .OrderByDescending(r => r.Tasks.Where(t => t.DecidedBy == user.UserId).Max(t => t.DecidedAt)).Take(200)
                .Select(r => new { r.Id, r.TransactionType, r.SubjectName, r.RequestedByName, r.RequestedAt, r.Status }).ToListAsync(ct));

        // HR sees where everything stands, and what is late.
        approvals.MapGet("/open", async (HrmsDbContext db, ICurrentUser user, IEmployeeDirectory employees, CancellationToken ct) =>
        {
            user.RequireRole(Roles.HrAdmin, Roles.HrHead);
            var open = await db.Set<WorkflowRequest>().AsNoTracking().Include(r => r.Tasks).Where(r => r.Status == RequestStatus.Pending)
                .OrderBy(r => r.RequestedAt).Take(500).ToListAsync(ct);
            var names = await employees.NamesAsync(open.SelectMany(r => r.ActiveTasks).Select(t => t.ApproverEmploymentId).OfType<Guid>().Distinct().ToList(), ct);
            return open.Select(r => new
            {
                r.Id, r.TransactionType, r.SubjectName, r.RequestedByName, r.RequestedAt, DueAt = r.ActiveTasks.Min(t => t.DueAt),
                WaitingFor = r.ActiveTasks.Select(t => new { Role = t.ApproverRole, Name = t.ApproverEmploymentId is { } id ? names.GetValueOrDefault(id) : null }),
            });
        });

        approvals.MapGet("/mine", async (HrmsDbContext db, ICurrentUser user, CancellationToken ct) =>
            await db.Set<WorkflowRequest>().Where(r => r.RequestedBy == user.UserId).OrderByDescending(r => r.RequestedAt).Take(200)
                .Select(r => new { r.Id, r.TransactionType, r.SubjectName, r.RequestedByName, r.RequestedAt, r.Status }).ToListAsync(ct));

        approvals.MapGet("/{id:guid}", async (
            Guid id, WorkflowService service, IEmployeeDirectory employees, ICurrentUser user, CancellationToken ct) =>
        {
            var request = await service.Load(id, ct);
            // Somebody with no part in the request is told that it does not exist.
            var seats = await service.SeatsAsync(ct);
            var oversees = service.Oversees(request);
            if (!service.CanOpen(request, seats))
                throw new NotFoundException("Request");
            var turn = request.Turn(seats);
            var names = await employees.NamesAsync(request.Tasks.Select(t => t.ApproverEmploymentId).OfType<Guid>().Distinct().ToList(), ct);
            return new
            {
                request.Id, request.SubjectName, request.SubjectId, request.TransactionType, request.Status, request.Revision,
                request.RequestedByName, request.RequestedAt, request.PayloadHash, IsMine = request.IsRequester(user),
                Payload = JsonSerializer.Deserialize<JsonElement>(request.PayloadJson),
                CanDecide = turn is not null, DecideFor = turn is { } mine && mine.Seat != seats[0] ? mine.Seat.Name : null,
                CanWithdraw = request.Status is RequestStatus.Pending or RequestStatus.Returned && (oversees || request.IsRequester(user)),
                CanReassign = request.Status == RequestStatus.Pending && oversees && !request.Concerns(user.UserId, user.EmploymentId),
                Events = request.Events.OrderBy(e => e.At).Select(e => new { e.Kind, e.At, e.ByName, e.From, e.To, e.Comment }),
                Steps = request.Tasks.OrderBy(t => t.Revision).ThenBy(t => t.Order).ThenBy(t => t.Id).Select(t => new
                {
                    t.Id, t.Revision, t.Order, t.ApproverRole, t.State, t.DecidedByName, t.DecidedForName, t.DecidedAt, t.Comment, t.DueAt,
                    ApproverName = t.ApproverEmploymentId is { } approver ? names.GetValueOrDefault(approver) : null,
                }),
            };
        });

        foreach (var decision in Enum.GetValues<Decision>())
        {
            approvals.MapPost($"/{{id:guid}}/{decision.ToString().ToLowerInvariant()}",
                async (Guid id, DecisionBody body, WorkflowService service, CancellationToken ct) =>
                    new { Status = await service.DecideAsync(id, decision, body.PayloadHash, body.Comment, ct) });
        }

        approvals.MapPost("/{id:guid}/withdraw", async (Guid id, WithdrawBody body, WorkflowService service, CancellationToken ct) =>
        {
            await service.WithdrawAsync(id, body.Comment, ct);
            return new { Status = RequestStatus.Withdrawn };
        });

        approvals.MapPost("/{id:guid}/reassign", async (Guid id, ReassignBody body, WorkflowService service, CancellationToken ct) =>
        {
            await service.ReassignAsync(id, body.TaskId, body.EmploymentId, body.Comment, ct);
            return new { Id = id };
        });

        var delegations = api.MapGroup("/delegations").WithTags("Delegations");

        delegations.MapGet("/", async (HrmsDbContext db, ICurrentUser user, BusinessCalendar calendar, CancellationToken ct) =>
        {
            var (today, all) = (calendar.Today, user.IsInRole(Roles.HrAdmin));
            return await db.Set<Delegation>().Where(d => all || d.FromUserId == user.UserId || d.ToUserId == user.UserId)
                .OrderByDescending(d => d.Start).ThenBy(d => d.FromName).Take(200)
                .Select(d => new
                {
                    d.Id, d.FromName, d.ToName, d.Start, d.End, d.Note, d.MadeByName, d.WithRoles, IsRunning = d.EndedAt == null && d.Start <= today && d.End >= today,
                    CanStop = d.EndedAt == null && d.End >= today && (all || d.FromUserId == user.UserId),
                }).ToListAsync(ct);
        });

        delegations.MapPost("/", async (DelegationBody body, WorkflowService service, CancellationToken ct) => Results.Json(
            new { Id = await service.DelegateAsync(body.FromEmploymentId, body.ToEmploymentId, body.Start, body.End, body.Note, ct) }, statusCode: StatusCodes.Status201Created));

        delegations.MapPost("/{id:guid}/stop", async (Guid id, WorkflowService service, CancellationToken ct) =>
        {
            await service.StopDelegationAsync(id, ct);
            return new { Id = id };
        });

        var notifications = api.MapGroup("/notifications").WithTags("Notifications");

        notifications.MapGet("/", async (HrmsDbContext db, ICurrentUser user, ICompany company, CancellationToken ct) =>
        {
            var mine = db.Set<Notification>().Where(n => n.UserId == user.UserId).ThatOpen(await company.OffAsync(ct));
            return new
            {
                Unread = await mine.CountAsync(n => n.ReadAt == null, ct),
                Items = await mine.OrderByDescending(n => n.At).ThenByDescending(n => n.Id).Take(50)
                    .Select(n => new { n.Id, n.Kind, n.Topic, n.Name, n.Link, n.At, IsRead = n.ReadAt != null }).ToListAsync(ct),
            };
        });

        notifications.MapPost("/read", async (ReadBody body, HrmsDbContext db, ICurrentUser user, TimeProvider clock, CancellationToken ct) =>
        {
            var now = clock.GetUtcNow();
            return new
            {
                Read = await db.Set<Notification>().Where(n => n.UserId == user.UserId && n.ReadAt == null && (body.Ids == null || body.Ids.Contains(n.Id)))
                    .ExecuteUpdateAsync(set => set.SetProperty(n => n.ReadAt, now), ct),
            };
        });

        notifications.MapGet("/email", async (HrmsDbContext db, ICurrentUser user, IEmail email, IEmployeeDirectory employees, CancellationToken ct) => new
        {
            // Whoever has no address, or no mail server, has nothing to choose.
            CanChoose = email.IsOn && user.EmploymentId is { } me && (await employees.EmailsAsync([me], ct)).Count > 0,
            IsOn = await db.Set<NoticeEmailChoice>().Where(c => c.UserId == user.UserId).Select(c => (bool?)c.IsOn).SingleOrDefaultAsync(ct) ?? true,
        });
        notifications.MapPut("/email", async (EmailChoiceBody body, HrmsDbContext db, ICurrentUser user, CancellationToken ct) =>
        {
            var choice = await db.Set<NoticeEmailChoice>().SingleOrDefaultAsync(c => c.UserId == user.UserId, ct);
            if (choice is null)
                db.Add(choice = new NoticeEmailChoice(user.UserId));
            choice.IsOn = body.IsOn;
            await db.SaveChangesAsync(ct);
            return new { choice.IsOn };
        });

        var definitions = api.MapGroup("/workflow-definitions").WithTags("Workflow definitions");

        definitions.MapGet("/", async (
            HrmsDbContext db, ICurrentUser user, WorkflowService service, IEmployeeDirectory employees, IPositionDirectory positions, CancellationToken ct) =>
        {
            user.RequireRole(Roles.HrAdmin, Roles.HrHead);
            var all = await db.Set<WorkflowDefinition>().AsNoTracking().OrderBy(d => d.TransactionType).ThenByDescending(d => d.Version).ToListAsync(ct);
            var targets = all.SelectMany(d => d.Steps).Select(s => s.TargetId).OfType<Guid>().Distinct().ToList();
            var people = await employees.NamesAsync(targets, ct);
            var seats = await positions.GetAsync(targets, ct);
            return all.Select(d => new
            {
                d.Id, d.TransactionType, d.Version, d.IsActive, Facts = service.Facts(d.TransactionType), d.Steps,
                TargetNames = d.Steps.Select(s => s.TargetId).OfType<Guid>().Distinct()
                    .ToDictionary(id => id, id => people.GetValueOrDefault(id) ?? seats.GetValueOrDefault(id)?.Title),
            });
        });

        // Changes nothing: shows who would decide.
        definitions.MapPost("/{transactionType}/try", (string transactionType, TryBody body, WorkflowService service, CancellationToken ct) =>
            service.TryAsync(transactionType, body.Steps ?? [], body.EmploymentId, body.ByThemselves, body.Facts, ct));

        definitions.MapPut("/{transactionType}", async (string transactionType, DefinitionBody body, WorkflowService service, CancellationToken ct) =>
        {
            var next = await service.ChangeDefinitionAsync(transactionType, body.Steps ?? [], ct);
            return new { next.Id, next.Version };
        });
    }
}
