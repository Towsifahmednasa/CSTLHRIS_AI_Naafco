using Hrms.Contracts;
using Hrms.Platform;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.Builder;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Hrms.Engagement;

internal sealed class EngagementModel : IModuleModel
{
    private const string Schema = "eng";

    public void Configure(ModelBuilder model)
    {
        model.Entity<EngagementSettings>(s =>
        {
            s.ToTable("Settings", Schema);
            s.HasIndex(x => x.TenantId).IsUnique();
            s.Property(x => x.Data).IsJson(-1);
        });
        model.Entity<Survey>(s =>
        {
            s.ToTable("Survey", Schema);
            s.HasIndex(x => new { x.TenantId, x.State });
            s.Property(x => x.Data).IsJson(-1);
            s.Property(x => x.Summary!).IsJson(-1);
            s.Ignore(x => x.Series);
        });
        model.Entity<SurveyInvitation>(i =>
        {
            i.ToTable("SurveyInvitation", Schema);
            i.HasIndex(x => new { x.TenantId, x.SurveyId, x.EmploymentId }).IsUnique();
            i.HasIndex(x => new { x.TenantId, x.EmploymentId });
            i.HasOne<Survey>().WithMany().HasForeignKey(x => x.SurveyId).OnDelete(DeleteBehavior.Restrict);
        });
        model.Entity<SurveyReply>(r =>
        {
            r.ToTable("SurveyReply", Schema);
            r.HasIndex(x => new { x.TenantId, x.SurveyId });
            r.Property(x => x.Answers).IsJson(-1);
            r.HasOne<Survey>().WithMany().HasForeignKey(x => x.SurveyId).OnDelete(DeleteBehavior.Restrict);
        });
        model.Entity<Recognition>(r =>
        {
            r.ToTable("Recognition", Schema);
            r.HasIndex(x => new { x.TenantId, x.At });
            r.HasIndex(x => new { x.TenantId, x.FromId, x.At });
            r.Property(x => x.Text).HasMaxLength(1000);
            r.Property(x => x.RemovedWhy).HasMaxLength(500);
        });
        model.Entity<RecognitionPerson>(p =>
        {
            p.ToTable("RecognitionPerson", Schema);
            p.HasIndex(x => new { x.TenantId, x.RecognitionId, x.EmploymentId }).IsUnique();
            p.HasIndex(x => new { x.TenantId, x.EmploymentId });
            p.HasOne<Recognition>().WithMany().HasForeignKey(x => x.RecognitionId).OnDelete(DeleteBehavior.Restrict);
        });
        model.Entity<Applause>(a =>
        {
            a.ToTable("Applause", Schema);
            a.HasIndex(x => new { x.TenantId, x.RecognitionId, x.EmploymentId }).IsUnique();
            a.HasOne<Recognition>().WithMany().HasForeignKey(x => x.RecognitionId).OnDelete(DeleteBehavior.Restrict);
        });
        model.Entity<CompanyEvent>(e =>
        {
            e.ToTable("Event", Schema);
            e.HasIndex(x => new { x.TenantId, x.Starts });
            e.Property(x => x.Data).IsJson(-1);
        });
        model.Entity<EventAnswer>(a =>
        {
            a.ToTable("EventAnswer", Schema);
            a.HasIndex(x => new { x.TenantId, x.EventId, x.EmploymentId }).IsUnique();
            a.HasOne<CompanyEvent>().WithMany().HasForeignKey(x => x.EventId).OnDelete(DeleteBehavior.Restrict);
        });
        model.Entity<Suggestion>(s =>
        {
            s.ToTable("Suggestion", Schema);
            s.HasIndex(x => new { x.TenantId, x.State });
            s.Property(x => x.Text).HasMaxLength(4000);
            s.Property(x => x.Answer).HasMaxLength(2000);
            s.Ignore(x => x.HidesAuthor);
        });
        model.Entity<SuggestionVote>(v =>
        {
            v.ToTable("SuggestionVote", Schema);
            v.HasIndex(x => new { x.TenantId, x.SuggestionId, x.EmploymentId }).IsUnique();
            v.HasOne<Suggestion>().WithMany().HasForeignKey(x => x.SuggestionId).OnDelete(DeleteBehavior.Restrict);
        });
        model.Entity<ActionItem>(a =>
        {
            a.ToTable("Action", Schema);
            a.HasIndex(x => new { x.TenantId, x.State, x.Due });
            a.HasIndex(x => new { x.TenantId, x.OwnerId });
            a.Property(x => x.Text).HasMaxLength(2000);
            a.Property(x => x.Notes).IsJson(-1);
        });
        model.Entity<Case>(c =>
        {
            c.ToTable("Case", Schema);
            c.HasIndex(x => new { x.TenantId, x.Number }).IsUnique();
            c.HasIndex(x => new { x.TenantId, x.KeyHash }).IsUnique().HasFilter("[KeyHash] IS NOT NULL");
            c.HasIndex(x => new { x.TenantId, x.RaisedById });
            c.Property(x => x.KeyHash).HasMaxLength(32);
            c.Property(x => x.Text).HasMaxLength(-1);
            c.Property(x => x.Outcome).HasMaxLength(4000);
            c.Property(x => x.Excluded).IsJson(-1);
            c.Ignore(x => x.IsAnonymous).Ignore(x => x.IsOver).Ignore(x => x.HidesAuthor);
        });
        model.Entity<CaseEntry>(e =>
        {
            e.ToTable("CaseEntry", Schema);
            e.HasIndex(x => new { x.TenantId, x.CaseId, x.Order }).IsUnique();
            e.Property(x => x.Text).HasMaxLength(-1);
            e.HasOne<Case>().WithMany().HasForeignKey(x => x.CaseId).OnDelete(DeleteBehavior.Restrict);
        });
        model.Entity<CaseFile>(f =>
        {
            f.ToTable("CaseFile", Schema);
            f.HasIndex(x => new { x.TenantId, x.CaseId });
            f.HasOne<Case>().WithMany().HasForeignKey(x => x.CaseId).OnDelete(DeleteBehavior.Restrict);
        });
    }
}

public static class EngagementModule
{
    public static IServiceCollection AddEngagement(this IServiceCollection services) => services.AddSingleton<IModuleModel, EngagementModel>()
        .AddScoped<People>()
        .AddScoped<SurveyService>()
        .AddScoped<ISurveyFigures, SurveyFigures>()
        .AddScoped<RecognitionService>()
        .AddScoped<EventService>()
        .AddScoped<SuggestionService>()
        .AddScoped<ActionService>()
        .AddScoped<CaseService>()
        .AddScoped<IBackgroundWork>(p => p.GetRequiredService<SurveyService>())
        .AddScoped<IBackgroundWork>(p => p.GetRequiredService<EventService>())
        .AddScoped<IBackgroundWork>(p => p.GetRequiredService<ActionService>())
        .AddScoped<IBackgroundWork>(p => p.GetRequiredService<CaseService>())
        .AddScoped<IAssistantTools, EngagementTools>();

    public static void MapEngagement(this IEndpointRouteBuilder api)
    {
        var engagement = api.MapGroup("/engagement").WithTags("Engagement");
        engagement.MapSurveys();
        engagement.MapCommunity();
        engagement.MapCases();
    }

    internal static async Task<object> Done(Guid id, Task work)
    {
        await work;
        return new { Id = id };
    }

    internal static async Task<IResult> Added(Task<Guid> work) => Results.Json(new { Id = await work }, statusCode: StatusCodes.Status201Created);
}
