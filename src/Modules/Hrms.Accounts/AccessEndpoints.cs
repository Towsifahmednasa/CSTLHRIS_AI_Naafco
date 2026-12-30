using Hrms.Contracts;
using Hrms.Platform;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;

namespace Hrms.Accounts;

public sealed record ApiClientBody(string Name, Guid RoleId, DateOnly? ExpiresOn, bool IsActive = true);
public sealed record NewSecretBody(bool EndOldNow);
public sealed record SecurityBody(SecurityData Data, string? SsoSecret);

/// <summary>Own roles, other programs, the rules for signing in, and what happened at the door. All for the administrator.</summary>
public static class AccessEndpoints
{
    public static void MapAccess(this IEndpointRouteBuilder api)
    {
        var access = api.MapGroup("/access").WithTags("Access");

        // What an own role can be made of.
        access.MapGet("/areas", (ICurrentUser user) =>
        {
            user.RequireRole(Roles.Administrator);
            return Areas.All.Where(a => a.Roles.Length > 0).Select(a => new { a.Key, a.Roles, a.CanBeLimited });
        });

        access.MapGet("/roles", async (HrmsDbContext db, ICurrentUser user, CancellationToken ct) =>
        {
            user.RequireRole(Roles.Administrator);
            var held = (await db.Set<Account>().Where(a => a.IsActive).Select(a => a.CustomRoleIds).ToListAsync(ct)).SelectMany(r => r).CountBy(r => r).ToDictionary();
            var programs = await db.Set<ApiClient>().Where(c => c.IsActive).GroupBy(c => c.RoleId).Select(g => new { g.Key, Count = g.Count() }).ToDictionaryAsync(g => g.Key, g => g.Count, ct);
            return (await db.Set<CustomRole>().AsNoTracking().OrderBy(r => r.Name).ToListAsync(ct)).Select(r => new
            {
                r.Id, r.Name, r.NameBn, r.Note, r.Grants, r.UnitIds, People = held.GetValueOrDefault(r.Id), Programs = programs.GetValueOrDefault(r.Id),
            });
        });

        access.MapPost("/roles", async (CustomRoleData body, HrmsDbContext db, IPositionDirectory positions, ICurrentUser user, CancellationToken ct) =>
        {
            user.RequireRole(Roles.Administrator);
            await CheckUnits(body, positions, ct);
            var role = new CustomRole(body);
            db.Add(role);
            await db.SaveChangesAsync(ct);
            return Created(new { role.Id });
        });

        access.MapPut("/roles/{id:guid}", async (Guid id, CustomRoleData body, HrmsDbContext db, IPositionDirectory positions, ICurrentUser user, CancellationToken ct) =>
        {
            user.RequireRole(Roles.Administrator);
            await CheckUnits(body, positions, ct);
            (await RoleAsync(id, db, ct)).Set(body);
            await db.SaveChangesAsync(ct);
            return new { Id = id };
        });

        access.MapDelete("/roles/{id:guid}", async (Guid id, HrmsDbContext db, ICurrentUser user, CancellationToken ct) =>
        {
            user.RequireRole(Roles.Administrator);
            var role = await RoleAsync(id, db, ct);
            if (await db.Set<ApiClient>().AnyAsync(c => c.RoleId == id, ct) || (await db.Set<Account>().Select(a => a.CustomRoleIds).ToListAsync(ct)).Any(r => r.Contains(id)))
                throw new DomainException("role.used", "Somebody still has this role. Take it away from them first.");
            db.Remove(role);
            await db.SaveChangesAsync(ct);
            return new { Id = id };
        });

        access.MapGet("/clients", async (HrmsDbContext db, ICurrentUser user, TimeProvider clock, CancellationToken ct) =>
        {
            user.RequireRole(Roles.Administrator);
            var now = clock.GetUtcNow();
            return (await db.Set<ApiClient>().AsNoTracking().OrderBy(c => c.Name).ToListAsync(ct)).Select(c => new
            {
                c.Id, c.ClientId, c.Name, c.RoleId, c.IsActive, c.ExpiresOn, c.LastUsedAt, OldSecretUntil = c.OldSecretUntil > now ? c.OldSecretUntil : null,
            });
        });

        access.MapPost("/clients", async (ApiClientBody body, HrmsDbContext db, ICurrentUser user, BusinessCalendar calendar, CancellationToken ct) =>
        {
            user.RequireRole(Roles.Administrator);
            await RoleAsync(body.RoleId, db, ct);
            var client = new ApiClient(user.TenantId, body.Name, body.RoleId, body.ExpiresOn, calendar.Today);
            var secret = client.NewSecret(true, calendar.Now);
            db.Add(client);
            await db.SaveChangesAsync(ct);
            return Created(new { client.Id, client.ClientId, Secret = secret });
        });

        access.MapPut("/clients/{id:guid}", async (Guid id, ApiClientBody body, HrmsDbContext db, ICurrentUser user, BusinessCalendar calendar, CancellationToken ct) =>
        {
            user.RequireRole(Roles.Administrator);
            await RoleAsync(body.RoleId, db, ct);
            (await ClientAsync(id, db, ct)).Update(body.Name, body.RoleId, body.IsActive, body.ExpiresOn, calendar.Today);
            await db.SaveChangesAsync(ct);
            return new { Id = id };
        });

        access.MapPost("/clients/{id:guid}/secret", async (Guid id, NewSecretBody body, HrmsDbContext db, ICurrentUser user, TimeProvider clock, CancellationToken ct) =>
        {
            user.RequireRole(Roles.Administrator);
            var client = await ClientAsync(id, db, ct);
            var secret = client.NewSecret(body.EndOldNow, clock.GetUtcNow());
            await db.SaveChangesAsync(ct);
            return new { client.ClientId, Secret = secret };
        });

        access.MapGet("/security", async (AccountService service, HrmsDbContext db, ICurrentUser user, CancellationToken ct) =>
        {
            user.RequireRole(Roles.Administrator);
            var row = await service.RowAsync(ct);
            var accounts = await db.Set<Account>().Where(a => a.IsActive).Select(a => a.HasSecondStep).ToListAsync(ct);
            return new { Data = row?.Data ?? SecurityData.Default, HasSsoSecret = row?.SsoSecret is not null, Accounts = accounts.Count, WithSecondStep = accounts.Count(a => a) };
        });

        access.MapPut("/security", async (SecurityBody body, AccountService service, HrmsDbContext db, ICurrentUser user, SecretBox box, CancellationToken ct) =>
        {
            user.RequireRole(Roles.Administrator);
            var row = await service.RowAsync(ct);
            if (row is null)
                db.Add(row = new SecuritySettings());
            row.Set((body.Data ?? SecurityData.Default).Checked(), Words.Optional(body.SsoSecret, 500) is { } secret ? box.Seal(secret, SsoPurpose) : null);
            await db.SaveChangesAsync(ct);
            return new { row.Id };
        });

        access.MapGet("/events", async (HrmsDbContext db, ICurrentUser user, CancellationToken ct, string? userId = null, SecurityEventKind? kind = null, int page = 1) =>
        {
            user.RequireRole(Roles.Administrator, Roles.Auditor);
            var events = db.Set<SecurityEvent>().AsNoTracking().Where(e => (string.IsNullOrWhiteSpace(userId) || e.UserId == userId.Trim()) && (kind == null || e.Kind == kind));
            return new
            {
                Total = await events.CountAsync(ct),
                Items = await events.OrderByDescending(e => e.At).ThenBy(e => e.Id).Skip((Math.Max(page, 1) - 1) * 50).Take(50).Select(e => new { e.Id, e.Kind, e.UserId, e.Address, e.Detail, e.At }).ToListAsync(ct),
            };
        });
    }

    public const string SsoPurpose = "sso";

    private static async Task CheckUnits(CustomRoleData data, IPositionDirectory positions, CancellationToken ct)
    {
        if (data.UnitIds is { Count: > 0 } units && units.Except((await positions.ChoicesAsync(ct)).Units.Select(u => u.Id)).Any())
            throw new NotFoundException("Unit");
    }

    private static async Task<CustomRole> RoleAsync(Guid id, HrmsDbContext db, CancellationToken ct) => await db.Set<CustomRole>().SingleOrDefaultAsync(r => r.Id == id, ct) ?? throw new NotFoundException("Role");
    private static async Task<ApiClient> ClientAsync(Guid id, HrmsDbContext db, CancellationToken ct) => await db.Set<ApiClient>().SingleOrDefaultAsync(c => c.Id == id, ct) ?? throw new NotFoundException("Program");
    private static IResult Created(object body) => Results.Json(body, statusCode: StatusCodes.Status201Created);
}
