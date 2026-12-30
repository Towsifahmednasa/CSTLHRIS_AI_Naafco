using Hrms.Contracts;
using Hrms.Platform;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace Hrms.Analytics;

internal static class BuilderEndpoints
{
    private const int OnScreen = 500;

    public static void MapBuilder(this RouteGroupBuilder analytics)
    {
        analytics.MapGet("/builder", async (ReportBuilder builder, CancellationToken ct) =>
        {
            builder.Require();
            var all = new List<object>();
            foreach (var data in Enum.GetValues<ReportData>().Where(builder.MaySee))
                all.Add(new { Data = data, Columns = await builder.AllowedAsync(data, ct) });
            return all;
        });
        // It changes nothing. It is a POST because the question is too long for an address.
        analytics.MapPost("/builder/run", (ReportSpec spec, ReportBuilder builder, CancellationToken ct) => builder.RunAsync(spec, OnScreen, ct)).WithMetadata(OnlyAsks.Mark);
        analytics.MapPost("/builder/export.xlsx", async (ReportSpec spec, ReportBuilder builder, HrmsDbContext db, IAccessLog log, CancellationToken ct) =>
        {
            var report = await builder.RunAsync(spec, 100_000, ct);
            await log.NoteAsync("analytics", Guid.Empty, $"{spec.Data}, {report.From:yyyy-MM} – {report.To:yyyy-MM}, {report.Total}", null, ct);
            await db.SaveChangesAsync(ct);
            return Excel.File("report", report.Columns.Select(c => c.Key).ToArray(), report.Rows);
        }).WithMetadata(OnlyAsks.Mark);
        analytics.MapGet("/saved", (ReportBuilder builder, CancellationToken ct) => builder.SavedAsync(ct));
        analytics.MapPost("/saved", async (SavedReportBody body, ReportBuilder builder, CancellationToken ct) => Results.Json(new { Id = await builder.SaveAsync(null, body, ct) }, statusCode: StatusCodes.Status201Created));
        analytics.MapPut("/saved/{id:guid}", async (Guid id, SavedReportBody body, ReportBuilder builder, CancellationToken ct) => new { Id = await builder.SaveAsync(id, body, ct) });
        analytics.MapDelete("/saved/{id:guid}", async (Guid id, ReportBuilder builder, CancellationToken ct) =>
        {
            await builder.RemoveAsync(id, ct);
            return Results.NoContent();
        });
    }
}
