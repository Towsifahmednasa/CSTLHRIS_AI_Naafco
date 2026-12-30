using System.Text.Json;
using Hrms.Contracts;
using Hrms.Platform;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.Extensions.DependencyInjection;

namespace Hrms.Employees;

public sealed class EmployeesModel : IModuleModel
{
    public void Configure(ModelBuilder model)
    {
        model.Entity<Person>(p =>
        {
            p.ToTable("Person", "emp");
            p.Property(x => x.PresentAddress).HasMaxLength(500);
            p.Property(x => x.PermanentAddress).HasMaxLength(500);
            p.Property(x => x.EmergencyContacts).HasMaxLength(-1).HasConversion(
                list => JsonSerializer.Serialize(list, JsonSerializerOptions.Default),
                json => JsonSerializer.Deserialize<List<EmergencyContact>>(json, JsonSerializerOptions.Default)!,
                new ValueComparer<List<EmergencyContact>>((a, b) => a!.SequenceEqual(b!), list => list.Count, list => list.ToList()));
            p.Property(x => x.More).IsJson(-1);
            p.HasIndex(x => new { x.TenantId, x.PaperEndsOn }).HasFilter("[PaperEndsOn] IS NOT NULL");
            p.Ignore(x => x.Details);
        });
        model.Entity<PersonForm>(f =>
        {
            f.ToTable("PersonForm", "emp");
            f.Property(x => x.Uses).IsJson();
            f.HasIndex(x => x.TenantId).IsUnique();
        });
        model.Entity<TaskTemplate>().ToTable("TaskTemplate", "emp");
        model.Entity<EmployeeTask>(t =>
        {
            t.ToTable("EmployeeTask", "emp");
            t.HasIndex(x => new { x.TenantId, x.EmploymentId });
            t.HasIndex(x => new { x.TenantId, x.DueOn }).HasFilter("[DoneAt] IS NULL");
            t.HasOne<Employment>().WithMany().HasForeignKey(x => x.EmploymentId).OnDelete(DeleteBehavior.Restrict);
        });
        model.Entity<LifecycleEvent>().ToTable("LifecycleEvent", "emp");
        model.Entity<EmploymentContract>(c =>
        {
            c.ToTable("Contract", "emp");
            c.Property(x => x.Terms).IsJson();
        });
        model.Entity<EmployeeDocument>(d =>
        {
            d.ToTable("Document", "emp");
            d.HasIndex(x => new { x.TenantId, x.EmploymentId });
            d.HasIndex(x => new { x.TenantId, x.ExpiresOn }).HasFilter("[ExpiresOn] IS NOT NULL");
            d.HasOne<Employment>().WithMany().HasForeignKey(x => x.EmploymentId).OnDelete(DeleteBehavior.Restrict);
        });
        model.Entity<EmployeeDocumentFile>(f =>
        {
            f.ToTable("DocumentFile", "emp");
            f.HasOne<EmployeeDocument>().WithOne().HasForeignKey<EmployeeDocumentFile>(x => x.DocumentId).OnDelete(DeleteBehavior.Restrict);
        });
        model.Entity<PersonPhoto>(p =>
        {
            p.ToTable("PersonPhoto", "emp");
            p.HasIndex(x => new { x.TenantId, x.PersonId }).IsUnique();
            p.HasOne<Person>().WithMany().HasForeignKey(x => x.PersonId).OnDelete(DeleteBehavior.Restrict);
        });
        model.Entity<ExitInterview>(x =>
        {
            x.ToTable("ExitInterview", "emp");
            x.HasIndex(i => new { i.TenantId, i.EmploymentId }).IsUnique();
            x.Property(i => i.Answers).IsJson(-1);
            x.HasOne<Employment>().WithOne().HasForeignKey<ExitInterview>(i => i.EmploymentId).OnDelete(DeleteBehavior.Restrict);
        });
        model.Entity<EventReason>(r =>
        {
            r.ToTable("EventReason", "emp");
            r.HasIndex(x => new { x.TenantId, x.Event, x.Code }).IsUnique();
        });
        model.Entity<Employment>(e =>
        {
            e.ToTable("Employment", "emp");
            e.HasIndex(x => new { x.TenantId, x.EmployeeNo }).IsUnique();
            e.Property(x => x.RowVersion).IsRowVersion();
            e.Property(x => x.Work).IsJson();
            e.Property(x => x.MayReturnNote).HasMaxLength(500);
            e.HasOne(x => x.Person).WithMany().HasForeignKey(x => x.PersonId).OnDelete(DeleteBehavior.Restrict);
            e.HasMany(x => x.Assignments).WithOne().HasForeignKey(x => x.EmploymentId).OnDelete(DeleteBehavior.Restrict);
            e.HasMany(x => x.Events).WithOne().HasForeignKey(x => x.EmploymentId).OnDelete(DeleteBehavior.Restrict);
            e.HasMany(x => x.Contracts).WithOne().HasForeignKey(x => x.EmploymentId).OnDelete(DeleteBehavior.Restrict);
            e.Ignore(x => x.Latest);
        });
        model.Entity<Assignment>(a =>
        {
            a.ToTable("Assignment", "emp", table =>
                table.HasCheckConstraint("CK_Assignment_Dates", "[EffectiveTo] IS NULL OR [EffectiveTo] >= [EffectiveFrom]"));
            a.HasIndex(x => new { x.TenantId, x.EmploymentId, x.EffectiveFrom }).IsUnique();
            a.HasIndex(x => new { x.TenantId, x.PositionId });
            a.HasIndex(x => new { x.TenantId, x.ManagerId });
            a.HasOne<Employment>().WithMany().HasForeignKey(x => x.ManagerId).OnDelete(DeleteBehavior.Restrict);
        });
    }
}

