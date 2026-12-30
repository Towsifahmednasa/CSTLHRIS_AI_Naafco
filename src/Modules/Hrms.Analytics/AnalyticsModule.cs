using Hrms.Contracts;
using Hrms.Platform;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Hrms.Analytics;

internal sealed class AnalyticsModel : IModuleModel
{
    private const string Schema = "bi";

    public void Configure(ModelBuilder model)
    {
        model.Entity<AnalyticsSettings>(s =>
        {
            s.ToTable("Settings", Schema);
            s.HasIndex(x => x.TenantId).IsUnique();
            s.Property(x => x.Data).IsJson();
        });
        model.Entity<Scenario>(s =>
        {
            s.ToTable("Scenario", Schema);
            s.Property(x => x.Input).IsJson();
        });
        model.Entity<SavedReport>(r =>
        {
            r.ToTable("SavedReport", Schema);
            r.HasIndex(x => new { x.TenantId, x.Name });
            r.Property(x => x.Spec).IsJson(-1);
        });
        model.Entity<ReportPlan>(p =>
        {
            p.ToTable("ReportPlan", Schema);
            p.HasIndex(x => new { x.TenantId, x.NextOn });
            p.Property(x => x.Data).IsJson(-1);
        });
        model.Entity<ReportRun>(r =>
        {
            r.ToTable("ReportRun", Schema);
            r.HasIndex(x => new { x.TenantId, x.At });
            r.Property(x => x.Sections).IsJson(1000);
            r.Property(x => x.UserIds).IsJson(-1);
            r.Property(x => x.EmploymentIds).IsJson(-1);
            r.Property(x => x.Data).IsJson(-1);
            r.HasOne<ReportPlan>().WithMany().HasForeignKey(x => x.PlanId).OnDelete(DeleteBehavior.Cascade);
        });
    }
}

public sealed record PlanBody(PlanData Data, DateOnly NextOn);
public sealed record ScenarioBody(string Name, ScenarioInput Input);

public static class AnalyticsModule
{
    public static IServiceCollection AddAnalytics(this IServiceCollection services) => services.AddSingleton<IModuleModel, AnalyticsModel>()
        .AddScoped<AnalyticsService>()
        .AddScoped<ReportService>()
        .AddScoped<ReportBuilder>()
        .AddScoped<IBackgroundWork>(p => p.GetRequiredService<ReportService>())
        .AddScoped<IRetention, ReportRetention>()
        .AddScoped<IAssistantTools, AnalyticsTools>();

