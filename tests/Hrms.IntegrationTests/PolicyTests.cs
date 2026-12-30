using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json.Nodes;
using Hrms.Platform;
using Microsoft.Extensions.AI;

namespace Hrms.IntegrationTests;

/// <summary>Texts about a like thing get like numbers, even when they share no word: here only "leave", "holiday" and "ছুটি".</summary>
public sealed class FakeMeaning : IEmbeddingGenerator<string, Embedding<float>>
{
    public Task<GeneratedEmbeddings<Embedding<float>>> GenerateAsync(IEnumerable<string> values, EmbeddingGenerationOptions? options = null, CancellationToken ct = default) =>
        Task.FromResult(new GeneratedEmbeddings<Embedding<float>>(values.Select(v => new Embedding<float>(
            new[] { "leave", "holiday", "ছুটি" }.Any(w => v.Contains(w, StringComparison.OrdinalIgnoreCase)) ? new float[] { 1, 0 } : [0, 1]))));

    public object? GetService(Type type, object? key = null) => null;
    public void Dispose() { }
}

/// <summary>Runs only where a real Qdrant is named; see <see cref="Api"/>.</summary>
public sealed class QdrantFactAttribute : FactAttribute
{
    public QdrantFactAttribute() => Skip = Api.Qdrant is null ? "HRMS_TEST_QDRANT is not set." : null;
}

public class PolicyTests(Api api) : IClassFixture<Api>
{
    private const string Leave = "Annual leave\nEvery permanent employee gets 18 days of annual leave for each calendar year of service.\nUnused days move to the next year.";

    private static async Task<(Guid Policy, Guid Version)> Publish(Caller hr, string text, string audience = "Everyone", string from = "2026-01-01", bool publish = true, Guid? policy = null)
    {
        var id = policy ?? await hr.Create("/policies", new { code = Guid.NewGuid().ToString("N")[..8], title = "Leave policy", titleBn = "ছুটির নীতিমালা", audience, needsConfirmation = true });
        var (status, body) = await Upload(hr, id, Encoding.UTF8.GetBytes(text), "policy.txt", from);
        Assert.True(status == 201, $"{status} {body}");
        var version = (Guid)body!["id"]!;
        if (publish)
            Assert.Equal(200, (await hr.Post($"/policy-versions/{version}/publish", new { })).Status);
        return (id, version);
    }

    private static Task<(int Status, JsonNode? Body)> Upload(Caller hr, Guid policy, byte[] content, string name, string from = "2026-01-01")
    {
        var form = new MultipartFormDataContent { { new StringContent(from), "effectiveFrom" } };
        form.Add(new ByteArrayContent(content) { Headers = { ContentType = new MediaTypeHeaderValue("application/octet-stream") } }, "file", name);
        return hr.SendContent(HttpMethod.Post, $"/policies/{policy}/versions", form);
    }

    private async Task<JsonNode> Ask(Caller who, string search, string answer)
    {
        api.Model.Answer = (messages, _) => messages.Last().Contents.OfType<FunctionResultContent>().Any()
            ? new TextContent(answer) : new FunctionCallContent("1", "search_policies", new Dictionary<string, object?> { ["query"] = search });
        var (status, body) = await who.Post("/assistant/questions", new { question = "?" });
        Assert.True(status == 200, $"{status} {body}");
        return body!;
    }

    private string Shown => string.Join('\n', api.Model.Seen.SelectMany(m => m.Contents).OfType<FunctionResultContent>().Select(r => r.Result?.ToString()));

    [Fact]
    public async Task An_answer_names_the_version_and_page_it_came_from()
    {
        var c = await Company.Create(api, "gamma");
        var (_, version) = await Publish(c.Hr, Leave);
        var body = await Ask(c.Boss, "annual leave", "You get 18 days [১]. Something else [9].");
        Assert.Contains("18 days", Shown);
        var source = Assert.Single(body["sources"]!.AsArray())!;
        Assert.Equal(version, (Guid)source["documentId"]!);
        Assert.Contains("18 days", (await c.Boss.Get($"/policy-versions/{version}/text")).ToString());
    }

