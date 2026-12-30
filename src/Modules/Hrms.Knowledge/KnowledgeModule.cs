using Hrms.Contracts;
using Hrms.Platform;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Hrms.Knowledge;

public sealed class KnowledgeModel : IModuleModel
{
    public void Configure(ModelBuilder model)
    {
        model.Entity<Policy>(p =>
        {
            p.ToTable("Policy", "knowledge");
            p.HasIndex(x => new { x.TenantId, x.Code }).IsUnique();
            p.HasMany(x => x.Versions).WithOne().HasForeignKey(x => x.PolicyId).OnDelete(DeleteBehavior.Restrict);
        });
        model.Entity<PolicyVersion>(v =>
        {
            v.ToTable("PolicyVersion", "knowledge");
            v.HasIndex(x => new { x.TenantId, x.PolicyId, x.Number }).IsUnique();
            v.HasOne(x => x.File).WithOne().HasForeignKey<PolicyFile>(x => x.VersionId).OnDelete(DeleteBehavior.Restrict);
            v.HasMany(x => x.Texts).WithOne().HasForeignKey(x => x.VersionId).OnDelete(DeleteBehavior.Restrict);
        });
        model.Entity<PolicyFile>().ToTable("PolicyFile", "knowledge");
        model.Entity<Passage>(p =>
        {
            p.ToTable("Passage", "knowledge");
            p.Property(x => x.Text).HasMaxLength(-1);
            p.HasIndex(x => new { x.TenantId, x.VersionId, x.Order }).IsUnique();
        });
        model.Entity<Confirmation>(c =>
        {
            c.ToTable("Confirmation", "knowledge");
            c.HasIndex(x => new { x.TenantId, x.VersionId, x.EmploymentId }).IsUnique();
            c.HasOne<PolicyVersion>().WithMany().HasForeignKey(x => x.VersionId).OnDelete(DeleteBehavior.Restrict);
        });
    }
}

public sealed record PolicyBody(string Code, string Title, string? TitleBn, Audience Audience, bool NeedsConfirmation, bool IsRetired);

public static class KnowledgeModule
{
    public static IServiceCollection AddKnowledge(this IServiceCollection services)
    {
        services.AddHttpClient(VectorStore.Client, (provider, client) =>
        {
            var settings = provider.GetRequiredService<IConfiguration>();
            client.BaseAddress = new Uri(settings["Qdrant:Url"]!.TrimEnd('/') + "/");
            client.Timeout = TimeSpan.FromSeconds(10);
            if (settings["Qdrant:ApiKey"] is { Length: > 0 } key)
                client.DefaultRequestHeaders.Add("api-key", key);
        });
        return services
        .AddSingleton<IModuleModel, KnowledgeModel>()
        .AddScoped<PolicyService>()
        .AddSingleton<VectorStore>()
        .AddSingleton<IVectorDatabase>(p => p.GetRequiredService<VectorStore>())
        .AddScoped<PolicyIndex>()
        .AddScoped<IBackgroundWork>(p => p.GetRequiredService<PolicyIndex>())
        .AddScoped<IKnowledge, Knowledge>()
        .AddScoped<ISetupSteps, PolicyChecks>()
        .AddScoped<ISearch, PolicySearch>()
        .AddScoped<IPolicyConfirmations, PolicyConfirmations>()
        .AddScoped<IAssistantTools, PolicyTools>();
    }

