using System.Diagnostics;
using System.Reflection;
using System.Security.Cryptography;
using Hrms.Platform;
using Microsoft.EntityFrameworkCore;

namespace Hrms.WebApi;

/// <summary>How the program and the database of the caller's company are doing. For the administrator.</summary>
internal static class SystemStatus
{
    private sealed record DatabaseFacts(string Edition, string Version, decimal Megabytes);

    private static readonly int KnownUpdates = int.Parse(Assembly.GetExecutingAssembly().GetCustomAttributes<AssemblyMetadataAttribute>().Single(a => a.Key == "KnownUpdates").Value!, System.Globalization.CultureInfo.InvariantCulture);

    public static void MapSystem(this IEndpointRouteBuilder api) => api.MapGet("/system/status", async (HrmsDbContext db, ICurrentUser user, BackgroundRunner runner, CancellationToken ct) =>
    {
        user.RequireRole(Roles.Administrator);
        var watch = Stopwatch.StartNew();
        await db.Database.ExecuteSqlRawAsync("SELECT 1", ct);
        var answer = watch.ElapsedMilliseconds;
        var facts = await db.Database.SqlQueryRaw<DatabaseFacts>(
            "SELECT CAST(SERVERPROPERTY('Edition') AS nvarchar(200)) AS Edition, CAST(SERVERPROPERTY('ProductVersion') AS nvarchar(50)) AS Version, (SELECT CAST(SUM(CAST(size AS bigint)) * 8 / 1024.0 AS decimal(18,1)) FROM sys.database_files) AS Megabytes").SingleAsync(ct);
        var updates = (await db.Database.GetAppliedMigrationsAsync(ct)).Count();
        using var process = Process.GetCurrentProcess();
        return new
        {
            Program = new
            {
                Version = Assembly.GetExecutingAssembly().GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion.Split('+')[0],
                StartedAt = new DateTimeOffset(process.StartTime), MemoryMegabytes = process.WorkingSet64 / 1024 / 1024,
            },
            Database = new
            {
                Milliseconds = answer, facts.Edition, facts.Version, facts.Megabytes,
                Updates = updates, Missing = Math.Max(0, KnownUpdates - updates),
            },
            Work = runner.StatesOf(user.TenantId).OrderBy(w => w.Work).Select(w => new { w.Work, w.State.LastAt, w.State.LastGoodAt, w.State.Milliseconds, w.State.Problem }),
        };
    }).WithTags("System");

    /// <summary>
    /// The key that locks secrets in the database. A real installation sets "Secrets:Key" or "SignIn:Key". On the machine of a developer
    /// one is made and kept beside the program, because with a new key at each start nobody could use their authenticator app again.
    /// </summary>
    public static void UseSecretsKey(this WebApplicationBuilder builder)
    {
        if (!builder.Environment.IsDevelopment() || !string.IsNullOrEmpty(builder.Configuration["Secrets:Key"] ?? builder.Configuration["SignIn:Key"]))
            return;
        var file = Path.Combine(builder.Environment.ContentRootPath, "secrets-key.local.txt");
        if (!File.Exists(file))
            File.WriteAllText(file, Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)));
        builder.Configuration["Secrets:Key"] = File.ReadAllText(file).Trim();
    }
}
