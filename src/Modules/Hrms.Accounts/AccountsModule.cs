using System.Security.Cryptography;
using System.Text.Json;
using Hrms.Contracts;
using Hrms.Platform;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.Extensions.DependencyInjection;

namespace Hrms.Accounts;

public sealed class AccountsModel : IModuleModel
{
    private const string Schema = "access";

    public void Configure(ModelBuilder model)
    {
        model.Entity<Account>(a =>
        {
            a.ToTable("Account", Schema);
            a.HasIndex(x => new { x.TenantId, x.UserName }).IsUnique();
            // One account per employee: with two, somebody could approve their own request.
            a.HasIndex(x => new { x.TenantId, x.EmploymentId }).IsUnique().HasFilter("[EmploymentId] IS NOT NULL");
            a.HasIndex(x => new { x.TenantId, x.SsoSubject }).IsUnique().HasFilter("[SsoSubject] IS NOT NULL");
            a.Property(x => x.RowVersion).IsRowVersion();
            a.Property(x => x.CustomRoleIds).IsJson();
            a.Property(x => x.RecoveryCodes).IsJson();
            a.Property(x => x.AppSecret).HasMaxLength(500);
            a.Property(x => x.Roles).HasConversion(
                roles => JsonSerializer.Serialize(roles, JsonSerializerOptions.Default),
                json => JsonSerializer.Deserialize<List<string>>(json, JsonSerializerOptions.Default)!,
                new ValueComparer<List<string>>((x, y) => x!.SequenceEqual(y!), roles => roles.Count, roles => roles.ToList()));
        });
        model.Entity<CustomRole>(r =>
        {
            r.ToTable("CustomRole", Schema);
            r.HasIndex(x => new { x.TenantId, x.Name }).IsUnique();
            r.Property(x => x.Note).HasMaxLength(500);
            r.Property(x => x.Grants).IsJson(-1);
            r.Property(x => x.UnitIds).IsJson();
            r.Property(x => x.RowVersion).IsRowVersion();
        });
        model.Entity<ApiClient>(c =>
        {
            c.ToTable("ApiClient", Schema);
            c.HasIndex(x => new { x.TenantId, x.ClientId }).IsUnique();
            c.HasOne<CustomRole>().WithMany().HasForeignKey(x => x.RoleId).OnDelete(DeleteBehavior.Restrict);
            c.Ignore(x => x.UserId);
        });
        model.Entity<SecuritySettings>(s =>
        {
            s.ToTable("SecuritySettings", Schema);
            s.HasIndex(x => x.TenantId).IsUnique();
            s.Property(x => x.Data).IsJson();
            s.Property(x => x.SsoSecret).HasMaxLength(2000);
        });
        model.Entity<SecurityEvent>(e =>
        {
            e.ToTable("SecurityEvent", Schema);
            e.HasIndex(x => new { x.TenantId, x.At });
            e.HasIndex(x => new { x.TenantId, x.UserId, x.At });
        });
    }
}

/// <param name="Offer">The person must connect an app first. Nobody is signed in yet.</param>
/// <param name="RecoveryCodes">Shown once, right after the app was connected.</param>
public sealed record SignInResult(Account Account, string? Offer = null, IReadOnlyList<string>? RecoveryCodes = null);

public sealed class AccountService(HrmsDbContext db, TimeProvider clock, BusinessCalendar calendar, SecretBox box, SecurityLog log, IPositionDirectory positions)
{
    /// <summary>One answer for every failure: it must not tell whether the user name exists.</summary>
    public static DomainException Refused() => new("signin.failed", "The company, user name or password is wrong, or the account is locked.");