public sealed record ContractBody(EmploymentType Type, DateOnly From, DateOnly? Until, string? Note, ContractTerms? Terms = null);
public sealed record FullHireBody(NewHire Hire, PersonalDetails? Personal, ContractTerms? Terms, WorkDetails? Work);
public sealed record WorkBody(WorkDetails Work, DateOnly? RetiresOn, bool? MayReturn, string? MayReturnNote);
public sealed record ReasonBody(EmployeeEvent Event, string Code, string Name, string? NameBn);

public enum EmployeeSort { Number, Name, HireDate }

public static class EmployeesModule
{
    public static IServiceCollection AddEmployees(this IServiceCollection services) => services
        .AddSingleton<IModuleModel, EmployeesModel>()
        .AddScoped<EmployeeService>()
        .AddScoped<IWorkforceFigures, WorkforceFigures>()
        .AddScoped<Leavers>()
        .AddScoped<ILeavers>(provider => provider.GetRequiredService<Leavers>())
        .AddScoped<IFamily, Families>()
        .AddScoped<EmployeeImport>()
        .AddScoped<EmployeeTasks>()
        .AddScoped<EmployeePapers>()
        .AddScoped<IEmployeePapers>(provider => provider.GetRequiredService<EmployeePapers>())
        .AddScoped<IRetention>(provider => provider.GetRequiredService<EmployeePapers>())
        .AddScoped<IBackgroundWork>(provider => provider.GetRequiredService<EmployeePapers>())
        .AddScoped<IBackgroundWork>(provider => provider.GetRequiredService<EmployeeTasks>())
        .AddScoped<IEmployeeDirectory, LazyDirectory>()
        .AddScoped<IHiring>(provider => provider.GetRequiredService<EmployeeService>())
        .AddScoped<IAssistantTools, EmployeeTools>()
        .AddScoped<ISetupSteps, EmployeeChecks>()
        .AddScoped<IDataCheck, EmployeeChecks>()
        .AddScoped<IOpenMatters, ComingDays>()
        // Built on demand: the workflow needs this handler and this service needs the workflow.
        .AddScoped<IApprovedChangeHandler, LazyHandler>();

