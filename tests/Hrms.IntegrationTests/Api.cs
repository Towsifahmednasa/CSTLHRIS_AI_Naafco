using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text.Json;
using System.Text.Json.Nodes;
using Hrms.Administration;
using Hrms.Migrator;
using Hrms.Contracts;
using Hrms.Platform;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace Hrms.IntegrationTests;

/// <summary>
/// The real API on a real SQL Server. "alpha" and "beta" share one database, "gamma" has its own.
/// Set HRMS_TEST_SQL to use another server; the databases are made up and dropped afterwards.
/// Set HRMS_TEST_QDRANT (and HRMS_TEST_QDRANT_KEY) to search policies with a real Qdrant. Without it they are searched in SQL Server.
/// </summary>
public sealed class Api : WebApplicationFactory<Program>, IAsyncLifetime
{
    private static readonly SymmetricSecurityKey Key = new(Guid.NewGuid().ToByteArray().Concat(Guid.NewGuid().ToByteArray()).ToArray());
    private readonly string _run = Guid.NewGuid().ToString("N")[..8];

    public static readonly string? Qdrant = Environment.GetEnvironmentVariable("HRMS_TEST_QDRANT");
    public string Collection => $"test_{_run}_fake-embedding";

    public const int QuestionsPerDay = 20;
    public FakeModel Model { get; } = new();
    public FakePostOffice Post { get; } = new();
    public FakeScanner Scanner { get; } = new();
    public FakeMailbox Mailbox { get; } = new();
    public FakeWorld World { get; } = new();
    /// <summary>Moves the clock of the server, for what happens on a later day.</summary>
    public TimeSpan Later { get; set; }
    public DateTimeOffset Now { get; } = new(2026, 12, 27, 6, 0, 0, TimeSpan.Zero);

    private Dictionary<string, string?> Settings => new[] { ("alpha", "shared"), ("beta", "shared"), ("delta", "shared"), ("gamma", "own") }
        .ToDictionary(t => $"Tenants:{t.Item1}:ConnectionString", t => (string?)new SqlConnectionStringBuilder(
            Environment.GetEnvironmentVariable("HRMS_TEST_SQL") ?? "Server=localhost;Trusted_Connection=True;TrustServerCertificate=True")
            { InitialCatalog = $"HrmsTest_{_run}_{t.Item2}" }.ConnectionString);

    public ServiceProvider ServicesOf(string tenant) =>
        Setup.Services(new ConfigurationBuilder().AddInMemoryCollection(Settings).Build(), tenant);

    public async Task InitializeAsync()
    {
        foreach (var tenant in new[] { "alpha", "beta", "delta", "gamma" })
            await Migrate(tenant);
    }

    public async Task Migrate(string tenant)
    {
        await using var services = ServicesOf(tenant);
        var db = services.CreateScope().ServiceProvider.GetRequiredService<HrmsDbContext>();
        await db.Database.MigrateAsync();
        await Defaults.AddMissingAsync(db);
    }

