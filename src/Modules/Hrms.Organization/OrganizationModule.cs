using Hrms.Contracts;
using Hrms.Platform;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Hrms.Organization;

public sealed class OrganizationModel : IModuleModel
{
    public void Configure(ModelBuilder model)
    {
        model.Entity<Department>(d =>
        {
            d.ToTable("Department", "org");
            d.HasIndex(x => new { x.TenantId, x.Code }).IsUnique();
            d.HasOne<Department>().WithMany().HasForeignKey(x => x.ParentId).OnDelete(DeleteBehavior.Restrict);
            d.HasOne<ListItem>().WithMany().HasForeignKey(x => x.LocationId).OnDelete(DeleteBehavior.Restrict);
            d.HasOne<ListItem>().WithMany().HasForeignKey(x => x.CostCentreId).OnDelete(DeleteBehavior.Restrict);
            d.HasOne<Position>().WithMany().HasForeignKey(x => x.HeadPositionId).OnDelete(DeleteBehavior.Restrict);
            d.Ignore(x => x.Data);
        });
        model.Entity<Grade>(g =>
        {
            g.ToTable("Grade", "org");
            g.HasIndex(x => new { x.TenantId, x.Code }).IsUnique();
        });
        model.Entity<Position>(p =>
        {
            p.ToTable("Position", "org");
            p.HasIndex(x => new { x.TenantId, x.Code }).IsUnique();
            p.HasOne(x => x.Department).WithMany().HasForeignKey(x => x.DepartmentId).OnDelete(DeleteBehavior.Restrict);
            p.HasOne(x => x.Grade).WithMany().HasForeignKey(x => x.GradeId).OnDelete(DeleteBehavior.Restrict);
            p.HasOne<ListItem>().WithMany().HasForeignKey(x => x.JobFamilyId).OnDelete(DeleteBehavior.Restrict);
            p.HasOne<Position>().WithMany().HasForeignKey(x => x.ReportsToId).OnDelete(DeleteBehavior.Restrict);
            p.Property(x => x.More).IsJson(-1);
            p.Ignore(x => x.Data);
        });
        model.Entity<OrgVersion>(v =>
        {
            v.ToTable("Version", "org");
            v.Property(x => x.Data).HasMaxLength(-1);
            v.HasIndex(x => new { x.TenantId, x.SubjectId, x.EffectiveFrom });
            v.HasIndex(x => new { x.TenantId, x.EffectiveFrom }).HasFilter("[AppliedAt] IS NULL");
        });
        model.Entity<ListItem>(i =>
        {
            i.ToTable("ListItem", "org");
            i.Property(x => x.More).IsJson();
            i.HasIndex(x => new { x.TenantId, x.Kind, x.Code }).IsUnique();
        });
        model.Entity<PlanLine>(l =>
        {
            l.ToTable("PlanLine", "org");
            l.HasIndex(x => new { x.TenantId, x.Year, x.PositionId }).IsUnique();
            l.HasOne<Position>().WithMany().HasForeignKey(x => x.PositionId).OnDelete(DeleteBehavior.Restrict);
        });
    }
}

internal sealed class PositionDirectory(HrmsDbContext db, ICurrentUser user) : IPositionDirectory
{
    public async Task<IReadOnlyDictionary<Guid, PositionInfo>> GetAsync(IReadOnlyCollection<Guid> ids, CancellationToken ct) =>
        await Project(db.Set<Position>().Where(p => ids.Contains(p.Id))).ToDictionaryAsync(p => p.Id, ct);

    public async Task<OrgChoices> ChoicesAsync(CancellationToken ct)
    {
        var bangla = user.Language == "bn";
        string Name(string name, string? nameBn) => bangla ? nameBn ?? name : name;
        var units = await db.Set<Department>().AsNoTracking().ToDictionaryAsync(d => d.Id, ct);
        Guid? Place(Department unit)
        {
            for (var next = unit; next is not null; next = next.ParentId is { } above ? units.GetValueOrDefault(above) : null)
            {
                if (next.LocationId is { } place)
                    return place;
            }
            return null;
        }
        return new(units.Values.OrderBy(d => d.Code).Select(d => new UnitChoice(d.Id, Name(d.Name, d.NameBn), d.ParentId, Place(d))).ToList(),
            (await db.Set<Position>().AsNoTracking().Where(p => p.IsActive).OrderBy(p => p.Code).ToListAsync(ct)).Select(p => new Choice(p.Id, Name(p.Title, p.TitleBn))).ToList(),
            (await db.Set<Grade>().AsNoTracking().OrderBy(g => g.Rank).ToListAsync(ct)).Select(g => new Choice(g.Id, Name(g.Name, g.NameBn))).ToList(),
            (await db.Set<ListItem>().AsNoTracking().Where(i => i.Kind == ListKind.Location && i.IsActive).OrderBy(i => i.Code).ToListAsync(ct)).Select(i => new Choice(i.Id, Name(i.Name, i.NameBn))).ToList());
    }