    public async Task<SignInResult> SignInAsync(string userName, string password, string? newPassword, string? code, CancellationToken ct)
    {
        var (now, settings) = (clock.GetUtcNow(), await SettingsAsync(ct));
        var account = await db.Set<Account>().SingleOrDefaultAsync(a => a.UserName == Account.Normalize(userName), ct);
        if (account is null)
        {
            Account.PretendToCheck(password);
            // Without what was typed: people type their password into the wrong field.
            log.Note(SecurityEventKind.WrongPassword, "?");
            await db.SaveChangesAsync(ct);
            throw Refused();
        }
        var wasLocked = account.IsLocked(now);
        if (!account.TrySignIn(password, now))
        {
            log.Note(wasLocked ? SecurityEventKind.Refused : SecurityEventKind.WrongPassword, account.UserName);
            throw await FailedAsync(account, wasLocked, Refused(), ct);
        }
        if (settings.OnlySso && !account.Roles.Contains(Roles.Administrator))
            throw new DomainException("signin.only_sso", "Sign in with the company account.");
        if (account.IsTemporary && newPassword is null)
            throw new DomainException("signin.new_password", "Choose your own password first.");
        IReadOnlyList<string>? recovery = null;
        if (account.HasSecondStep)
        {
            if (string.IsNullOrWhiteSpace(code))
                throw new DomainException("signin.code", "Enter the code from your authenticator app.");
            if (account.CheckCode(code, box, now) is not { } wasRecovery)
            {
                log.Note(SecurityEventKind.WrongCode, account.UserName);
                throw await FailedAsync(account, wasLocked, new DomainException("signin.code_wrong", "The code is wrong or was used already."), ct);
            }
            if (wasRecovery)
                log.Note(SecurityEventKind.RecoveryCodeUsed, account.UserName);
        }
        else if (IsNeeded(settings, account))
        {
            if (string.IsNullOrWhiteSpace(code))
            {
                var secret = account.OfferApp(box);
                await db.SaveChangesAsync(ct);
                return new(account, secret);
            }
            recovery = account.ConfirmApp(code, box, now) ?? throw new DomainException("signin.code_wrong", "The code is wrong or was used already.");
            log.Note(SecurityEventKind.SecondStepOn, account.UserName);
        }
        if (newPassword is not null)
        {
            await SetOwnAsync(account, newPassword, ct);
            log.Note(SecurityEventKind.PasswordChanged, account.UserName);
        }
        account.SignedIn(now);
        log.Note(SecurityEventKind.SignedIn, account.UserName);
        await db.SaveChangesAsync(ct);
        return new(account, RecoveryCodes: recovery);
    }

    private async Task<DomainException> FailedAsync(Account account, bool wasLocked, DomainException answer, CancellationToken ct)
    {
        if (!wasLocked && account.IsLocked(clock.GetUtcNow()))
            log.Note(SecurityEventKind.Locked, account.UserName);
        await db.SaveChangesAsync(ct);
        return answer;
    }

    public static bool IsNeeded(SecurityData settings, Account account) =>
        settings.SecondStep == SecondStep.Everybody || (settings.SecondStep == SecondStep.Privileged && account.Roles.Count + account.CustomRoleIds.Count > 0);

    public async Task SetOwnAsync(Account account, string password, CancellationToken ct)
    {
        if (password.Length < (await SettingsAsync(ct)).LeastPassword)
            throw new DomainException("account.password_short", "The password is shorter than your company asks for.");
        account.SetPassword(password, temporary: false);
    }

    /// <summary>The account of whoever the company's own provider has let in.</summary>
    /// <param name="subject">Who it is there, for ever.</param>
    /// <param name="name">What the provider calls them, which is compared with the user name the first time only.</param>
    public async Task<Account?> SignInThroughProviderAsync(string subject, string? name, CancellationToken ct)
    {
        var account = await db.Set<Account>().SingleOrDefaultAsync(a => a.SsoSubject == subject, ct);
        if (account is null && Account.Normalize(name) is { Length: > 0 } userName)
        {
            account = await db.Set<Account>().SingleOrDefaultAsync(a => a.UserName == userName && a.SsoSubject == null, ct);
            account?.Bind(subject);
        }
        if (account is not { IsActive: true })
        {
            log.Note(SecurityEventKind.Refused, account?.UserName ?? "?", "SSO");
            await db.SaveChangesAsync(ct);
            return null;
        }
        account.SignedIn(clock.GetUtcNow());
        log.Note(SecurityEventKind.SignedIn, account.UserName, "SSO");
        await db.SaveChangesAsync(ct);
        return account;
    }