    async Task IAsyncLifetime.DisposeAsync()
    {
        foreach (var tenant in new[] { "alpha", "gamma" })
        {
            await using var services = ServicesOf(tenant);
            await services.CreateScope().ServiceProvider.GetRequiredService<HrmsDbContext>().Database.EnsureDeletedAsync();
        }
        if (Qdrant is not null)
        {
            using var qdrant = AskQdrant();
            await qdrant.DeleteAsync($"collections/{Collection}");
        }
        await base.DisposeAsync();
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        foreach (var (key, value) in Settings)
            builder.UseSetting(key, value);
        builder.UseSetting("Background:Minutes", "0");
        builder.UseSetting("Secrets:Key", Convert.ToBase64String(new byte[32]));
        // The sample customer of appsettings.json, which would otherwise be looked for on this machine.
        builder.ConfigureAppConfiguration((_, configuration) => configuration.AddInMemoryCollection(new Dictionary<string, string?> { ["Tenants:demo:ConnectionString"] = Settings["Tenants:gamma:ConnectionString"] }));
        // Only this customer has a mail server.
        builder.UseSetting("Tenants:beta:Email:Host", "mail.example.com");
        builder.UseSetting("Tenants:beta:Email:From", "hr@example.com");
        builder.UseSetting("Tenants:beta:Address", "https://hr.example.com/");
        builder.UseSetting("Assistant:Model", "fake");
        builder.UseSetting("Assistant:ApiKey", "fake");
        builder.UseSetting("Assistant:EmbeddingModel", "fake-embedding");
        builder.UseSetting("Qdrant:Url", Qdrant ?? "");
        builder.UseSetting("Qdrant:ApiKey", Environment.GetEnvironmentVariable("HRMS_TEST_QDRANT_KEY") ?? "");
        builder.UseSetting("Qdrant:Collection", $"test_{_run}");
        builder.UseSetting("Assistant:QuestionsPerDay", QuestionsPerDay.ToString());
        builder.ConfigureTestServices(services =>
        {
            services.AddSingleton<IPostOffice>(Post);
            services.AddSingleton<IVirusScanner>(Scanner);
            services.AddScoped<IMailbox>(p => new FakeMailbox.Of(Mailbox, p.GetRequiredService<ICurrentUser>()));
            services.AddHttpClient(Outside.Client).ConfigurePrimaryHttpMessageHandler(() => World);
            services.AddSingleton<IChatClient>(Model);
            services.AddSingleton<IEmbeddingGenerator<string, Embedding<float>>>(new FakeMeaning());
            services.AddSingleton<TimeProvider>(new FixedClock(this));
            services.PostConfigure<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme, options =>
            {
                options.TokenValidationParameters.IssuerSigningKey = Key;
                options.TokenValidationParameters.ValidateIssuer = false;
                options.TokenValidationParameters.ValidateAudience = false;
            });
        });
    }

    public static HttpClient AskQdrant()
    {
        var client = new HttpClient { BaseAddress = new Uri(Qdrant!.TrimEnd('/') + "/") };
        client.DefaultRequestHeaders.Add("api-key", Environment.GetEnvironmentVariable("HRMS_TEST_QDRANT_KEY") ?? "");
        return client;
    }

    public Task RunDueWork() => Services.GetRequiredService<Hrms.WebApi.BackgroundRunner>().RunOnceAsync(default);

    public Caller As(string? tenant, string user, Guid? employment = null, params string[] roles)
    {
        var claims = new List<Claim> { new("sub", user) };
        if (tenant is not null) claims.Add(new("tenant", tenant));
        if (employment is not null) claims.Add(new("employment", employment.Value.ToString()));
        claims.AddRange(roles.Select(r => new Claim("role", r)));
        var token = new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
        {
            Subject = new ClaimsIdentity(claims),
            SigningCredentials = new SigningCredentials(Key, SecurityAlgorithms.HmacSha256),
        });
        var client = CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return new Caller(client);
    }

    private sealed class FixedClock(Api api) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => api.Now + api.Later;
    }
}

/// <summary>Whoever the program calls by an address that a customer has typed in.</summary>
public sealed class FakeWorld : HttpMessageHandler
{
    public Func<HttpRequestMessage, string, HttpResponseMessage> Answer { get; set; } = (_, _) => new(System.Net.HttpStatusCode.OK);

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) =>
        Answer(request, request.Content is null ? "" : await request.Content.ReadAsStringAsync(ct));

    protected override void Dispose(bool disposing) { } // the factory changes its handlers now and then
}

/// <summary>Off, except in a test that switches it on. Finds "EICAR" in a file, and gives no answer to "TOO LONG".</summary>
/// <summary>Only "gamma" has a mailbox. An email stays until it was handed on.</summary>
public sealed class FakeMailbox
{
    public List<IncomingEmail> Waiting { get; } = [];
    public List<string> NotTaken { get; } = [];

