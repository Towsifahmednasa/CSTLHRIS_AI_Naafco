using System.Text.Json;
using Hrms.Contracts;
using Hrms.Platform;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using OpenAI;

namespace Hrms.Assistant;

public sealed class AssistantOptions
{
    /// <summary>Left empty for OpenAI. Any service that speaks the same language can be named here.</summary>
    public string? Endpoint { get; set; }
    public string Model { get; set; } = "";
    public string ApiKey { get; set; } = "";

    /// <summary>Finds policy passages by meaning. Left empty, they are found by their words only.</summary>
    public string EmbeddingModel { get; set; } = "";
    public int QuestionsPerDay { get; set; } = 100;
    public int MaxAnswerTokens { get; set; } = 4000;

    /// <summary>How long a reasoning model thinks: None, Low, Medium or High. Left empty, the model decides; models that do not reason refuse it.</summary>
    public ReasoningEffort? Effort { get; set; }

    /// <summary>For the whole customer in 24 hours, so that a fault or a misuse cannot cost without end.</summary>
    public long TokensPerDay { get; set; } = 2_000_000;

    public bool IsSetUp => Model != "" && ApiKey != "";
}

public sealed class AssistantModel : IModuleModel
{
    public void Configure(ModelBuilder model)
    {
        model.Entity<AssistantTurn>(t =>
        {
            t.ToTable("Turn", "ai");
            t.HasIndex(x => new { x.TenantId, x.UserId, x.At });
            t.HasIndex(x => new { x.TenantId, x.ConversationId });
            t.Property(x => x.Question).HasMaxLength(-1);
            t.Property(x => x.Answer).HasMaxLength(-1);
            JsonList(t.Property(x => x.Agents));
            JsonList(t.Property(x => x.Tools));
            JsonList(t.Property(x => x.Sources));
            JsonList(t.Property(x => x.Forms));
            t.Property(x => x.RatingComment).HasMaxLength(500);
        });
        model.Entity<AssistantDraft>(d =>
        {
            d.ToTable("Draft", "ai");
            d.HasIndex(x => new { x.TenantId, x.SubjectId });
            d.HasIndex(x => new { x.TenantId, x.UserId, x.At });
            d.Property(x => x.Input).HasMaxLength(-1);
            d.Property(x => x.Output).HasMaxLength(-1);
        });
        model.Entity<AgentSetting>(a =>
        {
            a.ToTable("AgentSetting", "ai");
            a.HasIndex(x => new { x.TenantId, x.AgentKey }).IsUnique();
            a.Property(x => x.ExtraInstructions).HasMaxLength(2000);
        });
        model.Entity<AssistantCheck>(c =>
        {
            c.ToTable("Check", "ai");
            JsonList(c.Property(x => x.Results));
        });
    }

    private static void JsonList<T>(PropertyBuilder<List<T>> property) => property.HasMaxLength(-1).HasConversion(
        list => JsonSerializer.Serialize(list, JsonSerializerOptions.Default),
        json => JsonSerializer.Deserialize<List<T>>(json, JsonSerializerOptions.Default)!,
        new ValueComparer<List<T>>((a, b) => a!.SequenceEqual(b!), list => list.Count, list => list.ToList()));
}

public sealed record QuestionBody(Guid? ConversationId, string? Question);
public sealed record RatingBody(Rating Rating, string? Comment);
public sealed record AgentBody(bool IsEnabled, string? ExtraInstructions);

public static class AssistantModule
{
    public static IServiceCollection AddAssistant(this IServiceCollection services, IConfiguration configuration)
    {
        services.Configure<AssistantOptions>(configuration.GetSection("Assistant"));
        services.AddSingleton<IModuleModel, AssistantModel>();
        services.AddScoped<AssistantService>();
        services.AddScoped<IDrafting>(provider => provider.GetRequiredService<AssistantService>());
        services.AddScoped<ITextEmbedding>(provider => provider.GetRequiredService<AssistantService>());
        services.AddScoped<AssistantChecks>();
        services.AddSingleton(provider => ModelClients.Service(provider.GetRequiredService<IOptions<AssistantOptions>>().Value));
        services.AddSingleton(provider => ModelClients.Chat(provider.GetRequiredService<OpenAIClient>(), provider.GetRequiredService<IOptions<AssistantOptions>>().Value));
        services.AddSingleton<IEmbeddingGenerator<string, Embedding<float>>>(provider => provider.GetRequiredService<OpenAIClient>()
            .GetEmbeddingClient(provider.GetRequiredService<IOptions<AssistantOptions>>().Value.EmbeddingModel).AsIEmbeddingGenerator());
        return services;
    }