    [Fact]
    public async Task Meaning_finds_what_words_do_not()
    {
        var c = await Company.Create(api, "beta");
        await Publish(c.Hr, Leave);
        await Ask(c.Boss, "ছুটি", "ok");
        Assert.DoesNotContain("18 days", Shown); // not prepared yet, and no word in common
        Assert.True((int)(await c.Hr.Post("/policies/prepare-search", new { })).Body!["prepared"]! > 0);
        await Ask(c.Boss, "ছুটি", "ok");
        Assert.Contains("18 days", Shown);
        Assert.Equal(0, (int)(await c.Hr.Get("/policies/search-state"))["unprepared"]!);
    }

    [QdrantFact]
    public async Task The_vector_database_holds_no_words_keeps_customers_apart_and_is_made_again_when_lost()
    {
        using var qdrant = Api.AskQdrant();
        async Task<List<JsonNode>> Points(string tenant)
        {
            var answer = await qdrant.PostAsJsonAsync($"collections/{api.Collection}/points/scroll",
                new { filter = new { must = new[] { new { key = "tenant", match = new { value = tenant } } } }, limit = 1000, with_payload = true });
            return answer.IsSuccessStatusCode ? [.. (await answer.Content.ReadFromJsonAsync<JsonNode>())!["result"]!["points"]!.AsArray().Select(p => p!)] : [];
        }

        var (alpha, delta) = (await Company.Create(api, "alpha"), await Company.Create(api, "delta"));
        await Publish(alpha.Hr, "Alpha keeps this: eleven days of leave for the numbat team in every year.");
        var (_, secret) = await Publish(alpha.Hr, "Alpha secret: ninety days of leave for the numbat team in every year.", audience: "Hr");
        var (_, theirs) = await Publish(delta.Hr, "Delta keeps this: twelve days of leave for the numbat team in every year.");
        foreach (var hr in new[] { alpha.Hr, delta.Hr })
            Assert.Equal(200, (await hr.Post("/policies/prepare-search", new { })).Status);

        var points = await Points("alpha");
        Assert.Contains(points, p => (Guid)p["payload"]!["version"]! == secret);
        Assert.DoesNotContain(points, p => (Guid)p["payload"]!["version"]! == theirs);
        Assert.Contains(await Points("delta"), p => (Guid)p["payload"]!["version"]! == theirs);
        Assert.DoesNotContain("numbat", string.Join('\n', points.Select(p => p.ToJsonString())));

        async Task Finds()
        {
            await Ask(alpha.Boss, "ছুটি", "ok");
            Assert.Contains("Alpha keeps this", Shown);
            Assert.DoesNotContain("Alpha secret", Shown);
            Assert.DoesNotContain("Delta keeps this", Shown);
        }
        await Finds();

        // Lost: the search goes on without it, and the next round of background work makes it again.
        (await qdrant.DeleteAsync($"collections/{api.Collection}")).EnsureSuccessStatusCode();
        await Finds();
        Assert.Empty(await Points("alpha"));
        await api.RunDueWork();
        Assert.Equal(points.Count, (await Points("alpha")).Count);
        await Finds();

        // A passage that SQL Server does not know goes away.
        var stranger = Guid.NewGuid();
        (await qdrant.PutAsJsonAsync($"collections/{api.Collection}/points?wait=true",
            new { points = new[] { new { id = stranger, vector = new[] { 1f, 0f }, payload = new { tenant = "alpha", version = Guid.NewGuid() } } } })).EnsureSuccessStatusCode();
        await api.RunDueWork();
        Assert.DoesNotContain(await Points("alpha"), p => (Guid)p["id"]! == stranger);
        Assert.NotEmpty(await Points("delta"));
    }