    public sealed class Of(FakeMailbox box, ICurrentUser user) : IMailbox
    {
        public bool IsOn => user.TenantId == "gamma";

        public async Task ReadAsync(Func<IncomingEmail, Task<bool>> take, CancellationToken ct)
        {
            foreach (var email in box.Waiting.ToList())
            {
                if (!await take(email))
                    box.NotTaken.Add(email.Id);
                box.Waiting.Remove(email);
            }
        }
    }
}

public sealed class FakeScanner : IVirusScanner
{
    public bool IsOn { get; set; }

    public async Task<string?> FindAsync(Stream content, CancellationToken ct)
    {
        var text = await new StreamReader(content).ReadToEndAsync(ct);
        return text.Contains("TOO LONG") ? throw new IOException("size limit exceeded") : text.Contains("EICAR") ? "Eicar-Test" : null;
    }
}

public sealed class FakePostOffice : IPostOffice
{
    public List<(string To, string Subject, string Body)> Sent { get; } = [];
    public List<string> Calendars { get; } = [];
    public Exception? Problem { get; set; }

    public Task SendAsync(EmailOptions server, string to, string subject, string body, string? calendar, CancellationToken ct)
    {
        if (Problem is not null)
            throw Problem;
        Sent.Add((to, subject, body));
        if (calendar is not null)
            Calendars.Add(calendar);
        return Task.CompletedTask;
    }
}

public sealed class Caller(HttpClient client)
{
    public Task<(int Status, JsonNode? Body)> Send(HttpMethod method, string path, object? body = null, string? key = null) =>
        SendContent(method, path, body is null ? null : JsonContent.Create(body), key);

    public async Task<(int Status, JsonNode? Body)> SendContent(HttpMethod method, string path, HttpContent? content, string? key = null)
    {
        using var request = new HttpRequestMessage(method, "/api/v1" + path) { Content = content };
        if (key is not null) request.Headers.Add("Idempotency-Key", key);
        using var response = await client.SendAsync(request);
        var text = await response.Content.ReadAsStringAsync();
        return ((int)response.StatusCode, text.Length == 0 ? null : JsonNode.Parse(text));
    }

    public Caller In(string language)
    {
        client.DefaultRequestHeaders.AcceptLanguage.ParseAdd(language);
        return this;
    }

    public Task<(int Status, JsonNode? Body)> Post(string path, object body, string? key = null) => Send(HttpMethod.Post, path, body, key);

    public async Task<JsonNode> Get(string path)
    {
        var (status, body) = await Send(HttpMethod.Get, path);
        Assert.True(status == 200, $"GET {path}: {status} {body}");
        return body!;
    }

    public async Task Ok(HttpMethod method, string path, object? body = null)
    {
        var (status, answer) = await Send(method, path, body);
        Assert.True(status is 200 or 201 or 202 or 204, $"{method} {path}: {status} {answer}");
    }

    public async Task Refused(string code, string path, object? body, HttpMethod? method = null)
    {
        var (status, answer) = await Send(method ?? HttpMethod.Post, path, body);
        Assert.True((string?)answer?["code"] == code, $"{path}: {status} {answer}, not {code}");
    }

    public async Task<int> Status(string path)
    {
        using var response = await client.GetAsync("/api/v1" + path);
        return (int)response.StatusCode;
    }

    /// <summary>A workbook that opens.</summary>
    public async Task File(string path)
    {
        using var response = await client.GetAsync("/api/v1" + path);
        Assert.True(response.IsSuccessStatusCode, $"GET {path}: {(int)response.StatusCode}");
        Assert.StartsWith("PK", System.Text.Encoding.Latin1.GetString(await response.Content.ReadAsByteArrayAsync()));
    }

    public async Task<string> Text(string path)
    {
        using var response = await client.GetAsync("/api/v1" + path);
        Assert.True(response.IsSuccessStatusCode, $"GET {path}: {(int)response.StatusCode}");
        return await response.Content.ReadAsStringAsync();
    }