    public static void MapEmployees(this IEndpointRouteBuilder api)
    {
        var employees = api.MapGroup("/employees").WithTags("Employees");

        employees.MapGet("/", async (
            EmployeeService service, HrmsDbContext db, IPositionDirectory positions, BusinessCalendar calendar, CancellationToken ct,
            string? search = null, Guid? departmentId = null, Guid? gradeId = null, DateOnly? asOf = null, EmployeeStatus? status = null, int page = 1, int pageSize = 50, EmployeeSort sort = EmployeeSort.Number, bool descending = false,
            Guid? positionId = null, Guid? managerId = null, bool noManager = false, EmploymentType? employmentType = null, DateOnly? hiredFrom = null, DateOnly? hiredTo = null) =>
        {
            var on = asOf ?? calendar.Today;
            (page, pageSize) = (Math.Max(page, 1), Math.Clamp(pageSize, 1, 200));
            var query = service.Visible().AsNoTracking();
            if (!string.IsNullOrWhiteSpace(search))
                query = query.Where(e => e.Person.FullName.Contains(search) || e.EmployeeNo.Contains(search));
            query = status switch
            {
                null => query.Where(e => e.LastDay == null || e.LastDay >= on),
                EmployeeStatus.Left => query.Where(e => e.LastDay < on),
                EmployeeStatus.Leaving => query.Where(e => e.LastDay >= on),
                EmployeeStatus.NotStarted => query.Where(e => e.HireDate > on && e.LastDay == null),
                EmployeeStatus.Probation => query.Where(e => e.HireDate <= on && e.LastDay == null && e.ProbationUntil != null && (e.ConfirmedOn == null || e.ConfirmedOn > on)),
                _ => query.Where(e => e.HireDate <= on && e.LastDay == null && (e.ProbationUntil == null || e.ConfirmedOn <= on)),
            };
            if (hiredFrom is not null)
                query = query.Where(e => e.HireDate >= hiredFrom);
            if (hiredTo is not null)
                query = query.Where(e => e.HireDate <= hiredTo);
            // The contract of that day, or the first one of somebody who has not started.
            if (employmentType is not null)
                query = query.Where(e => e.Contracts.Where(c => c.From <= on || c.From == e.HireDate).OrderByDescending(c => c.From).Select(c => (EmploymentType?)c.Type).FirstOrDefault() == employmentType);
            // Somebody who has left is shown with the last job, and somebody still to come with the first.
            var any = status is EmployeeStatus.Left or EmployeeStatus.NotStarted;
            var rows = query.Select(e => new
            {
                e.Id, e.EmployeeNo, e.Person.FullName, e.HireDate, e.LastDay, PhotoId = db.Set<PersonPhoto>().Where(p => p.PersonId == e.PersonId).Select(p => (Guid?)p.Id).FirstOrDefault(),
                Current = any ? e.Assignments.OrderByDescending(a => a.EffectiveFrom).FirstOrDefault()
                    : e.Assignments.FirstOrDefault(a => a.EffectiveFrom <= on && (a.EffectiveTo == null || a.EffectiveTo >= on)),
            }).Where(e => e.Current != null);
            if (positionId is not null)
                rows = rows.Where(e => e.Current!.PositionId == positionId);
            if (noManager)
                rows = rows.Where(e => e.Current!.ManagerId == null);
            else if (managerId is not null)
                rows = rows.Where(e => e.Current!.ManagerId == managerId);
            if (departmentId is not null || gradeId is not null)
            {
                var allowed = await positions.FindAsync(departmentId, gradeId, ct);
                rows = rows.Where(e => allowed.Contains(e.Current!.PositionId));
            }
            var total = await rows.CountAsync(ct);
            var sorted = (sort, descending) switch
            {
                (EmployeeSort.Name, false) => rows.OrderBy(e => e.FullName),
                (EmployeeSort.Name, true) => rows.OrderByDescending(e => e.FullName),
                (EmployeeSort.HireDate, false) => rows.OrderBy(e => e.HireDate),
                (EmployeeSort.HireDate, true) => rows.OrderByDescending(e => e.HireDate),
                (_, true) => rows.OrderByDescending(e => e.EmployeeNo),
                _ => rows.OrderBy(e => e.EmployeeNo),
            };
            var items = await sorted.ThenBy(e => e.EmployeeNo).Skip((page - 1) * pageSize).Take(pageSize).ToListAsync(ct);
            var found = await positions.GetAsync(items.Select(e => e.Current!.PositionId).Distinct().ToList(), ct);
            var names = await service.NamesAsync(items.Select(e => e.Current!.ManagerId).OfType<Guid>().Distinct().ToList(), ct);
            return new
            {
                AsOf = on, Total = total, Page = page, PageSize = pageSize,
                Items = items.Select(e =>
                {
                    var position = found[e.Current!.PositionId];
                    return new
                    {
                        e.Id, e.EmployeeNo, e.FullName, e.HireDate, e.LastDay, e.PhotoId, e.Current.PositionId, Position = position.Title, position.Department, position.Grade,
                        e.Current.ManagerId, Manager = e.Current.ManagerId is { } manager ? names.GetValueOrDefault(manager) : null,
                    };
                }),
            };
        });

        employees.MapGet("/{id:guid}", async (
            Guid id, EmployeeService service, HrmsDbContext db, IPositionDirectory positions, BusinessCalendar calendar, CancellationToken ct, DateOnly? asOf = null) =>
        {
            var employment = await service.Visible().AsNoTracking().Include(e => e.Person).Include(e => e.Assignments).Include(e => e.Events).Include(e => e.Contracts)
                .AsSplitQuery().SingleOrDefaultAsync(e => e.Id == id, ct) ?? throw new NotFoundException("Employee");
            var on = asOf ?? calendar.Today;
            var found = await positions.GetAsync(employment.Assignments.Select(a => a.PositionId).Distinct().ToList(), ct);
            var (isHr, isPrivate) = (await service.IsHrOfAsync(id, ct), await service.CanSeePrivateAsync(id, ct));
            var names = await service.NamesAsync(employment.Assignments.Select(a => a.ManagerId).Append(employment.Work.OtherManagerId).Append(employment.Work.HrPartnerId).OfType<Guid>().Distinct().ToList(), ct);
            object View(Assignment a) => new
            {
                a.EffectiveFrom, a.EffectiveTo, a.Event, a.ReasonCode, a.RequestId, a.ManagerId, a.PositionId,
                Manager = a.ManagerId is { } manager ? names.GetValueOrDefault(manager) : null,
                Position = found[a.PositionId].Title, found[a.PositionId].Department, found[a.PositionId].Grade,
            };
            return new
            {
                employment.Id, employment.EmployeeNo, employment.Person.FullName, employment.Person.Email, employment.Person.Phone,
                employment.HireDate, AsOf = on, Status = employment.StatusOn(calendar.Today), employment.ProbationUntil, employment.ConfirmedOn, employment.LastDay,
                PhotoId = await db.Set<PersonPhoto>().Where(p => p.PersonId == employment.PersonId).Select(p => (Guid?)p.Id).FirstOrDefaultAsync(ct),
                CanSeePrivate = isPrivate, IsHrHere = isHr, MayEnter = await service.IsHrOfAsync(id, ct, true),
                Contracts = employment.Contracts.OrderByDescending(c => c.From).Select(c => new { c.Id, c.Type, c.From, c.Until, c.Note, Terms = isPrivate ? c.Terms : null }),
                employment.Work, employment.RetiresOn, employment.Person.PaperEndsOn,
                OtherManager = employment.Work.OtherManagerId is { } other ? names.GetValueOrDefault(other) : null,
                HrPartner = employment.Work.HrPartnerId is { } partner ? names.GetValueOrDefault(partner) : null,
                // What HR thinks of a return is for HR alone.
                MayReturn = isHr ? employment.MayReturn : null, MayReturnNote = isHr ? employment.MayReturnNote : null,
                Events = employment.Events.OrderByDescending(e => e.Date).Select(e => new { e.Event, e.Date, e.Until, e.ReasonCode, e.RequestId, e.NoticeOn }),
                Assignment = employment.On(on) is { } current ? View(current) : null,
                History = employment.Assignments.OrderByDescending(a => a.EffectiveFrom).Select(View),
            };
        });

        // What somebody still owes the company: things, loans, advances. For HR and for the person.
        employees.MapGet("/{id:guid}/clearance", async (Guid id, EmployeeService service, IEnumerable<IClearance> sources, CancellationToken ct) =>
        {
            if (!await service.CanSeePrivateAsync(id, ct) || !await service.Visible().AnyAsync(e => e.Id == id, ct))
                throw new NotFoundException("Employee");
            var open = new List<OpenPoint>();
            foreach (var source in sources)
                open.AddRange(await source.OpenAsync(id, ct));
            return open;
        });

        employees.MapPost("/", async (NewHire body, EmployeeService service, HrmsDbContext db, CancellationToken ct) =>
        {
            await using var transaction = await db.Database.BeginTransactionAsync(ct);
            var id = await service.HireAsync(body, ct);
            await transaction.CommitAsync(ct);
            return Results.Json(new { Id = id }, statusCode: StatusCodes.Status201Created);
        });

        employees.MapPost("/full", async (FullHireBody body, EmployeeService service, HrmsDbContext db, CancellationToken ct) =>
        {
            await using var transaction = await db.Database.BeginTransactionAsync(ct);
            var id = await service.HireAsync(body.Hire, body.Personal, body.Terms, body.Work, ct);
            await transaction.CommitAsync(ct);
            return Results.Json(new { Id = id }, statusCode: StatusCodes.Status201Created);
        });

        employees.MapPost("/{id:guid}/rehire", async (Guid id, NewHire body, EmployeeService service, CancellationToken ct) =>
            Results.Json(new { Id = await service.RehireAsync(id, body, ct) }, statusCode: StatusCodes.Status201Created));

        employees.MapPost("/{id:guid}/contracts", async (Guid id, ContractBody body, EmployeeService service, HrmsDbContext db, CancellationToken ct) =>
        {
            await service.RequireEntryAsync(id, ct);
            var employment = await db.Set<Employment>().Include(e => e.Contracts).SingleOrDefaultAsync(e => e.Id == id, ct) ?? throw new NotFoundException("Employee");
            employment.AddContract(body.Type, body.From, body.Until, string.IsNullOrWhiteSpace(body.Note) ? null : body.Note.Trim(), body.Terms);
            await db.SaveChangesAsync(ct);
            return new { Id = id };
        });

        // The terms can be completed later. The kind and the dates of a contract stay as they were agreed.
        employees.MapPut("/{id:guid}/contracts/{contractId:guid}/terms", async (Guid id, Guid contractId, ContractTerms body, EmployeeService service, HrmsDbContext db, CancellationToken ct) =>
        {
            await service.RequireEntryAsync(id, ct);
            (await db.Set<EmploymentContract>().SingleOrDefaultAsync(c => c.Id == contractId && c.EmploymentId == id, ct) ?? throw new NotFoundException("Contract")).Terms = body.Checked();
            await db.SaveChangesAsync(ct);
            return new { Id = id };
        });

        employees.MapPut("/{id:guid}/work", async (Guid id, WorkBody body, EmployeeService service, HrmsDbContext db, CancellationToken ct) =>
        {
            await service.RequireEntryAsync(id, ct);
            await service.CheckColleagues(body.Work, ct);
            (await db.Set<Employment>().SingleOrDefaultAsync(e => e.Id == id, ct) ?? throw new NotFoundException("Employee")).SetWork(body.Work, body.RetiresOn, body.MayReturn, body.MayReturnNote);
            await db.SaveChangesAsync(ct);
            return new { Id = id };
        });

        api.MapGet("/person-form", async (EmployeeService service, CancellationToken ct) => await service.FormAsync(ct)).WithTags("Employees");

        api.MapPut("/person-form", async (Dictionary<string, FieldUse> body, HrmsDbContext db, ICurrentUser user, CancellationToken ct) =>
        {
            user.RequireRole(Roles.HrAdmin);
            if (await db.Set<PersonForm>().SingleOrDefaultAsync(ct) is { } form)
                form.Set(body);
            else
                db.Add(new PersonForm(body));
            await db.SaveChangesAsync(ct);
            return Results.NoContent();
        }).WithTags("Employees");

        employees.MapGet("/{id:guid}/personal", async (Guid id, EmployeeService service, CancellationToken ct) => await service.PersonalAsync(id, ct));

        employees.MapPut("/{id:guid}/personal", async (Guid id, PersonalDetails body, EmployeeService service, CancellationToken ct) =>
        {
            await service.SetPersonalAsync(id, body, ct);
            return new { Id = id };
        });

        employees.MapEmployeeDocuments();
        employees.MapPhotos();
        employees.MapExits();
        employees.MapEmployeeImport();
        api.MapEmployeeTasks();

        // What HR must not forget in the next weeks, the earliest first.
        employees.MapGet("/due", async (EmployeeService service, HrmsDbContext db, ICurrentUser user, BusinessCalendar calendar, CancellationToken ct, int days = 60) =>
        {
            if (user.PositionsAs(Roles.HrAdmin, Roles.HrHead).Count == 0)
                user.RequireRole(Roles.HrAdmin, Roles.HrHead);
            return await ComingDays.OfAsync(db, service.Visible(), calendar.Today, calendar.Today.AddDays(Math.Clamp(days, 1, 365)), ct);
        });

        // Names and job titles are open to every colleague, for choosing a person in a form. Nothing else is.
        api.MapGet("/directory", async (
            HrmsDbContext db, IPositionDirectory positions, BusinessCalendar calendar, CancellationToken ct, string? search = null) =>
        {
            var today = calendar.Today;
            var people = await db.Set<Employment>()
                .Where(e => string.IsNullOrWhiteSpace(search) || e.Person.FullName.Contains(search) || e.EmployeeNo.Contains(search))
                .Select(e => new
                {
                    e.Id, e.Person.FullName,
                    PositionId = e.Assignments.Where(a => a.EffectiveFrom <= today && (a.EffectiveTo == null || a.EffectiveTo >= today))
                        .Select(a => (Guid?)a.PositionId).FirstOrDefault(),
                })
                .Where(e => e.PositionId != null).OrderBy(e => e.FullName).Take(20).ToListAsync(ct);
            var found = await positions.GetAsync(people.Select(e => e.PositionId!.Value).Distinct().ToList(), ct);
            return people.Select(e => new { e.Id, e.FullName, Position = found[e.PositionId!.Value].Title });
        }).WithTags("Employees");

        // How many people hold each position today, or will from a date already approved.
        api.MapGet("/position-holders", async (HrmsDbContext db, ICurrentUser user, BusinessCalendar calendar, CancellationToken ct) =>
        {
            user.RequireRole(Roles.HrAdmin, Roles.HrHead, Roles.Management);
            var today = calendar.Today;
            return await db.Set<Assignment>().Where(a => a.EffectiveTo == null || a.EffectiveTo >= today)
                .GroupBy(a => a.PositionId).Select(g => new
                {
                    PositionId = g.Key,
                    Today = g.Count(a => a.EffectiveFrom <= today),
                    Taken = g.Count(),
                }).ToListAsync(ct);
        }).WithTags("Employees");

        api.MapGet("/event-reasons", async (HrmsDbContext db, ICurrentUser user, CancellationToken ct) =>
            await db.Set<EventReason>().OrderBy(r => r.Event).ThenBy(r => r.Code)
                .Select(r => new { r.Id, r.Event, r.Code, Name = user.Language == "bn" ? r.NameBn ?? r.Name : r.Name, NameEn = r.Name, r.NameBn }).ToListAsync(ct)).WithTags("Employees");

        api.MapPost("/event-reasons", async (ReasonBody body, HrmsDbContext db, ICurrentUser user, CancellationToken ct) =>
        {
            user.RequireRole(Roles.HrAdmin);
            var reason = new EventReason(body.Event, ReasonText(body.Code)!.ToUpperInvariant(), ReasonText(body.Name)!, ReasonText(body.NameBn, true));
            db.Add(reason);
            await db.SaveChangesAsync(ct);
            return Results.Json(new { reason.Id }, statusCode: StatusCodes.Status201Created);
        }).WithTags("Employees");

        api.MapPut("/event-reasons/{id:guid}", async (Guid id, ReasonBody body, HrmsDbContext db, ICurrentUser user, CancellationToken ct) =>
        {
            user.RequireRole(Roles.HrAdmin);
            (await db.Set<EventReason>().SingleOrDefaultAsync(r => r.Id == id, ct) ?? throw new NotFoundException("Reason"))
                .Rename(ReasonText(body.Name)!, ReasonText(body.NameBn, true));
            await db.SaveChangesAsync(ct);
            return new { Id = id };
        }).WithTags("Employees");

        api.MapGet("/event-reasons/{id:guid}/uses", (Guid id, HrmsDbContext db, ICurrentUser user, CancellationToken ct) => ReasonUses(id, db, user, ct)).WithTags("Employees");

        api.MapDelete("/event-reasons/{id:guid}", async (Guid id, HrmsDbContext db, ICurrentUser user, CancellationToken ct) =>
        {
            user.RequireRole(Roles.HrAdmin);
            await using var transaction = await db.Database.BeginTransactionAsync(ct);
            await db.Set<EventReason>().Where(r => r.Id == id).ExecuteUpdateAsync(x => x.SetProperty(r => r.TenantId, r => r.TenantId), ct); // held until it is decided
            if ((await ReasonUses(id, db, user, ct)).Count > 0)
                throw new DomainException("entry.in_use", "This entry is in use, so it cannot be removed.");
            db.Remove(await db.Set<EventReason>().SingleAsync(r => r.Id == id, ct));
            await db.SaveChangesAsync(ct);
            await transaction.CommitAsync(ct);
            return new { Id = id };
        }).WithTags("Employees");

        var changes = api.MapGroup("/employee-changes").WithTags("Employee changes");

        changes.MapPost("/", async (
            EmployeeChange body, EmployeeService service, CancellationToken ct, [FromHeader(Name = "Idempotency-Key")] string? key = null) =>
            Results.Accepted(value: new { RequestId = await service.RequestChangeAsync(body, key, ct) }));

        changes.MapPost("/{requestId:guid}/resubmit", async (
            Guid requestId, EmployeeChange body, EmployeeService service, CancellationToken ct) =>
        {
            await service.ResubmitChangeAsync(requestId, body, ct);
            return Results.Accepted(value: new { RequestId = requestId });
        });

        changes.MapPost("/status", async (StatusChange body, EmployeeService service, CancellationToken ct, [FromHeader(Name = "Idempotency-Key")] string? key = null) =>
            Results.Accepted(value: new { RequestId = await service.RequestStatusAsync(body, key, ct) }));

        changes.MapPost("/status/{requestId:guid}/resubmit", async (Guid requestId, StatusChange body, EmployeeService service, CancellationToken ct) =>
        {
            await service.ResubmitStatusAsync(requestId, body, ct);
            return Results.Accepted(value: new { RequestId = requestId });
        });

        changes.MapPost("/profile", async (PersonalDetails body, EmployeeService service, CancellationToken ct) =>
            Results.Accepted(value: new { RequestId = await service.RequestProfileAsync(body, ct) }));

        changes.MapPost("/profile/{requestId:guid}/resubmit", async (Guid requestId, PersonalDetails body, EmployeeService service, CancellationToken ct) =>
        {
            await service.ResubmitProfileAsync(requestId, body, ct);
            return Results.Accepted(value: new { RequestId = requestId });
        });
    }