    public async Task<IReadOnlyList<Guid>> UnderAsync(IReadOnlyCollection<Guid> unitIds, CancellationToken ct)
    {
        var below = (await db.Set<Department>().Select(d => new { d.Id, d.ParentId }).ToListAsync(ct)).ToLookup(d => d.ParentId, d => d.Id);
        var all = new HashSet<Guid>();
        var next = new Queue<Guid>(unitIds);
        while (next.TryDequeue(out var unit))
        {
            if (all.Add(unit))
                foreach (var child in below[unit])
                    next.Enqueue(child);
        }
        return await db.Set<Position>().Where(p => all.Contains(p.DepartmentId)).Select(p => p.Id).ToListAsync(ct);
    }

    public async Task<PositionInfo?> LockAsync(Guid id, CancellationToken ct)
    {
        if (db.Database.CurrentTransaction is null)
            throw new InvalidOperationException("LockAsync needs an open transaction.");
        await db.Database.ExecuteSqlAsync(
            $"SELECT 1 FROM org.Position WITH (UPDLOCK, HOLDLOCK) WHERE Id = {id}", ct);
        return await Project(db.Set<Position>().Where(p => p.Id == id)).SingleOrDefaultAsync(ct);
    }

    public async Task<IReadOnlyList<Guid>> FindAsync(Guid? departmentId, Guid? gradeId, CancellationToken ct)
    {
        var units = new List<Guid>();
        if (departmentId is { } top)
        {
            var below = (await db.Set<Department>().Select(d => new { d.Id, d.ParentId }).ToListAsync(ct)).ToLookup(d => d.ParentId, d => d.Id);
            units.Add(top);
            for (var i = 0; i < units.Count; i++)
                units.AddRange(below[units[i]]);
        }
        return await db.Set<Position>()
            .Where(p => (departmentId == null || units.Contains(p.DepartmentId)) && (gradeId == null || p.GradeId == gradeId))
            .Select(p => p.Id).ToListAsync(ct);
    }

    public async Task<IReadOnlyList<Guid>> HeadsAsync(Guid departmentId, CancellationToken ct)
    {
        var units = await db.Set<Department>().Select(d => new { d.Id, d.ParentId, d.HeadPositionId }).ToDictionaryAsync(d => d.Id, ct);
        var heads = new List<Guid>();
        for (var unit = units.GetValueOrDefault(departmentId); unit is not null; unit = unit.ParentId is { } parent ? units.GetValueOrDefault(parent) : null)
        {
            if (unit.HeadPositionId is { } head)
                heads.Add(head);
        }
        return heads;
    }

    private IQueryable<PositionInfo> Project(IQueryable<Position> positions)
    {
        var bangla = user.Language == "bn";
        return positions.Select(p => new PositionInfo(
            p.Id, p.Code, bangla ? p.TitleBn ?? p.Title : p.Title, bangla ? p.Department.NameBn ?? p.Department.Name : p.Department.Name, p.Grade.Code, p.Grade.Rank, p.ApprovedHeadcount, p.IsActive, p.DepartmentId, p.Title, p.GradeId));
    }
}

public sealed record NewUnit(
    string Code, string Name, string? NameBn, UnitKind? Kind, Guid? ParentId, Guid? LocationId, Guid? CostCentreId, Guid? HeadPositionId, DateOnly? EffectiveFrom);
public sealed record UnitChange(UnitData Data, DateOnly EffectiveFrom);
public sealed record NewGrade(string Code, string Name, string? NameBn, int Rank);
public sealed record NewPosition(
    string Code, string Title, string? TitleBn, Guid DepartmentId, Guid GradeId, int ApprovedHeadcount, Guid? JobFamilyId, Guid? ReportsToId, DateOnly? EffectiveFrom, PositionMore? More = null);