    [Fact]
    public async Task Nobody_is_shown_a_draft_a_future_version_or_a_policy_for_others()
    {
        var c = await Company.Create(api);
        var (_, draft) = await Publish(c.Hr, "Draft words: quokka allowance is paid every month to all.", publish: false);
        var (_, future) = await Publish(c.Hr, "Future words: quokka allowance is paid every month to all.", from: "2027-06-01");
        var (_, managers) = await Publish(c.Hr, "Manager words: quokka allowance is paid every month to all.", audience: "Managers");
        var (_, hrOnly) = await Publish(c.Hr, "Secret words: quokka allowance is paid every month to all.", audience: "Hr");

        await Ask(c.Boss, "quokka allowance", "ok");
        Assert.Contains("Manager words", Shown);
        foreach (var hidden in new[] { "Draft words", "Future words", "Secret words" })
            Assert.DoesNotContain(hidden, Shown);

        var officer = api.As(c.Tenant, "o" + c.Officer, c.Officer);
        await Ask(officer, "quokka allowance", "ok");
        Assert.DoesNotContain("words", Shown);
        foreach (var hidden in new[] { draft, future, managers, hrOnly })
        {
            Assert.Equal(404, (await officer.Send(HttpMethod.Get, $"/policy-versions/{hidden}/text")).Status);
            Assert.Equal(404, (await officer.Send(HttpMethod.Get, $"/policy-versions/{hidden}/file")).Status);
        }
        Assert.Equal(404, (await api.As("beta", "hr1", null, Roles.HrAdmin).Send(HttpMethod.Get, $"/policy-versions/{managers}/text")).Status);
    }

    [Fact]
    public async Task A_new_version_replaces_the_old_one_and_asks_to_be_confirmed_again()
    {
        var c = await Company.Create(api);
        var (policy, first) = await Publish(c.Hr, "The wombat bonus is one hundred taka for every employee of the company.");
        Assert.Equal(200, (await c.Boss.Post($"/policy-versions/{first}/confirm", new { })).Status);
        async Task<JsonNode> Mine() => (await c.Boss.Get("/policies")).AsArray().Single(p => (Guid)p!["id"]! == policy)!;
        Assert.True((bool)(await Mine())["isConfirmed"]!);

        await Publish(c.Hr, "The wombat bonus is two hundred taka for every employee of the company.", policy: policy);
        Assert.False((bool)(await Mine())["isConfirmed"]!);
        await Ask(c.Boss, "wombat bonus", "ok");
        Assert.Contains("two hundred", Shown);
        Assert.DoesNotContain("one hundred", Shown);
        Assert.Equal(409, (await c.Hr.Post($"/policy-versions/{first}/publish", new { })).Status);
        Assert.Equal(1, (int)(await c.Hr.Get($"/policies/{policy}"))["versions"]![1]!["confirmed"]!);
    }

    [Fact]
    public async Task A_file_must_be_what_it_says_and_hold_text()
    {
        var c = await Company.Create(api);
        var (policy, _) = await Publish(c.Hr, Leave);
        Assert.Equal("policy.file", (string)(await Upload(c.Hr, policy, "MZ not a pdf"u8.ToArray(), "a.pdf")).Body!["code"]!);
        Assert.Equal("policy.no_text", (string)(await Upload(c.Hr, policy, "Too short"u8.ToArray(), "a.txt")).Body!["code"]!);
        Assert.Equal(403, (await Upload(c.Boss, policy, Encoding.UTF8.GetBytes(Leave), "a.txt")).Status);
    }

    [Fact]
    public async Task Names_come_in_the_language_of_the_reader()
    {
        var hr = api.As("alpha", "hr1", null, Roles.HrAdmin);
        var id = await hr.Create("/organization/departments", new { code = Guid.NewGuid().ToString("N")[..8], name = "Finance", nameBn = "হিসাব" });
        string Name(JsonNode list) => (string)list.AsArray().Single(d => (Guid)d!["id"]! == id)!["name"]!;
        Assert.Equal("Finance", Name(await hr.Get("/organization/departments")));
        Assert.Equal("হিসাব", Name(await api.As("alpha", "hr1", null, Roles.HrAdmin).In("bn").Get("/organization/departments")));
    }
}