    public static void MapKnowledge(this IEndpointRouteBuilder api)
    {
        var policies = api.MapGroup("/policies").WithTags("Policies");

        policies.MapGet("/", async (PolicyService service, HrmsDbContext db, ICurrentUser user, CancellationToken ct) =>
        {
            var list = await (await service.ReadableAsync(ct)).OrderBy(p => p.Code).ToListAsync(ct);
            var current = await service.CurrentAsync(list.Select(p => p.Id).ToList(), ct);
            var ids = current.Values.Select(v => v.Id).ToList();
            var confirmed = await db.Set<Confirmation>().Where(c => ids.Contains(c.VersionId) && c.EmploymentId == user.EmploymentId).Select(c => c.VersionId).ToListAsync(ct);
            return list.Select(p => new
            {
                p.Id, p.Code, Title = user.Language == "bn" ? p.TitleBn ?? p.Title : p.Title, p.Audience, p.NeedsConfirmation, p.IsRetired,
                Current = current.TryGetValue(p.Id, out var v) ? new { v.Id, v.Number, v.EffectiveFrom, v.FileName } : null,
                IsConfirmed = v is not null && confirmed.Contains(v.Id),
            });
        });

        policies.MapGet("/{id:guid}", async (Guid id, HrmsDbContext db, ICurrentUser user, CancellationToken ct) =>
        {
            user.RequireRole(Roles.HrAdmin, Roles.HrHead);
            var p = await db.Set<Policy>().AsNoTracking().Include(x => x.Versions).SingleOrDefaultAsync(x => x.Id == id, ct) ?? throw new NotFoundException("Policy");
            var ids = p.Versions.Select(v => v.Id).ToList();
            var confirmed = await db.Set<Confirmation>().Where(c => ids.Contains(c.VersionId)).GroupBy(c => c.VersionId)
                .Select(g => new { g.Key, Count = g.Count() }).ToDictionaryAsync(g => g.Key, g => g.Count, ct);
            return new
            {
                p.Id, p.Code, p.Title, p.TitleBn, p.Audience, p.NeedsConfirmation, p.IsRetired,
                Versions = p.Versions.OrderByDescending(v => v.Number).Select(v => new
                {
                    v.Id, v.Number, v.FileName, v.EffectiveFrom, v.PublishedAt, v.PublishedByName, Confirmed = confirmed.GetValueOrDefault(v.Id),
                }),
            };
        });

        policies.MapPost("/", async (PolicyBody body, HrmsDbContext db, ICurrentUser user, CancellationToken ct) =>
        {
            user.RequireRole(Roles.HrAdmin);
            var policy = new Policy(Text(body.Code));
            policy.Set(Text(body.Title), Optional(body.TitleBn), body.Audience, body.NeedsConfirmation, false);
            db.Add(policy);
            await db.SaveChangesAsync(ct);
            return Results.Created((string?)null, new { policy.Id });
        });

        policies.MapPut("/{id:guid}", async (Guid id, PolicyBody body, HrmsDbContext db, ICurrentUser user, CancellationToken ct) =>
        {
            user.RequireRole(Roles.HrAdmin);
            var policy = await db.Set<Policy>().SingleOrDefaultAsync(p => p.Id == id, ct) ?? throw new NotFoundException("Policy");
            policy.Set(Text(body.Title), Optional(body.TitleBn), body.Audience, body.NeedsConfirmation, body.IsRetired);
            await db.SaveChangesAsync(ct);
            return new { Id = id };
        });

        policies.MapPost("/{id:guid}/versions", async (
            Guid id, [FromForm] DateOnly effectiveFrom, IFormFile file, HrmsDbContext db, ICurrentUser user, CancellationToken ct) =>
        {
            user.RequireRole(Roles.HrAdmin);
            var policy = await db.Set<Policy>().Include(p => p.Versions).SingleOrDefaultAsync(p => p.Id == id, ct) ?? throw new NotFoundException("Policy");
            using var memory = new MemoryStream();
            if (file.Length <= PolicyVersion.MaxBytes)
                await file.CopyToAsync(memory, ct);
            var version = policy.AddVersion(file.FileName, memory.ToArray(), effectiveFrom);
            db.Add(version);
            await db.SaveChangesAsync(ct);
            return Results.Created((string?)null, new { version.Id });
        }).DisableAntiforgery(); // signed in by a header, which no other site can send

        var versions = api.MapGroup("/policy-versions").WithTags("Policies");

        // The words as the system read them. HR checks them before publishing: some old Bangla fonts turn into nonsense.
        versions.MapGet("/{id:guid}/text", async (Guid id, PolicyService service, HrmsDbContext db, ICurrentUser user, CancellationToken ct) =>
        {
            var version = await service.LoadVersion(id, ct);
            return new
            {
                version.Id, version.PolicyId, version.Number, version.FileName, version.EffectiveFrom, version.PublishedAt,
                Passages = await db.Set<Passage>().Where(p => p.VersionId == id).OrderBy(p => p.Order).Select(p => new { p.Page, p.Text }).ToListAsync(ct),
            };
        });

        versions.MapGet("/{id:guid}/file", async (Guid id, PolicyService service, HrmsDbContext db, HttpContext http, CancellationToken ct) =>
        {
            var version = await service.LoadVersion(id, ct);
            http.Response.Headers.XContentTypeOptions = "nosniff";
            return Results.File((await db.Set<PolicyFile>().AsNoTracking().SingleAsync(f => f.VersionId == id, ct)).Content, version.ContentType, version.FileName);
        });

        versions.MapPost("/{id:guid}/publish", async (Guid id, PolicyService service, CancellationToken ct) =>
        {
            await service.PublishAsync(id, ct);
            return new { Id = id };
        });

        versions.MapPost("/{id:guid}/confirm", async (Guid id, PolicyService service, CancellationToken ct) =>
        {
            await service.ConfirmAsync(id, ct);
            return new { Id = id };
        });

        policies.MapGet("/search-state", async (HrmsDbContext db, ITextEmbedding embedding, ICurrentUser user, CancellationToken ct) =>
        {
            user.RequireRole(Roles.HrAdmin, Roles.HrHead);
            return new { CanPrepare = embedding.Model is not null, Unprepared = await db.Set<Passage>().CountAsync(p => p.VectorModel != embedding.Model, ct) };
        });

        policies.MapPost("/prepare-search", async (PolicyService service, CancellationToken ct) => new { Prepared = await service.PrepareSearchAsync(ct) });
    }

    private static string Text(string? value) => Optional(value) ?? throw Invalid();
    private static string? Optional(string? value) => value?.Trim() is not { Length: > 0 } text ? null : text.Length <= 200 ? text : throw Invalid();
    private static DomainException Invalid() => new("text.invalid", "Enter a name and a code, up to 200 characters.");
}