    /// <summary>Where a reason is used. Records keep its code, not its id, and requests and rules keep the code inside a stored text.</summary>
    private static async Task<List<ReasonUse>> ReasonUses(Guid id, HrmsDbContext db, ICurrentUser user, CancellationToken ct)
    {
        user.RequireRole(Roles.HrAdmin);
        var reason = await db.Set<EventReason>().AsNoTracking().SingleOrDefaultAsync(r => r.Id == id, ct) ?? throw new NotFoundException("Reason");
        var uses = (await db.UsesAsync(id, $"\"{reason.Code}\"", ct)).Select(u => new ReasonUse(u.Where, u.Count, [])).ToList();
        var jobs = await db.Set<Assignment>().CountAsync(a => a.Event == reason.Event && a.ReasonCode == reason.Code, ct);
        var events = await db.Set<LifecycleEvent>().CountAsync(e => e.Event == reason.Event && e.ReasonCode == reason.Code, ct);
        if (jobs + events > 0)
            uses.Add(new("EmployeeHistory", jobs + events, []));
        if (reason is { Event: EmployeeEvent.Separation, Code: EmployeeService.Resigned })
            uses.Add(new("Program", 1, []));
        return uses;
    }

    private sealed record ReasonUse(string Where, int Count, IReadOnlyList<string> Names);

