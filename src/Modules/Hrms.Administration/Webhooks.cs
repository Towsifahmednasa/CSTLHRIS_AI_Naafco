using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Hrms.Contracts;
using Hrms.Platform;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace Hrms.Administration;

public sealed record WebhookBody(string Name, string Address, List<string> Events, bool IsActive = true);

/// <summary>An address of another program that wants to hear when something happens.</summary>
public sealed class Webhook : TenantEntity
{
    private Webhook() { }

    public Webhook(WebhookBody data) => Set(data);

    public string Name { get; private set; } = "";
    public string Address { get; private set; } = "";
    [AuditedList]
    public List<string> Events { get; private set; } = [];
    public bool IsActive { get; private set; } = true;

    /// <summary>The key of the signature, locked.</summary>
    [Sensitive]
    public string Key { get; internal set; } = "";

    public void Set(WebhookBody data)
    {
        if (data.Events is not { Count: > 0 } || data.Events.Any(e => !EventKinds.All.Contains(e)))
            throw new DomainException("webhook.events", "Choose at least one event.");
        (Name, Address, Events, IsActive) = (Words.Text(data.Name, 100), Outside.Address(data.Address), data.Events.Distinct().Order(StringComparer.Ordinal).ToList(), data.IsActive);
    }
}

public enum DeliveryState { Waiting, Delivered, Failed }

/// <summary>One message to one address: what was sent, and what came of it.</summary>
public sealed class WebhookDelivery(Guid webhookId, Guid eventId, string kind, string body, DateTimeOffset at) : TenantEntity, INotAudited
{
    /// <summary>With the pauses below, a program may be away for almost two days.</summary>
    public const int MostTries = 8;
    private static readonly double[] Pauses = [1, 5, 30, 120, 360, 720, 1440];

    public Guid WebhookId { get; private set; } = webhookId;
    /// <summary>The same at every try, so that the other side can tell a repetition.</summary>
    public Guid EventId { get; private set; } = eventId;
    public string Kind { get; private set; } = kind;
    public string Body { get; private set; } = body;
    public DateTimeOffset At { get; private set; } = at;
    /// <summary>Not before. Empty: nothing more is tried.</summary>
    public DateTimeOffset? NextAt { get; private set; } = at;
    public int Tries { get; private set; }
    public int? Status { get; private set; }
    public string? Problem { get; private set; }
    public DateTimeOffset? DeliveredAt { get; private set; }

    public DeliveryState State => DeliveredAt is not null ? DeliveryState.Delivered : NextAt is null ? DeliveryState.Failed : DeliveryState.Waiting;

    internal void Answered(int? status, string? problem, DateTimeOffset now)
    {
        (Tries, Status, Problem) = (Tries + 1, status, problem is null ? null : Words.Cut(problem, 200));
        if (status is >= 200 and < 300)
            (DeliveredAt, NextAt) = (now, null);
        else
            NextAt = Tries >= MostTries ? null : now.AddMinutes(Pauses[Tries - 1]);
    }

    /// <summary>The other side says that it is ready again.</summary>
    internal void Again(DateTimeOffset now)
    {
        if (State != DeliveryState.Failed)
            throw new ConflictException("Only a message that failed can be sent again.");
        (Tries, NextAt) = (0, now);
    }
}

internal sealed class Webhooks(HrmsDbContext db, ICurrentUser user, TimeProvider clock, SecretBox box, IHttpClientFactory clients, IAccountDirectory accounts, INotifications notifications, ILogger<Webhooks> logger) : IPromptWork
{
    public const string Test = "test";
    private const int KeepDays = 30;
    private const string Purpose = "webhook";