    /// <summary>The rights from own roles that a session has now, or null when the session has ended.</summary>
    public async Task<IReadOnlyList<Grant>?> GrantsAsync(string userName, Guid stamp, CancellationToken ct)
    {
        var roles = await db.Set<Account>().Where(a => a.UserName == userName && a.Stamp == stamp && a.IsActive).Select(a => a.CustomRoleIds).ToListAsync(ct);
        return roles.Count == 0 ? null : await GrantsAsync(roles[0], ct);
    }

    /// <summary>The same for another program.</summary>
    public async Task<IReadOnlyList<Grant>?> ProgramGrantsAsync(string clientId, Guid stamp, CancellationToken ct)
    {
        var today = calendar.Today;
        var roles = await db.Set<ApiClient>().Where(c => c.ClientId == clientId && c.Stamp == stamp && c.IsActive && (c.ExpiresOn == null || c.ExpiresOn >= today)).Select(c => c.RoleId).ToListAsync(ct);
        return roles.Count == 0 ? null : await GrantsAsync(roles, ct);
    }

    private async Task<IReadOnlyList<Grant>> GrantsAsync(List<Guid> roleIds, CancellationToken ct)
    {
        var grants = new List<Grant>();
        foreach (var role in roleIds.Count == 0 ? [] : await db.Set<CustomRole>().AsNoTracking().Where(r => roleIds.Contains(r.Id)).ToListAsync(ct))
        {
            var within = role.UnitIds.Count == 0 ? null : await positions.UnderAsync(role.UnitIds, ct);
            grants.AddRange(role.Grants.Select(g => g with { Positions = within }));
        }
        return grants;
    }

    public async Task<ApiClient?> ProgramSignInAsync(string clientId, string secret, CancellationToken ct)
    {
        var client = await db.Set<ApiClient>().SingleOrDefaultAsync(c => c.ClientId == clientId, ct);
        var isIn = client?.MayEnter(secret, clock.GetUtcNow(), calendar.Today) == true;
        if (isIn)
            client!.LastUsedAt = clock.GetUtcNow();
        log.Note(isIn ? SecurityEventKind.ProgramSignedIn : SecurityEventKind.ProgramRefused, client?.UserId ?? "?");
        await db.SaveChangesAsync(ct);
        return isIn ? client : null;
    }

    public async Task<SecurityData> SettingsAsync(CancellationToken ct) => (await RowAsync(ct))?.Data ?? SecurityData.Default;
    public Task<SecuritySettings?> RowAsync(CancellationToken ct) => db.Set<SecuritySettings>().SingleOrDefaultAsync(ct);

    public static string TemporaryPassword() => RandomNumberGenerator.GetString("abcdefghjkmnpqrstuvwxyz23456789", 16);
}

internal sealed class AccountDirectory(HrmsDbContext db) : IAccountDirectory
{
    public async Task<AccountInfo?> GetAsync(string userId, CancellationToken ct) =>
        await db.Set<Account>().AsNoTracking().SingleOrDefaultAsync(a => a.UserName == userId && a.IsActive, ct) is { } account ? Info(account) : null;

    public async Task<IReadOnlyList<AccountInfo>> ByUserIdsAsync(IReadOnlyCollection<string> userIds, CancellationToken ct) =>
        (await db.Set<Account>().AsNoTracking().Where(a => a.IsActive && userIds.Contains(a.UserName)).ToListAsync(ct)).Select(Info).ToList();