    public static void MapAnalytics(this IEndpointRouteBuilder api)
    {
        var analytics = api.MapGroup("/analytics").WithTags("Analytics");
        analytics.MapGet("/", (AnalyticsService service, CancellationToken ct, DateOnly? from = null, DateOnly? to = null, Guid? unitId = null) => service.ViewAsync(from, to, unitId, ct));
        analytics.MapGet("/export.xlsx", async (AnalyticsService service, HrmsDbContext db, IAccessLog log, CancellationToken ct, DateOnly? from = null, DateOnly? to = null, Guid? unitId = null) =>
        {
            var view = await service.ViewAsync(from, to, unitId, ct);
            await log.NoteAsync("analytics", unitId ?? Guid.Empty, $"{view.From:yyyy-MM} – {view.To:yyyy-MM}{(view.Unit is null ? "" : ", " + view.Unit)}", null, ct);
            await db.SaveChangesAsync(ct);
            return Workbook.Of(view);
        });
        // Of the whole company only: a survey is not asked again for each department.
        analytics.MapGet("/surveys", async (AnalyticsService service, ISurveyFigures surveys, ICompany company, DateOnly from, DateOnly to, CancellationToken ct) =>
        {
            service.RequireEverybody();
            return Areas.IsOff(surveys.GetType(), await company.OffAsync(ct)) ? [] : await surveys.ClosedAsync(new(from.Year, from.Month, 1), new DateOnly(to.Year, to.Month, 1).AddMonths(1).AddDays(-1), ct);
        });
        analytics.MapPost("/explain", (AnalyticsService service, CancellationToken ct, DateOnly? from = null, DateOnly? to = null, Guid? unitId = null) => service.ExplainAsync(from, to, unitId, ct));
        analytics.MapGet("/choices", async (AnalyticsService service, IPositionDirectory positions, IDrafting drafting, ICurrentUser user, CancellationToken ct) =>
        {
            var rights = await service.RightsAsync(ct);
            return new
            {
                rights.Everybody, SeesPay = rights.Pay, KeepsReports = ReportService.Keepers.Any(user.IsInRole), KeepsSettings = user.IsInRole(Roles.HrHead), CanExplain = drafting.IsAvailable,
                Units = rights.Everybody ? (await positions.ChoicesAsync(ct)).Units.Select(u => new { u.Id, u.Name, u.ParentId }) : [],
            };
        });

        analytics.MapGet("/forecast", (AnalyticsService service, CancellationToken ct, Guid? unitId = null) => service.ForecastAsync(null, unitId, ct));
        analytics.MapPost("/forecast", (ScenarioInput input, AnalyticsService service, CancellationToken ct) => service.ForecastAsync(input, input.UnitId, ct));
        analytics.MapGet("/scenarios", async (AnalyticsService service, HrmsDbContext db, ICurrentUser user, BusinessCalendar calendar, CancellationToken ct) =>
        {
            service.RequireEverybody();
            return (await db.Set<Scenario>().AsNoTracking().OrderByDescending(s => s.At).Take(100).ToListAsync(ct)).Select(s => new { s.Id, s.Name, s.Input, s.ByName, At = calendar.Local(s.At), CanDelete = CanDelete(s, user) });
        });
        analytics.MapPost("/scenarios", async (ScenarioBody body, AnalyticsService service, HrmsDbContext db, ICurrentUser user, BusinessCalendar calendar, CancellationToken ct) =>
        {
            service.RequireEverybody();
            var scenario = new Scenario(Words.Text(body.Name, 100), body.Input.Checked(), user.UserId, user.DisplayName, calendar.Now);
            db.Add(scenario);
            await db.SaveChangesAsync(ct);
            return Results.Created($"/api/v1/analytics/scenarios/{scenario.Id}", new { scenario.Id });
        });
        analytics.MapDelete("/scenarios/{id:guid}", async (Guid id, AnalyticsService service, HrmsDbContext db, ICurrentUser user, CancellationToken ct) =>
        {
            service.RequireEverybody();
            var scenario = await db.Set<Scenario>().SingleOrDefaultAsync(s => s.Id == id, ct);
            if (scenario is null || !CanDelete(scenario, user))
                throw new NotFoundException("Scenario");
            db.Remove(scenario);
            await db.SaveChangesAsync(ct);
            return Results.NoContent();
        });
        analytics.MapPlans();
        analytics.MapBuilder();

        analytics.MapGet("/settings", async (AnalyticsService service, CancellationToken ct) =>
        {
            service.RequireEverybody();
            return await service.SettingsAsync(ct);
        });
        analytics.MapPut("/settings", async (AnalyticsSettingsData body, HrmsDbContext db, ICurrentUser user, CancellationToken ct) =>
        {
            user.RequireRole(Roles.HrHead);
            (await db.Set<AnalyticsSettings>().SingleAsync(ct)).Set(body);
            await db.SaveChangesAsync(ct);
            return body;
        });
    }

    private static bool CanDelete(Scenario s, ICurrentUser user) => s.ByUserId == user.UserId || user.IsInRole(Roles.HrHead);

