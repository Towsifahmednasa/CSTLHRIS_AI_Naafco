using Hrms.Platform;
using Microsoft.Data.SqlClient;

namespace Hrms.WebApi;

/// <summary>For whoever watches the installation. It names no customer, because it answers without signing in.</summary>
internal static class Health
{
    public static void MapHealth(this IEndpointRouteBuilder app)
    {
        var health = app.MapGroup("/health").AllowAnonymous().WithTags("Health");
        health.MapGet("/", () => new { Status = "ok" });

        // The program runs. Restarting it would not help when only a database is away.
        health.MapGet("/live", () => new { Status = "ok" });

        // The program can work: every customer's database answers.
        health.MapGet("/ready", async (TenantCatalog tenants, ILogger<Program> logger, CancellationToken ct) =>
        {
            var answers = await Task.WhenAll(tenants.All.Select(t => AnswersAsync(t.Key, t.Value, logger, ct)));
            return Results.Json(new { Status = answers.All(a => a) ? "ok" : "unavailable", Databases = answers.Length, Answering = answers.Count(a => a) },
                statusCode: answers.All(a => a) ? StatusCodes.Status200OK : StatusCodes.Status503ServiceUnavailable);
        });
    }

    private static async Task<bool> AnswersAsync(string id, TenantOptions tenant, ILogger logger, CancellationToken ct)
    {
        try
        {
            await using var connection = new SqlConnection(new SqlConnectionStringBuilder(tenant.ConnectionString) { ConnectTimeout = 3, ConnectRetryCount = 0 }.ConnectionString);
            await connection.OpenAsync(ct);
            await using var command = new SqlCommand("SELECT 1", connection) { CommandTimeout = 3 };
            return await command.ExecuteScalarAsync(ct) is 1;
        }
        catch (Exception e) when (e is SqlException or InvalidOperationException or ArgumentException)
        {
            logger.LogError(e, "The database of customer {Tenant} does not answer.", id);
            return false;
        }
    }
}