public sealed record PositionChange(PositionData Data, DateOnly EffectiveFrom);
public sealed record ListItemBody(ListKind Kind, string Code, string Name, string? NameBn, bool IsActive = true, ListMore? More = null);
public sealed record PlanBody(int Headcount, string? Note);

public static class OrganizationModule
{
    public static IServiceCollection AddOrganization(this IServiceCollection services) => services
        .AddSingleton<IModuleModel, OrganizationModel>()
        .AddScoped<IPositionDirectory, PositionDirectory>()
        .AddScoped<OrganizationService>()
        .AddScoped<ISetupSteps, OrganizationChecks>()
        .AddScoped<IDataCheck, OrganizationChecks>()
        .AddScoped<OrgImport>()
        .AddScoped<Removal>()
        .AddScoped<IBackgroundWork>(provider => provider.GetRequiredService<OrganizationService>());

    public static void MapOrganization(this IEndpointRouteBuilder api)
    {
        var org = api.MapGroup("/organization").WithTags("Organization");
        org.MapOrgImport();

        org.MapGet("/departments", async (OrganizationService service, ICurrentUser user, BusinessCalendar calendar, CancellationToken ct, DateOnly? asOf = null) =>
            (await service.UnitsOnAsync(asOf ?? calendar.Today, ct)).Select(u => new
            {
                u.Unit.Id, u.Unit.Code, Name = user.Language == "bn" ? u.Data.NameBn ?? u.Data.Name : u.Data.Name,
                u.Data.Kind, u.Data.ParentId, u.Data.LocationId, u.Data.CostCentreId, u.Data.HeadPositionId, u.Data.IsActive,
            }));

        org.MapGet("/departments/{id:guid}", async (Guid id, HrmsDbContext db, ICurrentUser user, CancellationToken ct) =>
        {
            user.RequireRole(Roles.HrAdmin, Roles.HrHead, Roles.Management);
            var unit = await db.Set<Department>().AsNoTracking().SingleOrDefaultAsync(d => d.Id == id, ct) ?? throw new NotFoundException("Unit");
            return new { unit.Id, unit.Code, unit.Data, Versions = await Versions<UnitData>(db, id, ct) };
        });

        org.MapPost("/departments", async (NewUnit body, OrganizationService service, BusinessCalendar calendar, CancellationToken ct) =>
            Created(await service.AddUnitAsync(Text(body.Code, "Code"), Clean(new UnitData(
                body.Name, body.NameBn, body.Kind ?? UnitKind.Department, body.ParentId, body.LocationId, body.CostCentreId, body.HeadPositionId)),
                body.EffectiveFrom ?? calendar.Today, ct)));

        org.MapPost("/departments/{id:guid}/changes", async (Guid id, UnitChange body, OrganizationService service, CancellationToken ct) =>
        {
            await service.ChangeUnitAsync(id, Clean(body.Data), body.EffectiveFrom, ct);
            return new { Id = id };
        });

        org.MapGet("/grades", async (HrmsDbContext db, ICurrentUser user, CancellationToken ct) =>
            await db.Set<Grade>().OrderBy(g => g.Rank).Select(g => new
            {
                g.Id, g.Code, Name = user.Language == "bn" ? g.NameBn ?? g.Name : g.Name, g.Rank, NameEn = g.Name, g.NameBn,
            }).ToListAsync(ct));

        org.MapPost("/grades", async (NewGrade body, HrmsDbContext db, ICurrentUser user, CancellationToken ct) =>
        {
            user.RequireRole(Roles.HrAdmin);
            return await Add(db, new Grade(Text(body.Code, "Code"), Text(body.Name, "Name"), Bangla(body.NameBn), body.Rank), ct);
        });

        org.MapPut("/grades/{id:guid}", async (Guid id, NewGrade body, HrmsDbContext db, ICurrentUser user, CancellationToken ct) =>
        {
            user.RequireRole(Roles.HrAdmin);
            (await db.Set<Grade>().SingleOrDefaultAsync(g => g.Id == id, ct) ?? throw new NotFoundException("Grade"))
                .Set(Text(body.Name, "Name"), Bangla(body.NameBn), body.Rank);
            await db.SaveChangesAsync(ct);
            return new { Id = id };
        });

        org.MapGet("/grades/{id:guid}/uses", (Guid id, Removal removal, CancellationToken ct) => removal.UsesAsync<Grade>(id, ct));
        org.MapDelete("/grades/{id:guid}", (Guid id, Removal removal, CancellationToken ct) => removal.RemoveAsync<Grade>(id, ct));

        org.MapGet("/positions", async (HrmsDbContext db, ICurrentUser user, CancellationToken ct) =>
        {
            var bangla = user.Language == "bn";
            return await db.Set<Position>().OrderBy(p => p.Code).Select(p => new
            {
                p.Id, p.Code, Title = bangla ? p.TitleBn ?? p.Title : p.Title, p.DepartmentId,
                Department = bangla ? p.Department.NameBn ?? p.Department.Name : p.Department.Name, Grade = p.Grade.Code, GradeRank = p.Grade.Rank,
                p.ApprovedHeadcount, p.JobFamilyId, p.ReportsToId, p.IsActive, p.More,
            }).ToListAsync(ct);
        });

        org.MapGet("/positions/{id:guid}", async (Guid id, HrmsDbContext db, ICurrentUser user, CancellationToken ct) =>
        {
            user.RequireRole(Roles.HrAdmin, Roles.HrHead, Roles.Management);
            var position = await db.Set<Position>().AsNoTracking().SingleOrDefaultAsync(p => p.Id == id, ct) ?? throw new NotFoundException("Position");
            return new { position.Id, position.Code, position.Data, Versions = await Versions<PositionData>(db, id, ct) };
        });

        org.MapPost("/positions", async (NewPosition body, OrganizationService service, BusinessCalendar calendar, CancellationToken ct) =>
            Created(await service.AddPositionAsync(Text(body.Code, "Code"), Clean(new PositionData(
                body.Title, body.TitleBn, body.DepartmentId, body.GradeId, body.ApprovedHeadcount, body.JobFamilyId, body.ReportsToId, More: body.More)),
                body.EffectiveFrom ?? calendar.Today, ct)));

        org.MapPost("/positions/{id:guid}/changes", async (Guid id, PositionChange body, OrganizationService service, CancellationToken ct) =>
        {
            await service.ChangePositionAsync(id, Clean(body.Data), body.EffectiveFrom, ct);
            return new { Id = id };
        });

        org.MapPost("/{kind:regex(^(departments|positions)$)}/{id:guid}/cancel-planned", async (string kind, Guid id, OrganizationService service, CancellationToken ct) =>
        {
            await service.CancelPlannedAsync(id, ct);
            return new { Id = id };
        });

        // Planned changes of the whole organisation, so that none is forgotten.
        org.MapGet("/planned", async (HrmsDbContext db, ICurrentUser user, CancellationToken ct) =>
        {
            user.RequireRole(Roles.HrAdmin, Roles.HrHead, Roles.Management);
            var planned = await db.Set<OrgVersion>().AsNoTracking().Where(v => v.AppliedAt == null).OrderBy(v => v.EffectiveFrom).ToListAsync(ct);
            var ids = planned.Select(v => v.SubjectId).ToList();
            var units = await db.Set<Department>().Where(d => ids.Contains(d.Id)).Select(d => new { d.Id, d.Code, Name = user.Language == "bn" ? d.NameBn ?? d.Name : d.Name }).ToDictionaryAsync(d => d.Id, ct);
            var jobs = await db.Set<Position>().Where(p => ids.Contains(p.Id)).Select(p => new { p.Id, p.Code, Name = user.Language == "bn" ? p.TitleBn ?? p.Title : p.Title }).ToDictionaryAsync(p => p.Id, ct);
            return planned.Select(v => new
            {
                v.SubjectId, IsUnit = units.ContainsKey(v.SubjectId), (units.GetValueOrDefault(v.SubjectId) ?? jobs[v.SubjectId]).Code,
                (units.GetValueOrDefault(v.SubjectId) ?? jobs[v.SubjectId]).Name, v.EffectiveFrom, v.MadeByName, v.Problem,
            });
        });

        org.MapGet("/lists", async (HrmsDbContext db, ICurrentUser user, CancellationToken ct) =>
            await db.Set<ListItem>().OrderBy(i => i.Kind).ThenBy(i => i.Code).Select(i => new
            {
                i.Id, i.Kind, i.Code, Name = user.Language == "bn" ? i.NameBn ?? i.Name : i.Name, NameEn = i.Name, i.NameBn, i.IsActive, i.More,
            }).ToListAsync(ct));

        org.MapPost("/lists", async (ListItemBody body, HrmsDbContext db, ICurrentUser user, CancellationToken ct) =>
        {
            user.RequireRole(Roles.HrAdmin);
            var item = new ListItem(body.Kind, Text(body.Code, "Code"), Text(body.Name, "Name"), Bangla(body.NameBn));
            item.Set(item.Name, item.NameBn, true, body.More);
            return await Add(db, item, ct);
        });

        org.MapPut("/lists/{id:guid}", async (Guid id, ListItemBody body, HrmsDbContext db, ICurrentUser user, CancellationToken ct) =>
        {
            user.RequireRole(Roles.HrAdmin);
            (await db.Set<ListItem>().SingleOrDefaultAsync(i => i.Id == id, ct) ?? throw new NotFoundException("Entry"))
                .Set(Text(body.Name, "Name"), Bangla(body.NameBn), body.IsActive, body.More);
            await db.SaveChangesAsync(ct);
            return new { Id = id };
        });

        org.MapGet("/lists/{id:guid}/uses", (Guid id, Removal removal, CancellationToken ct) => removal.UsesAsync<ListItem>(id, ct));
        org.MapDelete("/lists/{id:guid}", (Guid id, Removal removal, CancellationToken ct) => removal.RemoveAsync<ListItem>(id, ct));

        org.MapGet("/plan/{year:int}", async (int year, HrmsDbContext db, ICurrentUser user, CancellationToken ct) =>
        {
            user.RequireRole(Roles.HrAdmin, Roles.HrHead, Roles.Management);
            return await db.Set<PlanLine>().Where(l => l.Year == year).Select(l => new { l.PositionId, l.Headcount, l.Note }).ToListAsync(ct);
        });

        org.MapPut("/plan/{year:int:range(2000,2100)}/{positionId:guid}", async (int year, Guid positionId, PlanBody body, HrmsDbContext db, ICurrentUser user, CancellationToken ct) =>
        {
            user.RequireRole(Roles.HrAdmin);
            if (!await db.Set<Position>().AnyAsync(p => p.Id == positionId, ct))
                throw new NotFoundException("Position");
            var line = await db.Set<PlanLine>().SingleOrDefaultAsync(l => l.Year == year && l.PositionId == positionId, ct);
            if (line is null)
                db.Add(line = new PlanLine(year, positionId));
            line.Set(body.Headcount, body.Note);
            await db.SaveChangesAsync(ct);
            return new { line.Id };
        });
    }

