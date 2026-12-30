using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.RegularExpressions;
using Hrms.Contracts;
using Microsoft.Extensions.Configuration;

namespace Hrms.Knowledge;

/// <summary>One passage as the vector database keeps it: numbers and where they come from, never the words.</summary>
internal sealed record VectorPoint(Guid Id, float[] Vector, Guid PolicyId, Guid VersionId, int Version, DateOnly EffectiveFrom, int Page);

/// <summary>
/// Qdrant, by its REST interface. Off until "Qdrant:Url" is set. SQL Server stays the record: everything here can be made again from it.
/// Every call names the customer, because all customers share one collection.
/// </summary>
internal sealed partial class VectorStore(IHttpClientFactory clients, IConfiguration configuration) : IVectorDatabase
{
    public const string Client = "qdrant";

    private readonly string _prefix = configuration["Qdrant:Collection"] is { Length: > 0 } name ? name : "hrms_policies";

    public bool IsOn { get; } = !string.IsNullOrWhiteSpace(configuration["Qdrant:Url"]);

    public async Task<bool> AnswersAsync(CancellationToken ct)
    {
        try
        {
            using var answer = await clients.CreateClient(Client).GetAsync("collections", ct);
            return answer.IsSuccessStatusCode;
        }
        catch (Exception e) when (IsFailure(e, ct))
        {
            return false;
        }
    }

    /// <summary>What a call throws when the database is away or refuses, as against a caller who gave up.</summary>
    public static bool IsFailure(Exception e, CancellationToken ct) => e is HttpRequestException or JsonException || (e is OperationCanceledException && !ct.IsCancellationRequested);

    public async Task EnsureAsync(string model, int size, CancellationToken ct)
    {
        var http = clients.CreateClient(Client);
        using (var found = await http.GetAsync(Path(model), ct))
        {
            if (found.IsSuccessStatusCode)
                return;
            if (found.StatusCode != HttpStatusCode.NotFound)
                found.EnsureSuccessStatusCode();
        }
        using var made = await http.PutAsJsonAsync(Path(model), new { vectors = new { size, distance = "Cosine" } }, ct);
        // Two servers may start at once: the second finds it made.
        if (made.StatusCode != HttpStatusCode.Conflict)
            made.EnsureSuccessStatusCode();
        await SendAsync(HttpMethod.Put, model, "index?wait=true", new { field_name = "tenant", field_schema = new { type = "keyword", is_tenant = true } }, ct);
        await SendAsync(HttpMethod.Put, model, "index?wait=true", new { field_name = "version", field_schema = "keyword" }, ct);
    }

    public async Task<HashSet<Guid>> KnownAsync(string model, string tenant, IReadOnlyList<Guid> ids, CancellationToken ct)
    {
        var answer = await SendAsync(HttpMethod.Post, model, "points/scroll", new
        {
            filter = new { must = new object[] { Of(tenant), new { has_id = ids } } }, limit = ids.Count, with_payload = false, with_vector = false,
        }, ct);
        return answer.GetProperty("points").EnumerateArray().Select(p => p.GetProperty("id").GetGuid()).ToHashSet();
    }

    public Task SaveAsync(string model, string tenant, IEnumerable<VectorPoint> points, CancellationToken ct) =>
        SendAsync(HttpMethod.Put, model, "points?wait=true", new
        {
            points = points.Select(p => new
            {
                id = p.Id, vector = p.Vector,
                payload = new { tenant, policy = p.PolicyId, version = p.VersionId, number = p.Version, effectiveFrom = p.EffectiveFrom, page = p.Page },
            }),
        }, ct);

    /// <summary>Removes what this customer no longer has, for example after an older backup was put back.</summary>
    public Task KeepOnlyAsync(string model, string tenant, IReadOnlyList<Guid> ids, CancellationToken ct) =>
        SendAsync(HttpMethod.Post, model, "points/delete?wait=true", new { filter = new { must = new[] { Of(tenant) }, must_not = new[] { new { has_id = ids } } } }, ct);

    /// <summary>The closest passages, best first. The database looks only at this customer's versions named here, so what a person may not read is never compared.</summary>
    public async Task<IReadOnlyList<Guid>> FindAsync(string model, string tenant, IReadOnlyCollection<Guid> versions, float[] vector, CancellationToken ct)
    {
        var answer = await SendAsync(HttpMethod.Post, model, "points/query", new
        {
            query = vector, filter = new { must = new object[] { Of(tenant), new { key = "version", match = new { any = versions } } } },
            score_threshold = Passages.LeastMeaning, limit = Passages.Candidates, with_payload = false,
        }, ct);
        return answer.GetProperty("points").EnumerateArray().Select(p => p.GetProperty("id").GetGuid()).ToList();
    }

    private static object Of(string tenant) => new { key = "tenant", match = new { value = tenant } };

    // Numbers of different models cannot be compared, so each model has a collection of its own.
    private string Path(string model) => $"collections/{_prefix}_{Unsafe().Replace(model, "_")}";

    private async Task<JsonElement> SendAsync(HttpMethod method, string model, string what, object body, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(method, $"{Path(model)}/{what}") { Content = JsonContent.Create(body) };
        using var answer = await clients.CreateClient(Client).SendAsync(request, ct);
        answer.EnsureSuccessStatusCode();
        return (await answer.Content.ReadFromJsonAsync<JsonElement>(ct)).GetProperty("result");
    }

    [GeneratedRegex("[^A-Za-z0-9-]")]
    private static partial Regex Unsafe();
}