    public static void MapAssistant(this IEndpointRouteBuilder api)
    {
        var assistant = api.MapGroup("/assistant").WithTags("Assistant");

        assistant.MapGet("/", (IOptions<AssistantOptions> options) => new { options.Value.IsSetUp });

        assistant.MapPost("/questions", async (QuestionBody body, AssistantService service, CancellationToken ct) =>
        {
            var turn = await service.AskAsync(body.ConversationId, body.Question, ct);
            return new { turn.ConversationId, turn.Id, turn.Answer, turn.Tools, turn.Sources, turn.Forms };
        });

        // A person sees only their own conversations. Not even HR reads somebody else's.
        assistant.MapGet("/conversations/{id:guid}", async (Guid id, HrmsDbContext db, ICurrentUser user, CancellationToken ct) =>
            await db.Set<AssistantTurn>().AsNoTracking().Where(t => t.ConversationId == id && t.UserId == user.UserId && t.Answer != null)
                .OrderBy(t => t.At).Select(t => new { t.Id, t.Question, t.Answer, t.Tools, t.Sources, t.Forms, t.Rating }).ToListAsync(ct));

        assistant.MapPut("/turns/{id:guid}/rating", async (Guid id, RatingBody body, HrmsDbContext db, ICurrentUser user, CancellationToken ct) =>
        {
            (await db.Set<AssistantTurn>().SingleOrDefaultAsync(t => t.Id == id && t.UserId == user.UserId, ct) ?? throw new NotFoundException("Answer"))
                .Rate(body.Rating, body.Comment);
            await db.SaveChangesAsync(ct);
            return new { Id = id };
        });

        // Numbers and what people wrote for HR. Never anybody's questions or answers.
        assistant.MapGet("/control", async (HrmsDbContext db, ICurrentUser user, TimeProvider clock, IOptions<AssistantOptions> options, CancellationToken ct) =>
        {
            user.RequireRole(Roles.HrAdmin, Roles.HrHead);
            var since = clock.GetUtcNow().AddDays(-30);
            var turns = await db.Set<AssistantTurn>().Where(t => t.At > since)
                .Select(t => new { t.At, t.UserId, IsAnswered = t.Answer != null, t.Agents, t.Tokens, t.Milliseconds, t.Rating, t.RatingComment }).ToListAsync(ct);
            var drafts = await db.Set<AssistantDraft>().Where(d => d.At > since).Select(d => d.Tokens).ToListAsync(ct);
            var settings = await db.Set<AgentSetting>().ToDictionaryAsync(s => s.AgentKey, ct);
            var times = turns.Where(t => t.IsAnswered).Select(t => t.Milliseconds).Order().ToList();
            return new
            {
                options.Value.IsSetUp, options.Value.Model, options.Value.EmbeddingModel, options.Value.QuestionsPerDay, options.Value.TokensPerDay,
                Questions = turns.Count, People = turns.Select(t => t.UserId).Distinct().Count(), Failed = turns.Count(t => !t.IsAnswered), Drafts = drafts.Count,
                Tokens = turns.Sum(t => t.Tokens) + drafts.Sum(), MedianMilliseconds = times.Count == 0 ? 0 : times[times.Count / 2],
                Good = turns.Count(t => t.Rating == Rating.Good), Bad = turns.Count(t => t.Rating == Rating.Bad),
                Comments = turns.Where(t => t.RatingComment != null).OrderByDescending(t => t.At).Take(50).Select(t => new { t.At, t.Rating, Comment = t.RatingComment, t.Agents }),
                Agents = Agents.All.Select(a => new
                {
                    a.Key, a.Id, a.Tools, IsEnabled = settings.GetValueOrDefault(a.Key)?.IsEnabled ?? true, settings.GetValueOrDefault(a.Key)?.ExtraInstructions,
                    Questions = turns.Count(t => t.Agents.Contains(a.Key)),
                }),
                LastCheck = await db.Set<AssistantCheck>().AsNoTracking().OrderByDescending(c => c.At).Select(c => new { c.At, c.ByName, c.Model, c.Results }).FirstOrDefaultAsync(ct),
            };
        });

        assistant.MapPut("/agents/{key}", async (string key, AgentBody body, HrmsDbContext db, ICurrentUser user, CancellationToken ct) =>
        {
            user.RequireRole(Roles.HrAdmin);
            if (!Agents.All.Any(a => a.Key == key))
                throw new NotFoundException("Agent");
            var setting = await db.Set<AgentSetting>().SingleOrDefaultAsync(s => s.AgentKey == key, ct);
            if (setting is null)
                db.Add(setting = new AgentSetting(key));
            setting.Set(body.IsEnabled, body.ExtraInstructions);
            await db.SaveChangesAsync(ct);
            return new { setting.AgentKey, setting.Revision };
        });

        assistant.MapPost("/checks", async (AssistantChecks checks, CancellationToken ct) =>
        {
            var check = await checks.RunAsync(ct);
            return new { check.At, check.Model, check.Results };
        });
    }
}