    /// <summary>In the form that the libraries for standardwebhooks.com read.</summary>
    public string NewKey(Webhook hook)
    {
        var key = "whsec_" + Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));
        hook.Key = box.Seal(key, Purpose);
        return key;
    }

    public static string Write(string kind, DateTimeOffset at, string company, Guid id, object facts) =>
        JsonSerializer.Serialize(new { type = kind, timestamp = at, data = new { company, id, facts } }, JsonSerializerOptions.Web);

    public static string Sign(string key, Guid eventId, long seconds, string body) =>
        "v1," + Convert.ToBase64String(HMACSHA256.HashData(Convert.FromBase64String(key["whsec_".Length..]), Encoding.UTF8.GetBytes($"{eventId}.{seconds}.{body}")));

    public async Task RunAsync(CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        await db.Set<WebhookDelivery>().Where(d => d.At < now.AddDays(-KeepDays)).ExecuteDeleteAsync(ct);
        var due = await (from d in db.Set<WebhookDelivery>() join h in db.Set<Webhook>() on d.WebhookId equals h.Id where d.NextAt <= now && h.IsActive orderby d.NextAt select new { Delivery = d, Hook = h }).Take(200).ToListAsync(ct);
        // Addresses beside each other, so that a slow one holds up only itself. When one is away, its other messages wait for the next round and lose no try.
        await Parallel.ForEachAsync(due.GroupBy(d => d.Hook.Id), new ParallelOptions { MaxDegreeOfParallelism = 8, CancellationToken = ct }, async (group, token) =>
        {
            var isAway = false;
            foreach (var d in group)
            {
                if (isAway)
                    break;
                var (status, problem) = await SendAsync(d.Hook, d.Delivery, token);
                d.Delivery.Answered(status, problem, clock.GetUtcNow());
                isAway = status is null or >= 500;
            }
        });
        foreach (var hook in due.Where(d => d.Delivery.State == DeliveryState.Failed).Select(d => d.Hook).DistinctBy(h => h.Id))
            await notifications.SendUnlessUnreadAsync(new("WebhookFailed", "", hook.Name, "/integration?tab=webhooks"), (await accounts.FindAsync([], [Roles.Administrator], ct)).Select(a => a.UserId).ToList(), ct);
        await db.SaveChangesAsync(CancellationToken.None);
    }

    private async Task<(int? Status, string? Problem)> SendAsync(Webhook hook, WebhookDelivery delivery, CancellationToken ct)
    {
        if (box.Open(hook.Key, Purpose) is not { } key)
            return (null, "The key of this webhook cannot be read. Make a new one.");
        var seconds = clock.GetUtcNow().ToUnixTimeSeconds();
        using var request = new HttpRequestMessage(HttpMethod.Post, hook.Address) { Content = new StringContent(delivery.Body, Encoding.UTF8, "application/json") };
        request.Headers.Add("webhook-id", delivery.EventId.ToString());
        request.Headers.Add("webhook-timestamp", seconds.ToString(System.Globalization.CultureInfo.InvariantCulture));
        request.Headers.Add("webhook-signature", Sign(key, delivery.EventId, seconds, delivery.Body));
        try
        {
            using var client = clients.CreateClient(Outside.Client);
            using var answer = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct);
            return ((int)answer.StatusCode, answer.IsSuccessStatusCode ? null : $"The other side answered {(int)answer.StatusCode}.");
        }
        catch (Exception e) when (!ct.IsCancellationRequested && (e is HttpRequestException or TaskCanceledException))
        {
            logger.LogWarning(e, "Webhook {Id} of customer {Tenant} could not be reached.", hook.Id, user.TenantId);
            // The details of the network belong into the log, not on the screen of a customer.
            return (null, e is TaskCanceledException ? "There was no answer in 20 seconds." : "The address could not be reached.");
        }
    }
}

/// <summary>Apart from <see cref="Webhooks"/>, because the modules that raise events are themselves needed for sending news.</summary>
internal sealed class Events(HrmsDbContext db, ICurrentUser user, TimeProvider clock) : IEvents
{
    private List<Webhook>? _hooks;

    public async Task RaiseAsync(string kind, Guid id, object facts, CancellationToken ct)
    {
        _hooks ??= await db.Set<Webhook>().AsNoTracking().Where(h => h.IsActive).ToListAsync(ct);
        var (now, eventId) = (clock.GetUtcNow(), Guid.NewGuid());
        foreach (var hook in _hooks.Where(h => h.Events.Contains(kind)))
            db.Add(new WebhookDelivery(hook.Id, eventId, kind, Webhooks.Write(kind, now, user.TenantId, id, facts), now));
    }
}