    private static async Task<IEnumerable<object>> Versions<T>(HrmsDbContext db, Guid id, CancellationToken ct) =>
        (await db.Set<OrgVersion>().AsNoTracking().Where(v => v.SubjectId == id).OrderByDescending(v => v.EffectiveFrom).ThenByDescending(v => v.MadeAt).ToListAsync(ct))
            .Select(v => new { v.EffectiveFrom, v.MadeByName, v.MadeAt, v.Problem, IsPlanned = v.AppliedAt == null, Data = OrganizationService.Read<T>(v.Data) });

    private static UnitData Clean(UnitData data) => data with { Name = Text(data.Name, "Name"), NameBn = Bangla(data.NameBn) };
    private static PositionData Clean(PositionData data) => data with { Title = Text(data.Title, "Title"), TitleBn = Bangla(data.TitleBn), More = data.More?.Checked() };
    private static string? Bangla(string? value) => string.IsNullOrWhiteSpace(value) ? null : Text(value, "Bangla name");

    private static string Text(string? value, string field) =>
        string.IsNullOrWhiteSpace(value) || value.Trim().Length > 200
            ? throw new DomainException("text.invalid", $"{field} is required and may hold 200 characters.")
            : value.Trim();

    private static async Task<IResult> Add<T>(HrmsDbContext db, T entity, CancellationToken ct) where T : TenantEntity
    {
        db.Add(entity);
        await db.SaveChangesAsync(ct);
        return Created(entity.Id);
    }

    private static IResult Created(Guid id) => Results.Json(new { Id = id }, statusCode: StatusCodes.Status201Created);
}