    public async Task<IReadOnlyList<AccountInfo>> FindAsync(IReadOnlyCollection<Guid> employmentIds, IReadOnlyCollection<string> roles, CancellationToken ct)
    {
        var none = new List<string>();
        // Few accounts hold a role, so those few are compared here.
        var found = await db.Set<Account>().AsNoTracking()
            .Where(a => a.IsActive && ((a.EmploymentId != null && employmentIds.Contains(a.EmploymentId.Value)) || (roles.Count > 0 && a.Roles != none)))
            .ToListAsync(ct);
        return found.Where(a => (a.EmploymentId is { } id && employmentIds.Contains(id)) || a.Roles.Any(roles.Contains)).Select(Info).ToList();
    }

    private static AccountInfo Info(Account a) => new(a.UserName, a.DisplayName, a.EmploymentId, a.Roles);
}

internal sealed class PasswordCheck(HrmsDbContext db, ICurrentUser user, TimeProvider clock) : IPasswordCheck
{
    public async Task RequireAsync(string? password, CancellationToken ct)
    {
        var account = await db.Set<Account>().SingleOrDefaultAsync(a => a.UserName == Account.Normalize(user.UserId), ct) ?? throw new DomainException("sign.no_account", "This account has no password here, so it cannot sign.");
        var isRight = account.TrySignIn(password ?? "", clock.GetUtcNow());
        await db.SaveChangesAsync(ct); // a wrong one is counted
        if (!isRight)
            throw new DomainException("sign.password", "The password is wrong, or the account is locked for some minutes.");
    }
}

/// <summary>Somebody who has left can no longer sign in.</summary>
internal sealed class LeaverAccounts(HrmsDbContext db, IEmployeeDirectory employees) : IBackgroundWork
{
    public async Task RunAsync(CancellationToken ct)
    {
        var open = await db.Set<Account>().Where(a => a.IsActive && a.EmploymentId != null).ToListAsync(ct);
        var left = (await employees.LeftAsync(open.Select(a => a.EmploymentId!.Value).ToList(), ct)).ToHashSet();
        foreach (var account in open.Where(a => left.Contains(a.EmploymentId!.Value)))
            account.Update(account.DisplayName, account.EmploymentId, account.Roles, false);
        await db.SaveChangesAsync(ct);
    }
}

public sealed record AccountBody(string UserName, string DisplayName, Guid? EmploymentId, List<string>? Roles, bool IsActive = true, List<Guid>? CustomRoleIds = null);

public static class AccountsModule
{
    public static IServiceCollection AddAccounts(this IServiceCollection services) => services
        .AddSingleton<IModuleModel, AccountsModel>()
        .AddHttpContextAccessor()
        .AddScoped<SecurityLog>()
        .AddScoped<IBackgroundWork>(p => p.GetRequiredService<SecurityLog>())
        .AddScoped<AccountService>()
        .AddScoped<IAccountDirectory, AccountDirectory>()
        .AddScoped<ISetupSteps, AccountChecks>()
        .AddScoped<IDataCheck, AccountChecks>()
        .AddScoped<IPasswordCheck, PasswordCheck>()
        .AddScoped<IBackgroundWork, LeaverAccounts>();