internal static class IntegrationEndpoints
{
    public static void MapIntegration(this IEndpointRouteBuilder api)
    {
        var hooks = api.MapGroup("/integration").WithTags("Integration");

        hooks.MapGet("/webhooks", async (HrmsDbContext db, ICurrentUser user, CancellationToken ct) =>
        {
            user.RequireRole(Roles.Administrator);
            var failed = await db.Set<WebhookDelivery>().Where(d => d.DeliveredAt == null && d.NextAt == null).GroupBy(d => d.WebhookId).Select(g => new { g.Key, Count = g.Count() }).ToDictionaryAsync(g => g.Key, g => g.Count, ct);
            var last = await db.Set<WebhookDelivery>().Where(d => d.DeliveredAt != null).GroupBy(d => d.WebhookId).Select(g => new { g.Key, At = g.Max(d => d.DeliveredAt) }).ToDictionaryAsync(g => g.Key, g => g.At, ct);
            return new
            {
                Kinds = EventKinds.All,
                Items = (await db.Set<Webhook>().AsNoTracking().OrderBy(h => h.Name).ToListAsync(ct)).Select(h => new
                {
                    h.Id, h.Name, h.Address, h.Events, h.IsActive, Failed = failed.GetValueOrDefault(h.Id), LastDeliveredAt = last.GetValueOrDefault(h.Id),
                }),
            };
        });

        hooks.MapPost("/webhooks", async (WebhookBody body, Webhooks service, HrmsDbContext db, ICurrentUser user, CancellationToken ct) =>
        {
            user.RequireRole(Roles.Administrator);
            if (await db.Set<Webhook>().CountAsync(ct) >= 20)
                throw new DomainException("webhook.many", "A company may have 20 webhooks.");
            var hook = new Webhook(body);
            var key = service.NewKey(hook);
            db.Add(hook);
            await db.SaveChangesAsync(ct);
            return Results.Json(new { hook.Id, Key = key }, statusCode: StatusCodes.Status201Created);
        });

        hooks.MapPut("/webhooks/{id:guid}", async (Guid id, WebhookBody body, HrmsDbContext db, ICurrentUser user, CancellationToken ct) =>
        {
            user.RequireRole(Roles.Administrator);
            (await LoadAsync(id, db, ct)).Set(body);
            await db.SaveChangesAsync(ct);
            return new { Id = id };
        });

        hooks.MapDelete("/webhooks/{id:guid}", async (Guid id, HrmsDbContext db, ICurrentUser user, CancellationToken ct) =>
        {
            user.RequireRole(Roles.Administrator);
            var hook = await LoadAsync(id, db, ct);
            db.RemoveRange(await db.Set<WebhookDelivery>().Where(d => d.WebhookId == id).ToListAsync(ct));
            db.Remove(hook);
            await db.SaveChangesAsync(ct);
            return new { Id = id };
        });

        hooks.MapPost("/webhooks/{id:guid}/key", async (Guid id, Webhooks service, HrmsDbContext db, ICurrentUser user, CancellationToken ct) =>
        {
            user.RequireRole(Roles.Administrator);
            var key = service.NewKey(await LoadAsync(id, db, ct));
            await db.SaveChangesAsync(ct);
            return new { Key = key };
        });

        hooks.MapPost("/webhooks/{id:guid}/test", async (Guid id, HrmsDbContext db, ICurrentUser user, TimeProvider clock, CancellationToken ct) =>
        {
            user.RequireRole(Roles.Administrator);
            var hook = await LoadAsync(id, db, ct);
            var now = clock.GetUtcNow();
            db.Add(new WebhookDelivery(id, Guid.NewGuid(), Webhooks.Test, Webhooks.Write(Webhooks.Test, now, user.TenantId, hook.Id, new { }), now));
            await db.SaveChangesAsync(ct);
            return new { Id = id };
        });

        hooks.MapGet("/webhooks/{id:guid}/deliveries", async (Guid id, HrmsDbContext db, ICurrentUser user, CancellationToken ct, int page = 1) =>
        {
            user.RequireRole(Roles.Administrator);
            var all = db.Set<WebhookDelivery>().AsNoTracking().Where(d => d.WebhookId == id);
            return new
            {
                Total = await all.CountAsync(ct),
                Items = (await all.OrderByDescending(d => d.At).ThenBy(d => d.Id).Skip((Math.Max(page, 1) - 1) * 20).Take(20).ToListAsync(ct)).Select(d => new { d.Id, d.Kind, d.Body, d.At, d.State, d.Tries, d.Status, d.Problem, d.NextAt, d.DeliveredAt }),
            };
        });

        hooks.MapPost("/deliveries/{id:guid}/again", async (Guid id, HrmsDbContext db, ICurrentUser user, TimeProvider clock, CancellationToken ct) =>
        {
            user.RequireRole(Roles.Administrator);
            (await db.Set<WebhookDelivery>().SingleOrDefaultAsync(d => d.Id == id, ct) ?? throw new NotFoundException("Message")).Again(clock.GetUtcNow());
            await db.SaveChangesAsync(ct);
            return new { Id = id };
        });
    }

    private static async Task<Webhook> LoadAsync(Guid id, HrmsDbContext db, CancellationToken ct) => await db.Set<Webhook>().SingleOrDefaultAsync(h => h.Id == id, ct) ?? throw new NotFoundException("Webhook");
}
