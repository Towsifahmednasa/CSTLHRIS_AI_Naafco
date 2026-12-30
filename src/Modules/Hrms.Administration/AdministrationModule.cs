using Hrms.Contracts;
using Hrms.Platform;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Hrms.Administration;

internal sealed class AdministrationModel : IModuleModel
{
    private const string Schema = "admin";

    public void Configure(ModelBuilder model)
    {
        model.Entity<CompanyProfile>(c =>
        {
            c.ToTable("Company", Schema);
            c.HasIndex(x => x.TenantId).IsUnique();
            c.Property(x => x.Data).IsJson(-1);
            c.Property(x => x.OffAreas).IsJson();
            c.Property(x => x.SetupMarks).IsJson(-1);
        });
        model.Entity<CompanyLogo>().ToTable("Logo", Schema);
        model.Entity<Webhook>(w =>
        {
            w.ToTable("Webhook", Schema);
            w.Property(x => x.Address).HasMaxLength(500);
            w.Property(x => x.Key).HasMaxLength(500);
            w.Property(x => x.Events).IsJson();
        });
        model.Entity<WebhookDelivery>(d =>
        {
            d.ToTable("WebhookDelivery", Schema);
            d.HasIndex(x => new { x.TenantId, x.NextAt }).HasFilter("[NextAt] IS NOT NULL");
            d.HasIndex(x => new { x.TenantId, x.WebhookId, x.At });
            d.Property(x => x.Body).HasMaxLength(-1);
            d.HasOne<Webhook>().WithMany().HasForeignKey(x => x.WebhookId).OnDelete(DeleteBehavior.Restrict);
            d.Ignore(x => x.State);
        });
        model.Entity<CustomField>(f =>
        {
            f.ToTable("CustomField", Schema);
            f.HasIndex(x => new { x.TenantId, x.Code }).IsUnique();
            f.Property(x => x.Data).IsJson(-1);
        });
        model.Entity<CustomValue>(v =>
        {
            v.ToTable("CustomValue", Schema);
            v.HasIndex(x => new { x.TenantId, x.EmploymentId, x.FieldId }).IsUnique();
            v.Property(x => x.Value).HasMaxLength(1000);
            v.HasOne<CustomField>().WithMany().HasForeignKey(x => x.FieldId).OnDelete(DeleteBehavior.Restrict);
        });
        model.Entity<OutgoingEmail>(e =>
        {
            e.ToTable("OutgoingEmail", Schema);
            e.HasIndex(x => new { x.TenantId, x.NextAt });
            e.HasIndex(x => new { x.TenantId, x.About });
            e.HasIndex(x => new { x.TenantId, x.At });
            e.Property(x => x.To).HasMaxLength(320);
            e.Property(x => x.Body).HasMaxLength(-1);
            e.Property(x => x.Calendar).HasMaxLength(4000);
            e.Ignore(x => x.State);
        });
    }
}

public static class AdministrationModule
{
    public static IServiceCollection AddAdministration(this IServiceCollection services) => services
        .AddSingleton<IModuleModel, AdministrationModel>()
        .AddSingleton<IPostOffice, SmtpPostOffice>()
        .AddScoped<IMailbox, ImapMailbox>()
        .AddSingleton<CompanyMemory>()
        .AddScoped<Company>()
        .AddScoped<ICompany>(p => p.GetRequiredService<Company>())
        .AddScoped<ISetupSteps, CompanySteps>()
        .AddScoped<IEvents, Events>()
        .AddScoped<Webhooks>()
        .AddScoped<IPromptWork>(p => p.GetRequiredService<Webhooks>())
        .AddScoped<AuditReader>()
        .AddScoped<Emails>()
        .AddScoped<IEmail>(p => p.GetRequiredService<Emails>())
        .AddScoped<IPromptWork>(p => p.GetRequiredService<Emails>());

    public static void MapAdministration(this IEndpointRouteBuilder api)
    {
        api.MapCompany();
        api.MapIntegration();
        api.MapCustomFields();
        api.MapAudit();
        api.MapStatus();
        api.MapChecks();
    }
}
