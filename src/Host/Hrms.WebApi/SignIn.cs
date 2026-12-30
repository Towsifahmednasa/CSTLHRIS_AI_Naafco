using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Threading.RateLimiting;
using Hrms.Accounts;
using Hrms.Contracts;
using Hrms.Learning;
using Hrms.Platform;
using Hrms.Records;
using Hrms.Recruitment;
using Hrms.Time;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace Hrms.WebApi;

/// <summary>
/// Signing in with a user name and password. The token it gives has the same claims as one from a customer's own
/// identity provider, which can be set up beside it under "Authentication:Schemes:Bearer".
/// </summary>
internal static class SignIn
{
    private const string Issuer = "hrms";
    private const string StampClaim = "stamp";
    private const string ProgramClaim = "program";
    internal const string RateLimit = "sign-in";
    private const string CareerLimit = "careers";
    private const string ClockLimit = "clock";
    private const string TrainingLimit = "training";

    public static void AddSignIn(this WebApplicationBuilder builder)
    {
        var secret = builder.Configuration["SignIn:Key"];
        if (string.IsNullOrEmpty(secret) && !builder.Environment.IsDevelopment())
            throw new InvalidOperationException("Set SignIn:Key to at least 32 random bytes in base64. Every server of one installation needs the same key.");
        // In development a new key at each start is enough. It only means signing in again.
        var bytes = string.IsNullOrEmpty(secret) ? RandomNumberGenerator.GetBytes(32) : Convert.FromBase64String(secret);
        if (bytes.Length < 32)
            throw new InvalidOperationException("SignIn:Key must hold at least 32 bytes.");
        var key = new SymmetricSecurityKey(bytes);

        builder.Services.AddSingleton(new SigningCredentials(key, SecurityAlgorithms.HmacSha256));
        builder.Services.PostConfigure<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme, options =>
        {
            var parameters = options.TokenValidationParameters;
            parameters.IssuerSigningKeys = [.. parameters.IssuerSigningKeys ?? [], key];
            parameters.ValidIssuers = [.. parameters.ValidIssuers ?? [], Issuer];
            parameters.ValidAudiences = [.. parameters.ValidAudiences ?? [], Issuer];
            options.Events ??= new JwtBearerEvents();
            options.Events.OnTokenValidated = CheckAccount;
        });
        builder.Services.AddRateLimiter(limits =>
        {
            limits.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            limits.AddPolicy(RateLimit, context => RateLimitPartition.GetFixedWindowLimiter(
                context.Connection.RemoteIpAddress, _ => new() { PermitLimit = 120, Window = TimeSpan.FromMinutes(1) }));
            // Reading is cheap. Sending an application stores a file, and guessing a code must not pay.
            limits.AddPolicy(CareerLimit, context => HttpMethods.IsGet(context.Request.Method)
                ? RateLimitPartition.GetFixedWindowLimiter(("read", context.Connection.RemoteIpAddress), _ => new() { PermitLimit = 300, Window = TimeSpan.FromMinutes(1) })
                : RateLimitPartition.GetFixedWindowLimiter(("send", context.Connection.RemoteIpAddress), _ => new() { PermitLimit = 20, Window = TimeSpan.FromMinutes(5) }));
            limits.AddPolicy(ClockLimit, context => RateLimitPartition.GetFixedWindowLimiter(
                ("clock", context.Connection.RemoteIpAddress), _ => new() { PermitLimit = 300, Window = TimeSpan.FromMinutes(1) }));
            // A player asks for a video in many pieces, and a whole office may sit behind one address.
            limits.AddPolicy(TrainingLimit, context => RateLimitPartition.GetFixedWindowLimiter(
                ("training", context.Connection.RemoteIpAddress), _ => new() { PermitLimit = 3000, Window = TimeSpan.FromMinutes(1) }));
        });
    }

    public static void MapSignIn(this IEndpointRouteBuilder api)
    {
        var door = api.MapGroup("").AllowAnonymous().RequireRateLimiting(RateLimit).WithTags("Sign-in");

        door.MapPost("/sign-in", async (SignInBody body, HttpContext context, SigningCredentials credentials, CancellationToken ct) =>
        {
            var company = Enter(context, body.Company) ?? throw AccountService.Refused();
            var service = context.RequestServices.GetRequiredService<AccountService>();
            SignInResult? result = null;
            for (var tries = 1; result is null; tries++)
                try
                {
                    result = await service.SignInAsync(body.UserName ?? "", body.Password ?? "", body.NewPassword, body.Code, ct);
                }
                catch (DbUpdateConcurrencyException) when (tries < 5)
                {
                    // The same person came in from somewhere else at the same moment. Everything is checked again, so a code still works only once.
                    context.RequestServices.GetRequiredService<HrmsDbContext>().ChangeTracker.Clear();
                }
            return result.Offer is { } secret
                ? new Entered(null, null, new(secret, OneTimeCode.Address(secret, context.RequestServices.GetRequiredService<TenantCatalog>().Get(company).Name, result.Account.UserName)))
                : new Entered(await TokenAsync(company, result.Account, service, credentials, ct), result.RecoveryCodes, null);
        });

        // For other programs, as OAuth 2.0 describes it (client credentials, RFC 6749 section 4.4).
        door.MapPost("/oauth/token", async (HttpContext context, TimeProvider clock, SigningCredentials credentials, CancellationToken ct) =>
        {
            context.Response.Headers.CacheControl = "no-store";
            var form = context.Request.HasFormContentType ? await context.Request.ReadFormAsync(ct) : FormCollection.Empty;
            var (id, secret) = Basic(context.Request.Headers.Authorization) ?? (form["client_id"].ToString(), form["client_secret"].ToString());
            if (form["grant_type"] != "client_credentials")
                return Results.Json(new { error = "unsupported_grant_type" }, statusCode: StatusCodes.Status400BadRequest);
            if (Enter(context, id.Split('.')[0]) is not { } company || await context.RequestServices.GetRequiredService<AccountService>().ProgramSignInAsync(id, secret, ct) is not { } client)
                return Results.Json(new { error = "invalid_client" }, statusCode: StatusCodes.Status401Unauthorized);
            var token = Token(company, client.UserId, client.Name, client.Stamp, [new(ProgramClaim, client.ClientId)], TimeSpan.FromHours(1), credentials);
            return Results.Json(new { access_token = token, token_type = "Bearer", expires_in = 3600 });
        }).DisableAntiforgery();

        var own = api.MapGroup("/me/security").WithTags("Me");

        own.MapGet("/", async (AccountService service, HrmsDbContext db, ICurrentUser user, CancellationToken ct) =>
        {
            // Somebody from another provider has no account here, and so nothing to keep safe here.
            if (await OwnAsync(db, user, ct) is not { } account)
                return new { HasAccount = false, HasSecondStep = false, IsNeeded = false, CodesLeft = 0, LastSignInAt = (DateTimeOffset?)null, LeastPassword = 0 };
            var settings = await service.SettingsAsync(ct);
            return new { HasAccount = true, account.HasSecondStep, IsNeeded = AccountService.IsNeeded(settings, account), CodesLeft = account.RecoveryCodes.Count, account.LastSignInAt, settings.LeastPassword };
        });

        own.MapPost("/app", async (PasswordBody body, IPasswordCheck password, HrmsDbContext db, ICurrentUser user, SecretBox box, TenantCatalog tenants, CancellationToken ct) =>
        {
            await password.RequireAsync(body.Password, ct);
            var account = await NeedAsync(db, user, ct);
            var secret = account.OfferApp(box);
            await db.SaveChangesAsync(ct);
            return new Offer(secret, OneTimeCode.Address(secret, tenants.Get(user.TenantId).Name, account.UserName));
        });

        own.MapPost("/app/confirm", async (CodeBody body, HrmsDbContext db, ICurrentUser user, SecretBox box, TimeProvider clock, SecurityLog log, CancellationToken ct) =>
        {
            var account = await NeedAsync(db, user, ct);
            var codes = account.ConfirmApp(body.Code ?? "", box, clock.GetUtcNow()) ?? throw new DomainException("signin.code_wrong", "The code is wrong or was used already.");
            log.Note(SecurityEventKind.SecondStepOn, account.UserName);
            await db.SaveChangesAsync(ct);
            return new { RecoveryCodes = codes };
        });

        own.MapPost("/app/codes", async (PasswordBody body, IPasswordCheck password, HrmsDbContext db, ICurrentUser user, CancellationToken ct) =>
        {
            await password.RequireAsync(body.Password, ct);
            var account = await NeedAsync(db, user, ct);
            if (!account.HasSecondStep)
                throw new DomainException("security.no_app", "Connect an app first.");
            var codes = account.NewRecoveryCodes();
            await db.SaveChangesAsync(ct);
            return new { RecoveryCodes = codes };
        });

        own.MapPost("/app/remove", async (PasswordBody body, IPasswordCheck password, AccountService service, HrmsDbContext db, ICurrentUser user, SecurityLog log, CancellationToken ct) =>
        {
            await password.RequireAsync(body.Password, ct);
            var account = await NeedAsync(db, user, ct);
            if (AccountService.IsNeeded(await service.SettingsAsync(ct), account))
                throw new DomainException("security.app_needed", "Your company asks for this second step.");
            account.RemoveApp();
            log.Note(SecurityEventKind.SecondStepOff, account.UserName);
            await db.SaveChangesAsync(ct);
            return new { Done = true };
        });

        // Both end every other session, and give this one a new token.
        own.MapPost("/password", async (NewPasswordBody body, IPasswordCheck password, AccountService service, HrmsDbContext db, ICurrentUser user, SecurityLog log, SigningCredentials credentials, CancellationToken ct) =>
        {
            await password.RequireAsync(body.Password, ct);
            var account = await NeedAsync(db, user, ct);
            await service.SetOwnAsync(account, body.NewPassword ?? "", ct);
            log.Note(SecurityEventKind.PasswordChanged, account.UserName);
            await db.SaveChangesAsync(ct);
            return new { Token = await TokenAsync(user.TenantId, account, service, credentials, ct) };
        });

        own.MapPost("/sign-out-everywhere", async (AccountService service, HrmsDbContext db, ICurrentUser user, SecurityLog log, SigningCredentials credentials, CancellationToken ct) =>
        {
            var account = await NeedAsync(db, user, ct);
            account.EndSessions();
            log.Note(SecurityEventKind.SignedOutEverywhere, account.UserName);
            await db.SaveChangesAsync(ct);
            return new { Token = await TokenAsync(user.TenantId, account, service, credentials, ct) };
        });
    }

    private static async Task<Account?> OwnAsync(HrmsDbContext db, ICurrentUser user, CancellationToken ct) => await db.Set<Account>().SingleOrDefaultAsync(a => a.UserName == user.UserId && a.IsActive, ct);
    private static async Task<Account> NeedAsync(HrmsDbContext db, ICurrentUser user, CancellationToken ct) => await OwnAsync(db, user, ct) ?? throw new NotFoundException("Account");

    /// <summary>From here on the request belongs to that company, so its own database is opened. Null when there is no such company.</summary>
    internal static string? Enter(HttpContext context, string? name)
    {
        var company = Account.Normalize(name);
        if (!context.RequestServices.GetRequiredService<TenantCatalog>().All.ContainsKey(company))
            return null;
        context.User = User(company, "sign-in");
        return company;
    }

    internal static async Task<string> TokenAsync(string company, Account account, AccountService service, SigningCredentials credentials, CancellationToken ct)
    {
        var claims = account.Roles.Select(r => new Claim("role", r)).ToList();
        if (account.EmploymentId is { } employment)
            claims.Add(new("employment", employment.ToString()));
        return Token(company, account.UserName, account.DisplayName, account.Stamp, claims, TimeSpan.FromHours((await service.SettingsAsync(ct)).SessionHours), credentials);
    }

    private static string Token(string company, string userId, string name, Guid stamp, IEnumerable<Claim> more, TimeSpan time, SigningCredentials credentials) =>
        new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
        {
            Issuer = Issuer, Audience = Issuer, Expires = DateTime.UtcNow + time, SigningCredentials = credentials,
            Subject = new ClaimsIdentity([new(TokenUser.TenantClaim, company), new("sub", userId), new("name", name), new(StampClaim, stamp.ToString()), .. more]),
        });

    private static (string Id, string Secret)? Basic(string? header)
    {
        if (header?.StartsWith("Basic ", StringComparison.OrdinalIgnoreCase) != true)
            return null;
        var bytes = new byte[header.Length];
        var parts = Convert.TryFromBase64String(header[6..].Trim(), bytes, out var length) ? Encoding.UTF8.GetString(bytes, 0, length).Split(':', 2) : [];
        return parts.Length == 2 ? (Uri.UnescapeDataString(parts[0]), Uri.UnescapeDataString(parts[1])) : null;
    }

    /// <summary>The company stands in the address, and from there on the request belongs to it. The caller has no role and no employment.</summary>
    public static void MapPublicCareers(this IEndpointRouteBuilder api)
    {
        var careers = api.MapGroup("/careers/{company}").AllowAnonymous().RequireRateLimiting(CareerLimit).WithTags("Careers");
        careers.MapCareers();
    }

    /// <summary>For clocks on the wall, which prove themselves with a key of their own.</summary>
    public static void MapPublicClock(this IEndpointRouteBuilder api) =>
        api.MapGroup("/clock/{company}").AllowAnonymous().RequireRateLimiting(ClockLimit).WithTags("Clock").MapClock();

    /// <summary>For whoever checks a certificate, and for players, which cannot send who is signed in.</summary>
    public static void MapPublicTraining(this IEndpointRouteBuilder api) =>
        api.MapGroup("/public-training/{company}").AllowAnonymous().RequireRateLimiting(TrainingLimit).WithTags("Public training").MapTrainingForAnyone();

    /// <summary>For a bank or an embassy that was given a letter and wants to know whether it is real.</summary>
    public static void MapPublicLetters(this IEndpointRouteBuilder api) =>
        api.MapGroup("/public-letters/{company}").AllowAnonymous().RequireRateLimiting(TrainingLimit).WithTags("Public letters").MapLettersForAnyone();

    /// <summary>For the career pages, the clocks, certificates and letters, before the endpoint asks for its services.</summary>
    public static void UseCompanyInAddress(this WebApplication app) => app.Use((context, next) =>
    {
        if (context.GetEndpoint()?.Metadata.GetMetadata<EnableRateLimitingAttribute>()?.PolicyName is { } policy and (CareerLimit or ClockLimit or TrainingLimit))
        {
            var company = Account.Normalize((string?)context.Request.RouteValues["company"]);
            if (!context.RequestServices.GetRequiredService<TenantCatalog>().All.ContainsKey(company))
                throw new NotFoundException("Page");
            context.User = User(company, policy, policy switch { CareerLimit => "Career page", ClockLimit => "Clock", _ => "Public page" });
        }
        return next(context);
    });

    /// <summary>A closed account, a new password or a changed role ends the old tokens at once.</summary>
    private static async Task CheckAccount(TokenValidatedContext context)
    {
        if (context.SecurityToken.Issuer != Issuer)
            return;
        var http = context.HttpContext;
        var claims = context.Principal!;
        // The user is set for a moment, to open the right database, and must not stay set: a refused token would pass.
        var before = http.User;
        http.User = claims;
        IReadOnlyList<Grant>? grants = null;
        if (Guid.TryParse(claims.FindFirstValue(StampClaim), out var stamp))
        {
            var service = http.RequestServices.GetRequiredService<AccountService>();
            grants = claims.FindFirstValue(ProgramClaim) is { } program
                ? await service.ProgramGrantsAsync(program, stamp, http.RequestAborted) : await service.GrantsAsync(claims.FindFirstValue("sub") ?? "", stamp, http.RequestAborted);
        }
        http.User = before;
        if (grants is null)
            context.Fail("This session has ended.");
        else
            // Read anew at every request, so that a change of an own role counts at once.
            claims.AddIdentity(Access.Identity(grants));
    }

    private static ClaimsPrincipal User(string tenant, string id, string name = "") =>
        new(new ClaimsIdentity([new Claim(TokenUser.TenantClaim, tenant), new Claim("sub", id), new Claim("name", name)]));

    private sealed record SignInBody(string? Company, string? UserName, string? Password, string? NewPassword, string? Code);
    private sealed record Offer(string Secret, string Address);
    /// <param name="Connect">There is no token yet: the person must connect an authenticator app first, and send its code.</param>
    private sealed record Entered(string? Token, IReadOnlyList<string>? RecoveryCodes, Offer? Connect);
    private sealed record PasswordBody(string? Password);
    private sealed record CodeBody(string? Code);
    private sealed record NewPasswordBody(string? Password, string? NewPassword);
}