    private static string? ReasonText(string? value, bool isOptional = false) => string.IsNullOrWhiteSpace(value) && isOptional ? null
        : value?.Trim() is { Length: > 0 and <= 200 } text ? text : throw new DomainException("text.invalid", "Enter a name and a code, up to 200 characters.");

    private sealed class LazyDirectory(IServiceProvider services) : IEmployeeDirectory
    {
        public Task<HrScope> HrScopeAsync(CancellationToken ct, bool toEnter = false) => services.GetRequiredService<EmployeeService>().HrScopeAsync(ct, toEnter);

        public Task<IReadOnlyDictionary<Guid, string>> NamesAsync(IReadOnlyCollection<Guid> employmentIds, CancellationToken ct) =>
            services.GetRequiredService<EmployeeService>().NamesAsync(employmentIds, ct);

        public Task<IReadOnlyDictionary<Guid, string>> EmailsAsync(IReadOnlyCollection<Guid> employmentIds, CancellationToken ct) =>
            services.GetRequiredService<EmployeeService>().EmailsAsync(employmentIds, ct);

        public Task<(int Total, IReadOnlyList<EmployeeInfo> Items)> VisibleAsync(DateOnly on, string? search, int skip, int take, CancellationToken ct) =>
            services.GetRequiredService<EmployeeService>().VisibleAsync(on, search, skip, take, ct);

