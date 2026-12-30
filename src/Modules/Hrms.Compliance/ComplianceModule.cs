using Hrms.Contracts;
using Hrms.Platform;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Hrms.Compliance;

internal sealed class ComplianceModel : IModuleModel
{
    private const string Schema = "comp";

    public void Configure(ModelBuilder model)
    {
        model.Entity<ComplianceSettings>(s =>
        {
            s.ToTable("Settings", Schema);
            s.HasIndex(x => x.TenantId).IsUnique();
            s.Property(x => x.Data).IsJson(-1);
        });
        model.Entity<Duty>(d =>
        {
            d.ToTable("Duty", Schema);
            d.Property(x => x.Data).IsJson(-1);
        });
        model.Entity<DutyTask>(t =>
        {
            t.ToTable("DutyTask", Schema);
            t.HasIndex(x => new { x.TenantId, x.DutyId, x.Due }).IsUnique();
            t.HasIndex(x => new { x.TenantId, x.State, x.Due });
            t.HasIndex(x => new { x.TenantId, x.OwnerId });
            t.Property(x => x.Note).HasMaxLength(1000);
            t.HasOne<Duty>().WithMany().HasForeignKey(x => x.DutyId).OnDelete(DeleteBehavior.Restrict);
        });
        model.Entity<ComplianceFile>(f =>
        {
            f.ToTable("File", Schema);
            f.HasIndex(x => new { x.TenantId, x.Owner, x.OwnerId });
        });
        model.Entity<Incident>(i =>
        {
            i.ToTable("Incident", Schema);
            i.HasIndex(x => new { x.TenantId, x.Number }).IsUnique();
            i.HasIndex(x => new { x.TenantId, x.At });
            i.Property(x => x.Text).HasMaxLength(-1);
            i.Property(x => x.Cause).HasMaxLength(4000);
            i.Property(x => x.Result).HasMaxLength(4000);
            i.Property(x => x.Actions).IsJson(-1);
            i.Property(x => x.More).IsJson(-1);
        });
        model.Entity<Contractor>(c =>
        {
            c.ToTable("Contractor", Schema);
            c.Property(x => x.Data).IsJson(-1);
        });
        model.Entity<ContractorWorker>(w =>
        {
            w.ToTable("ContractorWorker", Schema);
            w.HasIndex(x => new { x.TenantId, x.ContractorId });
            w.Property(x => x.Data).IsJson(4000);
            w.HasOne<Contractor>().WithMany().HasForeignKey(x => x.ContractorId).OnDelete(DeleteBehavior.Restrict);
        });
        model.Entity<Discipline>(d =>
        {
            d.ToTable("Discipline", Schema);
            d.HasIndex(x => new { x.TenantId, x.Number }).IsUnique();
            d.HasIndex(x => new { x.TenantId, x.EmploymentId });
            foreach (var text in new[] { nameof(Discipline.Text), nameof(Discipline.Notice), nameof(Discipline.Answer), nameof(Discipline.HearingNotes), nameof(Discipline.Reason), nameof(Discipline.Appeal), nameof(Discipline.AppealAnswer) })
                d.Property(text).HasMaxLength(-1);
            d.Property(x => x.RowVersion).IsRowVersion();
            d.Ignore(x => x.IsKnown);
        });
    }
}

public static class ComplianceModule
{
    public static IServiceCollection AddCompliance(this IServiceCollection services) => services.AddSingleton<IModuleModel, ComplianceModel>()
        .AddScoped<DutyService>()
        .AddScoped<IncidentService>()
        .AddScoped<ContractorService>()
        .AddScoped<DisciplineService>()
        .AddScoped<IApprovedChangeHandler>(p => new LazyHandler<DisciplineService>(p, DisciplineService.DecisionType))
        .AddScoped<IBackgroundWork>(p => p.GetRequiredService<DutyService>())
        .AddScoped<IBackgroundWork>(p => p.GetRequiredService<IncidentService>())
        .AddScoped<IBackgroundWork>(p => p.GetRequiredService<DisciplineService>())
        .AddScoped<IRetention, CaseRetention>()
        .AddScoped<IOpenMatters, DueDuties>()
        .AddScoped<IOpenMatters, ContractorPapers>()
        .AddScoped<IAssistantTools, ComplianceTools>();

    public static void MapCompliance(this IEndpointRouteBuilder api)
    {
        var compliance = api.MapGroup("/compliance").WithTags("Compliance");
        compliance.MapDuties();
        compliance.MapContractors();
        compliance.MapIncidents();
        compliance.MapCases();
        compliance.MapReports();
    }
}
