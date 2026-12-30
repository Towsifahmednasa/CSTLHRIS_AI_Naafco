using Hrms.Contracts;
using Hrms.Platform;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Hrms.Performance;

internal sealed class PerformanceModel : IModuleModel
{
    public void Configure(ModelBuilder model)
    {
        model.Entity<PerformanceSettings>(s =>
        {
            s.ToTable("Settings", "perf");
            s.HasIndex(x => x.TenantId).IsUnique();
            s.Property(x => x.Data).IsJson();
        });
        model.Entity<Kpi>(k =>
        {
            k.ToTable("Kpi", "perf");
            k.HasIndex(x => new { x.TenantId, x.Code }).IsUnique();
            k.Property(x => x.Rules).IsJson();
        });
        model.Entity<Cycle>(c =>
        {
            c.ToTable("Cycle", "perf");
            c.HasIndex(x => new { x.TenantId, x.State });
            c.Property(x => x.RowVersion).IsRowVersion();
        });
        model.Entity<GoalPlan>(p =>
        {
            p.ToTable("GoalPlan", "perf");
            p.HasIndex(x => new { x.TenantId, x.CycleId, x.EmploymentId }).IsUnique();
            p.Property(x => x.Goals).IsJson(-1);
            p.Property(x => x.RowVersion).IsRowVersion();
            p.HasOne<Cycle>().WithMany().HasForeignKey(x => x.CycleId).OnDelete(DeleteBehavior.Restrict);
        });
        model.Entity<Goal>(g =>
        {
            g.ToTable("Goal", "perf");
            g.Property(x => x.DoneSteps).IsJson();
            g.HasIndex(x => new { x.TenantId, x.CycleId, x.EmploymentId });
            g.Property(x => x.Data).IsJson();
            g.Property(x => x.Actual).HasPrecision(18, 2);
            g.Ignore(x => x.Progress);
            g.HasOne<Cycle>().WithMany().HasForeignKey(x => x.CycleId).OnDelete(DeleteBehavior.Restrict);
        });
        model.Entity<GoalUpdate>(u =>
        {
            u.ToTable("GoalUpdate", "perf");
            u.HasIndex(x => new { x.TenantId, x.GoalId });
            u.Property(x => x.Value).HasPrecision(18, 2);
            u.Property(x => x.Note).HasMaxLength(2000);
            u.HasOne<Goal>().WithMany().HasForeignKey(x => x.GoalId).OnDelete(DeleteBehavior.Restrict);
        });
        model.Entity<Review>(r =>
        {
            r.ToTable("Review", "perf");
            r.HasIndex(x => new { x.TenantId, x.CycleId, x.EmploymentId }).IsUnique();
            r.HasIndex(x => new { x.TenantId, x.ReviewerId });
            r.Property(x => x.Self).IsJson(-1);
            r.Property(x => x.Manager).IsJson(-1);
            r.Property(x => x.Score).HasPrecision(5, 2);
            r.Property(x => x.FinalNote).HasMaxLength(2000);
            r.Property(x => x.Answer).HasMaxLength(2000);
            r.Property(x => x.RowVersion).IsRowVersion();
            r.HasOne<Cycle>().WithMany().HasForeignKey(x => x.CycleId).OnDelete(DeleteBehavior.Restrict);
        });
        model.Entity<Feedback>(f =>
        {
            f.ToTable("Feedback", "perf");
            f.HasIndex(x => new { x.TenantId, x.ReviewId, x.GiverId }).IsUnique();
            f.HasIndex(x => new { x.TenantId, x.GiverId });
            f.Property(x => x.Text).IsJson(-1);
            f.HasOne<Review>().WithMany().HasForeignKey(x => x.ReviewId).OnDelete(DeleteBehavior.Restrict);
        });
        model.Entity<ImprovementPlan>(p =>
        {
            p.ToTable("ImprovementPlan", "perf");
            p.HasIndex(x => new { x.TenantId, x.EmploymentId });
            p.Property(x => x.Reason).HasMaxLength(2000);
            p.Property(x => x.Support).HasMaxLength(2000);
            p.Property(x => x.Outcome).HasMaxLength(2000);
            p.Property(x => x.Steps).IsJson(-1);
            p.Property(x => x.Talks).IsJson(-1);
            p.Property(x => x.RowVersion).IsRowVersion();
        });
        model.Entity<Competency>(c =>
        {
            c.ToTable("Competency", "skill");
            c.HasIndex(x => new { x.TenantId, x.Code }).IsUnique();
            c.Property(x => x.Rules).IsJson();
        });
        model.Entity<SkillNeed>(n =>
        {
            n.ToTable("SkillNeed", "skill");
            n.HasIndex(x => new { x.TenantId, x.CompetencyId });
            n.HasOne<Competency>().WithMany().HasForeignKey(x => x.CompetencyId).OnDelete(DeleteBehavior.Restrict);
        });
        model.Entity<SkillLevel>(l =>
        {
            l.ToTable("SkillLevel", "skill");
            l.HasIndex(x => new { x.TenantId, x.EmploymentId, x.CompetencyId });
            l.Property(x => x.Note).HasMaxLength(2000);
            l.HasOne<Competency>().WithMany().HasForeignKey(x => x.CompetencyId).OnDelete(DeleteBehavior.Restrict);
        });
        model.Entity<DevelopmentStep>(d =>
        {
            d.ToTable("DevelopmentStep", "skill");
            d.HasIndex(x => new { x.TenantId, x.EmploymentId });
            d.Property(x => x.Note).HasMaxLength(2000);
            d.HasOne<Competency>().WithMany().HasForeignKey(x => x.CompetencyId).OnDelete(DeleteBehavior.Restrict);
        });
        model.Entity<CareerStep>(s =>
        {
            s.ToTable("CareerStep", "skill");
            s.HasIndex(x => new { x.TenantId, x.FromId, x.ToId }).IsUnique();
        });
        model.Entity<SuccessionPlan>(p =>
        {
            p.ToTable("SuccessionPlan", "skill");
            p.HasIndex(x => new { x.TenantId, x.PositionId }).IsUnique();
            p.Property(x => x.Successors).IsJson(-1);
        });
        model.Entity<Potential>(p =>
        {
            p.ToTable("Potential", "skill");
            p.HasIndex(x => new { x.TenantId, x.EmploymentId }).IsUnique();
            p.Property(x => x.Note).HasMaxLength(2000);
        });
        model.Entity<Talk>(t =>
        {
            t.ToTable("Talk", "perf");
            t.HasIndex(x => new { x.TenantId, x.EmploymentId, x.On });
            t.HasIndex(x => new { x.TenantId, x.LeaderId });
            t.Property(x => x.Text).HasMaxLength(2000);
            t.Property(x => x.Own).HasMaxLength(2000);
            t.Property(x => x.Answer).HasMaxLength(2000);
            t.Property(x => x.Steps).IsJson(-1);
        });
    }
}