    public static void MapAccounts(this IEndpointRouteBuilder api)
    {
        var accounts = api.MapGroup("/accounts").WithTags("Accounts");

        accounts.MapGet("/", async (HrmsDbContext db, ICurrentUser user, TimeProvider clock, IEmployeeDirectory employees, CancellationToken ct) =>
        {
            user.RequireRole(Roles.Administrator);
            var now = clock.GetUtcNow();
            var all = await db.Set<Account>().AsNoTracking().OrderBy(a => a.UserName).ToListAsync(ct);
            var names = await employees.NamesAsync(all.Select(a => a.EmploymentId).OfType<Guid>().ToList(), ct);
            return all.Select(a => new
            {
                a.Id, a.UserName, a.DisplayName, a.EmploymentId, a.Roles, a.CustomRoleIds, a.IsActive, IsLocked = a.IsLocked(now), a.LastSignInAt, a.HasSecondStep, HasSso = a.SsoSubject != null,
                Employee = a.EmploymentId is { } id ? names.GetValueOrDefault(id) : null,
            });
        });

        accounts.MapPost("/", async (AccountBody body, HrmsDbContext db, ICurrentUser user, IEmployeeDirectory employees, CancellationToken ct) =>
        {
            user.RequireRole(Roles.Administrator);
            await CheckEmployee(body.EmploymentId, employees, ct);
            await CheckRoles(body.CustomRoleIds, db, ct);
            var password = AccountService.TemporaryPassword();
            var account = new Account(body.UserName, body.DisplayName, body.EmploymentId, body.Roles ?? [], password, temporary: true);
            account.Update(account.DisplayName, account.EmploymentId, account.Roles, true, body.CustomRoleIds);
            db.Add(account);
            await db.SaveChangesAsync(ct);
            return Results.Json(new { account.Id, TemporaryPassword = password }, statusCode: StatusCodes.Status201Created);
        });

        accounts.MapPut("/{id:guid}", async (
            Guid id, AccountBody body, HrmsDbContext db, ICurrentUser user, IEmployeeDirectory employees, CancellationToken ct) =>
        {
            user.RequireRole(Roles.Administrator);
            var account = await Load(db, id, ct);
            // Otherwise a customer could lock out its last administrator.
            if (account.UserName == user.UserId && !(body.IsActive && body.Roles?.Contains(Roles.Administrator) == true))
                throw new DomainException("account.self", "You cannot close your own account or stop being an administrator.");
            if (body.EmploymentId != account.EmploymentId)
                await CheckEmployee(body.EmploymentId, employees, ct);
            await CheckRoles(body.CustomRoleIds, db, ct);
            account.Update(body.DisplayName, body.EmploymentId, body.Roles ?? [], body.IsActive, body.CustomRoleIds);
            await db.SaveChangesAsync(ct);
            return new { account.Id };
        });

        // For a lost phone without the codes, and for a new identity at the provider.
        accounts.MapPost("/{id:guid}/{what:regex(^(app|sso)$)}/reset", async (Guid id, string what, HrmsDbContext db, ICurrentUser user, SecurityLog log, CancellationToken ct) =>
        {
            user.RequireRole(Roles.Administrator);
            var account = await Load(db, id, ct);
            if (what == "app")
            {
                account.RemoveApp();
                log.Note(SecurityEventKind.SecondStepReset, account.UserName, user.UserId);
            }
            else
                account.Unbind();
            account.EndSessions();
            await db.SaveChangesAsync(ct);
            return new { account.Id };
        });

        api.MapAccess();

        accounts.MapPost("/{id:guid}/password", async (Guid id, HrmsDbContext db, ICurrentUser user, SecurityLog log, CancellationToken ct) =>
        {
            user.RequireRole(Roles.Administrator);
            var account = await Load(db, id, ct);
            var password = AccountService.TemporaryPassword();
            account.SetPassword(password, temporary: true);
            log.Note(SecurityEventKind.PasswordReset, account.UserName, user.UserId);
            await db.SaveChangesAsync(ct);
            return new { TemporaryPassword = password };
        });
    }

    private static async Task<Account> Load(HrmsDbContext db, Guid id, CancellationToken ct) =>
        await db.Set<Account>().SingleOrDefaultAsync(a => a.Id == id, ct) ?? throw new NotFoundException("Account");

    private static async Task CheckRoles(List<Guid>? ids, HrmsDbContext db, CancellationToken ct)
    {
        if (ids is { Count: > 0 } && await db.Set<CustomRole>().CountAsync(r => ids.Contains(r.Id), ct) != ids.Distinct().Count())
            throw new NotFoundException("Role");
    }

    private static async Task CheckEmployee(Guid? id, IEmployeeDirectory employees, CancellationToken ct)
    {
        if (id is { } employment && !(await employees.NamesAsync([employment], ct)).ContainsKey(employment))
            throw new NotFoundException("Employee");
    }
}