        public Task<(int Total, IReadOnlyList<EmployeeInfo> Items)> VisibleBetweenAsync(DateOnly from, DateOnly to, string? search, int skip, int take, CancellationToken ct) =>
            services.GetRequiredService<EmployeeService>().VisibleBetweenAsync(from, to, search, skip, take, ct);

        public Task<IReadOnlyList<EmployeeInfo>> EveryoneAsync(CancellationToken ct) => services.GetRequiredService<EmployeeService>().EveryoneAsync(ct);

        public Task<IReadOnlyList<Guid>> TeamAsync(Guid managerId, CancellationToken ct) =>
            services.GetRequiredService<EmployeeService>().TeamAsync(managerId, ct);

        public Task<EmployeeInfo> GetVisibleAsync(Guid employmentId, DateOnly on, CancellationToken ct) =>
            services.GetRequiredService<EmployeeService>().GetVisibleAsync(employmentId, on, ct);

        public Task<EmployeeInfo> GetLastKnownAsync(Guid employmentId, CancellationToken ct) =>
            services.GetRequiredService<EmployeeService>().GetLastKnownAsync(employmentId, ct);

        public Task<IReadOnlyDictionary<string, Guid>> IdsByNumberAsync(IReadOnlyCollection<string> employeeNumbers, CancellationToken ct) =>
            services.GetRequiredService<EmployeeService>().IdsByNumberAsync(employeeNumbers, ct);