public static class PerformanceModule
{
    public static IServiceCollection AddPerformance(this IServiceCollection services) => services
        .AddSingleton<IModuleModel, PerformanceModel>()
        .AddScoped<GoalService>()
        .AddScoped<ReviewService>()
        .AddScoped<ImprovementService>()
        .AddScoped<IApprovedChangeHandler>(p => new LazyHandler<GoalService>(p, GoalService.PlanType))
        .AddScoped<IApprovedChangeHandler>(p => new LazyHandler<ReviewService>(p, ReviewService.ResultsType))
        .AddScoped<IApprovedChangeHandler>(p => new LazyHandler<ImprovementService>(p, ImprovementService.PlanType))
        .AddScoped<IBackgroundWork>(p => p.GetRequiredService<ReviewService>())
        .AddScoped<IAssistantTools, PerformanceTools>()
        .AddScoped<ISkillCatalogue, SkillCatalogue>()
        .AddScoped<IRatings, LatestRatings>()
        .AddScoped<IOpenMatters, DueTalks>()
        .AddScoped<IOpenMatters, JobsWithoutSuccessor>();

    public static void MapPerformance(this IEndpointRouteBuilder api)
    {
        var performance = api.MapGroup("/performance").WithTags("Performance");
        performance.MapSetup();
        performance.MapGoals();
        performance.MapPerson();
        performance.MapReviews();
        performance.MapImprovement();
        performance.MapTalks();
        var skills = api.MapGroup("/skills").WithTags("Skills");
        skills.MapSkills();
        skills.MapTalent();
    }

    internal static string Text(string? value, int most = 200) => value?.Trim() is { Length: > 0 } text && text.Length <= most ? text
        : throw new DomainException("text.required", "A text is missing or too long.");

    internal static string? Optional(string? value) => string.IsNullOrWhiteSpace(value) ? null : Text(value);

    /// <summary>What people write in their own words. Empty is allowed.</summary>
    internal static string? Long(string? value) => string.IsNullOrWhiteSpace(value) ? null : Text(value, 2000);

    internal static string? Cut(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim() is { Length: > 2000 } text ? text[..2000] : value.Trim();

    internal static async Task<IResult> AddAsync<T>(T item, HrmsDbContext db, ICurrentUser user, CancellationToken ct) where T : TenantEntity
    {
        user.RequireRole(Roles.HrAdmin, Roles.HrHead);
        db.Add(item);
        await db.SaveChangesAsync(ct);
        return Results.Json(new { item.Id }, statusCode: StatusCodes.Status201Created);
    }

    internal static async Task<object> ChangeAsync<T>(Guid id, Action<T> change, HrmsDbContext db, ICurrentUser user, CancellationToken ct) where T : TenantEntity
    {
        user.RequireRole(Roles.HrAdmin, Roles.HrHead);
        change(await db.Set<T>().SingleOrDefaultAsync(x => x.Id == id, ct) ?? throw new NotFoundException("Record"));
        await db.SaveChangesAsync(ct);
        return new { Id = id };
    }

    internal static async Task<object> Done(Guid id, Task work)
    {
        await work;
        return new { Id = id };
    }
}