    public async Task<Guid> Create(string path, object body, string field = "id")
    {
        var (status, answer) = await Post(path, body);
        Assert.True(status is 201 or 202, $"POST {path}: {status} {answer}");
        return (Guid)answer![field]!;
    }

    public async Task<(int Status, JsonNode? Body)> Decide(Guid request, string decision, string? comment = null)
    {
        var hash = (string)(await Get($"/approvals/{request}"))["payloadHash"]!;
        return await Post($"/approvals/{request}/{decision}", new { payloadHash = hash, comment });
    }
}

/// <summary>One department with two managers and an officer. Every test makes its own, so tests do not share people.</summary>
public sealed record Company(Api Api, string Tenant, Guid Officer, Guid Manager, Guid OtherManager, Guid OfficerSeat, Guid TargetSeat, Guid SeniorSeat, Guid ManagerSeat)
{
    public Caller Hr => Api.As(Tenant, "hr1", null, Roles.HrAdmin);
    public Caller SecondHr => Api.As(Tenant, "hr2", null, Roles.HrAdmin);
    public Caller Boss => Api.As(Tenant, "boss" + Manager, Manager);
    /// <summary>Approves every step, each by somebody who may.</summary>
    public async Task Approve(Guid request)
    {
        var all = new[] { Boss, NewBoss, Api.As(Tenant, "hr2", null, Roles.HrAdmin), Api.As(Tenant, "head", null, Roles.HrHead), Api.As(Tenant, "top", null, Roles.Management) };
        for (var step = 0; step < 10; step++)
        {
            foreach (var approver in all)
            {
                var (status, body) = await approver.Send(HttpMethod.Get, $"/approvals/{request}");
                if (status != 200 || !(bool)body!["canDecide"]!)
                    continue;
                await approver.Ok(HttpMethod.Post, $"/approvals/{request}/approve", new { payloadHash = (string)body["payloadHash"]! });
            }
            if ((string)(await all[3].Get($"/approvals/{request}"))["status"]! == "Approved")
                return;
        }
        Assert.Fail("The request was never approved: " + await all[3].Get($"/approvals/{request}"));
    }

    public Caller NewBoss => Api.As(Tenant, "boss" + OtherManager, OtherManager);

    public object Transfer(string from = "2027-01-01") => new
    {
        employmentId = Officer, @event = "Transfer", newPositionId = TargetSeat, newManagerId = OtherManager, effectiveFrom = from, reasonCode = "REQUEST",
    };

    public static object Person(string name, Guid seat, Guid? manager) => new
    {
        employeeNo = "E-" + Guid.NewGuid().ToString("N")[..8], fullName = name, email = "secret@example.com",
        hireDate = "2024-02-01", positionId = seat, managerId = manager, reasonCode = "VACANT",
    };

    public static async Task<Company> Create(Api api, string tenant = "alpha")
    {
        var hr = api.As(tenant, "hr1", null, Roles.HrAdmin);
        string Code() => Guid.NewGuid().ToString("N")[..8];
        var department = await hr.Create("/organization/departments", new { code = Code(), name = "Sales" });
        var junior = await hr.Create("/organization/grades", new { code = Code(), name = "Officer", rank = 5 });
        var senior = await hr.Create("/organization/grades", new { code = Code(), name = "Manager", rank = 8 });
        Task<Guid> Seat(Guid grade, int seats) => hr.Create("/organization/positions",
            new { code = Code(), title = "Seat", departmentId = department, gradeId = grade, approvedHeadcount = seats });
        var managers = await Seat(senior, 2);
        var officers = await Seat(junior, 5);
        var manager = await hr.Create("/employees", Person("Manager", managers, null));
        var other = await hr.Create("/employees", Person("Other", managers, null));
        var officer = await hr.Create("/employees", Person("Officer", officers, manager));
        return new(api, tenant, officer, manager, other, officers, await Seat(junior, 1), await Seat(senior, 1), managers);
    }
}