    private static void MapPlans(this RouteGroupBuilder analytics)
    {
        // What was made. Whoever got a report finds it here, also without any other right in analytics.
        analytics.MapGet("/reports", async (HrmsDbContext db, ReportService service, ICurrentUser user, BusinessCalendar calendar, CancellationToken ct) =>
        {
            var all = ReportService.Keepers.Any(user.IsInRole);
            var runs = await db.Set<ReportRun>().AsNoTracking().OrderByDescending(r => r.At).Take(500).Select(r => new { r.Id, r.Name, r.At, r.UserIds, r.EmploymentIds }).ToListAsync(ct);
            return runs.Where(r => all || r.UserIds.Contains(user.UserId) || (user.EmploymentId is { } me && r.EmploymentIds.Contains(me))).Take(100).Select(r => new { r.Id, r.Name, At = calendar.Local(r.At) });
        });
        analytics.MapGet("/reports/{id:guid}", async (Guid id, ReportService reports, AnalyticsService service, BusinessCalendar calendar, CancellationToken ct) =>
        {
            var run = await reports.OpenAsync(id, ct);
            return new { run.Id, run.Name, At = calendar.Local(run.At), View = await service.ShowAsync(run.Data, run.Sections, null, ct) };
        });
        analytics.MapGet("/reports/{id:guid}/export.xlsx", async (Guid id, ReportService reports, AnalyticsService service, HrmsDbContext db, IAccessLog log, CancellationToken ct) =>
        {
            var run = await reports.OpenAsync(id, ct);
            var view = await service.ShowAsync(run.Data, run.Sections, null, ct);
            await log.NoteAsync("analytics", id, $"{run.Name}, {view.From:yyyy-MM} – {view.To:yyyy-MM}", null, ct);
            await db.SaveChangesAsync(ct);
            return Workbook.Of(view);
        });

        var plans = analytics.MapGroup("/plans");
        plans.MapGet("/", async (HrmsDbContext db, ICurrentUser user, IAccountDirectory accounts, IEmployeeDirectory employees, CancellationToken ct) =>
        {
            user.RequireRole(ReportService.Keepers);
            var all = await db.Set<ReportPlan>().AsNoTracking().OrderBy(p => p.NextOn).ToListAsync(ct);
            return new
            {
                Items = all.Select(p => new { p.Id, p.Data, p.NextOn, p.ByName }),
                People = (await employees.NamesAsync(all.SelectMany(p => p.Data.EmploymentIds).Distinct().ToList(), ct)).Select(n => new { Id = n.Key, Name = n.Value }),
                Accounts = (await accounts.FindAsync([], [Roles.HrHead, Roles.HrAdmin, Roles.Management, Roles.Payroll], ct)).OrderBy(a => a.Name).Select(a => new { a.UserId, a.Name }),
            };
        });
        plans.MapPost("/", async (PlanBody body, HrmsDbContext db, ReportService service, ICurrentUser user, BusinessCalendar calendar, CancellationToken ct) =>
        {
            user.RequireRole(ReportService.Keepers);
            var plan = new ReportPlan(body.Data.Checked(), Coming(body.NextOn, calendar), user.DisplayName);
            await service.CheckReadersAsync(plan.Data, ct);
            db.Add(plan);
            await db.SaveChangesAsync(ct);
            return Results.Created($"/api/v1/analytics/plans/{plan.Id}", new { plan.Id });
        });
        plans.MapPut("/{id:guid}", async (Guid id, PlanBody body, HrmsDbContext db, ReportService service, ICurrentUser user, BusinessCalendar calendar, CancellationToken ct) =>
        {
            user.RequireRole(ReportService.Keepers);
            var plan = await db.Set<ReportPlan>().SingleOrDefaultAsync(p => p.Id == id, ct) ?? throw new NotFoundException("Report");
            var data = body.Data.Checked();
            await service.CheckReadersAsync(data, ct);
            plan.Set(data, Coming(body.NextOn, calendar));
            await db.SaveChangesAsync(ct);
            return new { plan.Id };
        });
        plans.MapPost("/{id:guid}/make", async (Guid id, HrmsDbContext db, ReportService service, ICurrentUser user, CancellationToken ct) =>
        {
            user.RequireRole(ReportService.Keepers);
            var plan = await db.Set<ReportPlan>().SingleOrDefaultAsync(p => p.Id == id, ct) ?? throw new NotFoundException("Report");
            var run = await service.MakeAsync(plan, ct);
            await db.SaveChangesAsync(ct);
            return new { run.Id };
        });
    }

    private static DateOnly Coming(DateOnly day, BusinessCalendar calendar) =>
        day >= calendar.Today ? day : throw new DomainException("analytics.next", "The next day must not be in the past.");
}
