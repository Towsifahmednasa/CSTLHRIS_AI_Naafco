using Hrms.Contracts;
using Hrms.Platform;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.Builder;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Hrms.Helpdesk;

internal sealed class HelpdeskModel : IModuleModel
{
    private const string Schema = "help";

    public void Configure(ModelBuilder model)
    {
        model.Entity<HelpdeskSettings>(s =>
        {
            s.ToTable("Settings", Schema);
            s.HasIndex(x => x.TenantId).IsUnique();
            s.Property(x => x.Data).IsJson(-1);
        });
        model.Entity<Category>(c =>
        {
            c.ToTable("Category", Schema);
            c.Property(x => x.Data).IsJson(-1);
        });
        model.Entity<Ticket>(t =>
        {
            t.ToTable("Ticket", Schema);
            t.HasIndex(x => new { x.TenantId, x.Number }).IsUnique();
            t.HasIndex(x => new { x.TenantId, x.RequesterId });
            t.HasIndex(x => new { x.TenantId, x.State, x.SolveDue });
            t.HasIndex(x => new { x.TenantId, x.At });
            t.Property(x => x.RatingNote).HasMaxLength(1000);
            t.Property(x => x.More).IsJson();
            t.Ignore(x => x.IsOver);
            t.HasOne<Category>().WithMany().HasForeignKey(x => x.CategoryId).OnDelete(DeleteBehavior.Restrict);
        });
        model.Entity<TicketEntry>(e =>
        {
            e.ToTable("TicketEntry", Schema);
            e.HasIndex(x => new { x.TenantId, x.TicketId, x.Order }).IsUnique();
            e.Property(x => x.Text).HasMaxLength(-1);
            e.HasOne<Ticket>().WithMany().HasForeignKey(x => x.TicketId).OnDelete(DeleteBehavior.Restrict);
        });
        model.Entity<TicketFile>(f =>
        {
            f.ToTable("TicketFile", Schema);
            f.HasIndex(x => new { x.TenantId, x.TicketId });
            f.HasOne<Ticket>().WithMany().HasForeignKey(x => x.TicketId).OnDelete(DeleteBehavior.Restrict);
        });
        model.Entity<Reply>(r =>
        {
            r.ToTable("Reply", Schema);
            r.Property(x => x.Data).IsJson(-1);
        });
        model.Entity<TakenEmail>(e =>
        {
            e.ToTable("TakenEmail", Schema);
            e.HasIndex(x => new { x.TenantId, x.MessageId }).IsUnique();
        });
        model.Entity<Article>(a =>
        {
            a.ToTable("Article", Schema);
            a.Property(x => x.Data).IsJson(-1);
        });
        model.Entity<ArticleVote>(v =>
        {
            v.ToTable("ArticleVote", Schema);
            v.HasIndex(x => new { x.TenantId, x.ArticleId, x.EmploymentId }).IsUnique();
            v.HasOne<Article>().WithMany().HasForeignKey(x => x.ArticleId).OnDelete(DeleteBehavior.Restrict);
        });
    }
}

public static class HelpdeskModule
{
    public static IServiceCollection AddHelpdesk(this IServiceCollection services) => services.AddSingleton<IModuleModel, HelpdeskModel>()
        .AddScoped<TicketService>()
        .AddScoped<ArticleService>()
        .AddScoped<IBackgroundWork>(p => p.GetRequiredService<TicketService>())
        .AddScoped<IBackgroundWork, EmailTickets>()
        .AddScoped<IRetention, TicketRetention>()
        .AddScoped<IOpenMatters, WaitingTickets>()
        .AddScoped<ISearch, HelpSearch>()
        .AddScoped<IAssistantTools, HelpdeskTools>();

    public static void MapHelpdesk(this IEndpointRouteBuilder api)
    {
        var help = api.MapGroup("/helpdesk").WithTags("Helpdesk");
        help.MapTickets();
        help.MapArticles();
        help.MapReplies();
        help.MapSetup();
    }
}
