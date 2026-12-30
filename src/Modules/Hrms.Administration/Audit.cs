using System.Text.Json;
using System.Text.RegularExpressions;
using Hrms.Contracts;
using Hrms.Platform;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;

namespace Hrms.Administration;

public sealed record AuditSearch(string? UserId, string? Entity, Guid? EntityId, string? Action, DateOnly? From, DateOnly? To);
public sealed record AuditChange(string Field, string? Old, string? New);

/// <param name="Closed">The values are there, but not for this reader.</param>
public sealed record AuditRow(long Id, DateTimeOffset At, string UserId, string? Name, string Entity, Guid EntityId, string Action, bool Closed, IReadOnlyList<AuditChange> Changes);

/// <summary>
/// Who changed what. The administrator sees that something changed, and values only of what an administrator keeps. The auditor sees
/// values too, except of confidential records, which need the role of those who work with them as well.
/// </summary>
public sealed partial class AuditReader(HrmsDbContext db, ICurrentUser user, BusinessCalendar calendar, IAccountDirectory accounts)
{
    private static readonly HashSet<string> Technical = ["Account", "CustomRole", "ApiClient", "SecuritySettings", "CompanyProfile", "Webhook", "CustomField", "WorkflowDefinition"];

    public IReadOnlyList<string> Kinds()
    {
        Require();
        return db.Model.GetEntityTypes().Select(t => t.ClrType).Where(t => t.IsAssignableTo(typeof(TenantEntity)) && !t.IsAssignableTo(typeof(INotAudited))).Select(t => t.Name).Order(StringComparer.Ordinal).ToList();
    }

    public async Task<(int Total, IReadOnlyList<AuditRow> Items)> FindAsync(AuditSearch search, int skip, int take, CancellationToken ct)
    {
        Require();
        var (from, to) = (search.From is { } f ? calendar.Moment(f.ToDateTime(default)) : (DateTimeOffset?)null, search.To is { } t ? calendar.Moment(t.AddDays(1).ToDateTime(default)) : (DateTimeOffset?)null);
        var (userId, entity, action) = (search.UserId?.Trim().ToLowerInvariant(), search.Entity?.Trim(), search.Action?.Trim());
        var query = db.AuditLogs.AsNoTracking().Where(l => (string.IsNullOrEmpty(userId) || l.UserId == userId) && (string.IsNullOrEmpty(entity) || l.Entity == entity)
            && (search.EntityId == null || l.EntityId == search.EntityId) && (string.IsNullOrEmpty(action) || l.Action == action) && (from == null || l.At >= from) && (to == null || l.At < to));
        var rows = await query.OrderByDescending(l => l.At).ThenByDescending(l => l.Id).Skip(skip).Take(take).ToListAsync(ct);
        var names = (await accounts.ByUserIdsAsync(rows.Select(r => r.UserId).Distinct().ToList(), ct)).ToDictionary(a => a.UserId, a => a.Name, StringComparer.OrdinalIgnoreCase);
        return (await query.CountAsync(ct), rows.Select(r =>
        {
            var opens = MayRead(r.Entity);
            return new AuditRow(r.Id, r.At, r.UserId, names.GetValueOrDefault(r.UserId), r.Entity, r.EntityId, r.Action, !opens, Read(r.Changes, opens));
        }).ToList());
    }

    private void Require() => user.RequireRole(Roles.Administrator, Roles.Auditor);

    private bool MayRead(string entity)
    {
        if (Technical.Contains(entity))
            return true;
        if (!user.IsInRole(Roles.Auditor))
            return false;
        // A kind that no longer exists may have been confidential.
        return db.Model.GetEntityTypes().FirstOrDefault(t => t.ClrType.Name == entity) is { } type
            && (Attribute.GetCustomAttribute(type.ClrType, typeof(ConfidentialAttribute)) is not ConfidentialAttribute closed || closed.Roles.Any(user.IsInRole));
    }

    private static List<AuditChange> Read(string json, bool withValues)
    {
        using var changes = JsonDocument.Parse(json);
        return changes.RootElement.EnumerateObject().Select(p => withValues ? new AuditChange(p.Name, Text(p.Value, "old"), Text(p.Value, "new")) : new AuditChange(p.Name, null, null)).ToList();
    }

    private static string? Text(JsonElement change, string side) => change.TryGetProperty(side, out var value) && value.ValueKind == JsonValueKind.String ? ListName().Replace(value.GetString()!, "…") : null;

    /// <summary>A list inside a record is written with the name of its type, which tells a reader nothing.</summary>
    [GeneratedRegex(@"System\.Collections\.[\w.]+`\d\[[^\]]*\]")]
    private static partial Regex ListName();
}

internal static class AuditEndpoints
{
    private const int MostRows = 20_000;

    public static void MapAudit(this IEndpointRouteBuilder api)
    {
        var audit = api.MapGroup("/audit").WithTags("Audit");

        audit.MapGet("/kinds", (AuditReader reader) => reader.Kinds());

        audit.MapGet("/", async ([AsParameters] AuditSearch search, AuditReader reader, CancellationToken ct, int page = 1) =>
        {
            var (total, items) = await reader.FindAsync(search, (Math.Max(page, 1) - 1) * 50, 50, ct);
            return new { Total = total, Items = items };
        });

        audit.MapGet("/export.xlsx", async ([AsParameters] AuditSearch search, AuditReader reader, ICurrentUser user, BusinessCalendar calendar, IAccessLog log, CancellationToken ct) =>
        {
            var (total, items) = await reader.FindAsync(search, 0, MostRows, ct);
            if (total > MostRows)
                throw new DomainException("audit.many", "That is more than fits in one file. Choose fewer days.");
            // A file leaves the program, so the log says who took it.
            await log.NoteAsync("audit", Guid.Empty, $"{total} rows", null, ct);
            return Excel.File("Audit", ["At", "User", "Name", "Record", "Id", "Action", "Field", "Before", "After"], items.SelectMany(r => r.Changes.DefaultIfEmpty(new("", null, null)).Select(c => new object?[]
                { calendar.Local(r.At), r.UserId, r.Name, r.Entity, r.EntityId.ToString(), r.Action, c.Field, r.Closed ? "–" : c.Old, r.Closed ? "–" : c.New })));
        });
    }
}