        public Task<int> SeatsTakenAsync(Guid positionId, CancellationToken ct) =>
            services.GetRequiredService<EmployeeService>().SeatsTakenAsync(positionId, ct);

        public Task<IReadOnlyList<Guid>> HoldersAsync(Guid positionId, CancellationToken ct) =>
            services.GetRequiredService<EmployeeService>().HoldersAsync(positionId, ct);

        public Task<bool> HasReportsAsync(Guid employmentId, CancellationToken ct) =>
            services.GetRequiredService<EmployeeService>().HasReportsAsync(employmentId, ct);

        public Task<IReadOnlyList<Guid>> LeftAsync(IReadOnlyCollection<Guid> employmentIds, CancellationToken ct) =>
            services.GetRequiredService<EmployeeService>().LeftAsync(employmentIds, ct);

        public Task<IReadOnlyList<Guid>> LeftBeforeAsync(DateOnly day, CancellationToken ct) =>
            services.GetRequiredService<EmployeeService>().LeftBeforeAsync(day, ct);
    }

    private sealed class LazyHandler(IServiceProvider services) : IApprovedChangeHandler
    {
        public bool Handles(string transactionType) => transactionType.StartsWith("employee.", StringComparison.Ordinal);

        public Task ApplyAsync(WorkflowRequestInfo request, CancellationToken ct) =>
            services.GetRequiredService<EmployeeService>().ApplyAsync(request, ct);

        public IReadOnlyList<WorkflowFact> Facts(string transactionType) => EmployeeService.Facts(transactionType);
    }
}
