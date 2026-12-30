using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Hrms.Accounts;
using Hrms.Contracts;
using Hrms.Platform;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Protocols;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using Microsoft.IdentityModel.Tokens;

namespace Hrms.WebApi;

/// <summary>
/// Signing in through the company's own provider, such as Microsoft Entra ID, Google Workspace or Keycloak: OpenID Connect with a
/// code, PKCE, state and nonce. What must be remembered between the steps travels in a locked cookie, so that any server can go on.
/// </summary>
internal static class Sso
{
    private const string Cookie = "hrms-sso";
    private const string Purpose = "sso-way";
    private const string TicketPurpose = "sso-ticket";
    private static readonly TimeSpan WayTime = TimeSpan.FromMinutes(10), TicketTime = TimeSpan.FromMinutes(1);

    /// <summary>The keys and addresses of each provider, read again now and then.</summary>
    private static readonly ConcurrentDictionary<string, ConfigurationManager<OpenIdConnectConfiguration>> Providers = new();

    private sealed record Way(string Company, string State, string Nonce, string Verifier, DateTimeOffset Until);
    private sealed record Ticket(string Company, string UserName, Guid Stamp, string Browser, DateTimeOffset Until);
    private sealed record TicketBody(string? Ticket);

    public static void MapSso(this IEndpointRouteBuilder api)
    {
        var sso = api.MapGroup("/sso").AllowAnonymous().RequireRateLimiting(SignIn.RateLimit).WithTags("Sign-in");

        // Whether the page shows the button. It tells no more about a company than its career page does.
        sso.MapGet("/{company}", async (string company, HttpContext context, CancellationToken ct) =>
        {
            var settings = SignIn.Enter(context, company) is null ? SecurityData.Default : await context.RequestServices.GetRequiredService<AccountService>().SettingsAsync(ct);
            return new { settings.Sso.IsOn, Text = settings.Sso.IsOn ? settings.Sso.ButtonText : null, settings.OnlySso };
        });
        sso.MapGet("/{company}/logo", async (string company, HttpContext context, CancellationToken ct) =>
            SignIn.Enter(context, company) is null || await context.RequestServices.GetRequiredService<ICompany>().LogoAsync(ct) is not { } logo
                ? Results.NoContent() : Uploads.Send(context, "logo", logo.ContentType, logo.Content));

        sso.MapGet("/{company}/start", async (string company, HttpContext context, SecretBox box, TimeProvider clock, IHttpClientFactory clients, ILogger<Program> logger, CancellationToken ct) =>
        {
            if (SignIn.Enter(context, company) is not { } code || (await context.RequestServices.GetRequiredService<AccountService>().SettingsAsync(ct)).Sso is not { IsOn: true } settings)
                return Back("signin.sso_off");
            if (await ProviderAsync(settings, clients, logger, ct) is not { } provider)
                return Back("signin.sso_away");
            var way = new Way(code, Random(), Random(), Random(), clock.GetUtcNow() + WayTime);
            Remember(context, box.Seal(JsonSerializer.Serialize(way), Purpose), WayTime);
            var query = new Dictionary<string, string?>
            {
                ["response_type"] = "code", ["client_id"] = settings.ClientId, ["redirect_uri"] = ReturnAddress(context), ["scope"] = "openid profile email", ["state"] = way.State, ["nonce"] = way.Nonce,
                ["code_challenge"] = Base64UrlEncoder.Encode(SHA256.HashData(Encoding.ASCII.GetBytes(way.Verifier))), ["code_challenge_method"] = "S256",
            };
            return Results.Redirect(Microsoft.AspNetCore.WebUtilities.QueryHelpers.AddQueryString(provider.AuthorizationEndpoint, query));
        });

        sso.MapGet("/callback", async (HttpContext context, SecretBox box, TimeProvider clock, IHttpClientFactory clients, ILogger<Program> logger, CancellationToken ct, string? code = null, string? state = null) =>
        {
            var way = Read<Way>(box, context.Request.Cookies[Cookie], Purpose);
            Forget(context);
            if (way is null || way.Until < clock.GetUtcNow() || code is null || state is null || !Same(way.State, state) || SignIn.Enter(context, way.Company) is null)
                return Back("signin.sso_failed");
            var service = context.RequestServices.GetRequiredService<AccountService>();
            var row = await service.RowAsync(ct);
            if (row?.Data.Sso is not { IsOn: true } settings || box.Open(row.SsoSecret, AccessEndpoints.SsoPurpose) is not { } secret)
                return Back("signin.sso_off");
            if (await ProviderAsync(settings, clients, logger, ct) is not { } provider)
                return Back("signin.sso_away");

            if (await ExchangeAsync(provider, settings, secret, code, way.Verifier, ReturnAddress(context), clients, logger, ct) is not { } idToken)
                return Back("signin.sso_failed");
            var result = await new JsonWebTokenHandler { MapInboundClaims = false }.ValidateTokenAsync(idToken, new TokenValidationParameters
            {
                ValidIssuer = provider.Issuer, ValidAudience = settings.ClientId, IssuerSigningKeys = provider.SigningKeys, ClockSkew = TimeSpan.FromMinutes(2),
                RequireSignedTokens = true, RequireExpirationTime = true, ValidAlgorithms = [SecurityAlgorithms.RsaSha256, SecurityAlgorithms.RsaSha384, SecurityAlgorithms.RsaSha512, SecurityAlgorithms.RsaSsaPssSha256, SecurityAlgorithms.EcdsaSha256, SecurityAlgorithms.EcdsaSha384],
            });
            if (!result.IsValid || result.SecurityToken is not JsonWebToken token || !Same(way.Nonce, Claim(token, "nonce") ?? ""))
            {
                logger.LogWarning(result.Exception, "The answer of the sign-in provider of customer {Tenant} was refused.", way.Company);
                // The provider may have changed its keys.
                Providers.GetValueOrDefault(settings.Authority)?.RequestRefresh();
                return Back("signin.sso_failed");
            }
            // An address that the provider has not checked could belong to anybody.
            var name = settings.Claim == "email" && string.Equals(Claim(token, "email_verified"), "false", StringComparison.OrdinalIgnoreCase) ? null : Claim(token, settings.Claim);
            if (await service.SignInThroughProviderAsync(token.Subject, name, ct) is not { } account)
                return Back("signin.sso_unknown");
            // The token itself must not stand in an address. The page changes this ticket for it, from the same browser and within a minute.
            var browser = Random();
            Remember(context, browser, TicketTime);
            var ticket = box.Seal(JsonSerializer.Serialize(new Ticket(way.Company, account.UserName, account.Stamp, browser, clock.GetUtcNow() + TicketTime)), TicketPurpose);
            return Results.Redirect("/#sso=" + Uri.EscapeDataString(ticket));
        });

        sso.MapPost("/ticket", async (TicketBody body, HttpContext context, SecretBox box, TimeProvider clock, SigningCredentials credentials, CancellationToken ct) =>
        {
            var ticket = Read<Ticket>(box, body.Ticket, TicketPurpose);
            var browser = context.Request.Cookies[Cookie];
            Forget(context);
            if (ticket is null || ticket.Until < clock.GetUtcNow() || !Same(ticket.Browser, browser ?? "") || SignIn.Enter(context, ticket.Company) is null)
                throw new DomainException("signin.sso_failed", "The sign-in did not work. Please try again.");
            var account = await context.RequestServices.GetRequiredService<HrmsDbContext>().Set<Account>().SingleOrDefaultAsync(a => a.UserName == ticket.UserName && a.Stamp == ticket.Stamp && a.IsActive, ct) ?? throw new DomainException("signin.sso_failed", "The sign-in did not work. Please try again.");
            return new { Token = await SignIn.TokenAsync(ticket.Company, account, context.RequestServices.GetRequiredService<AccountService>(), credentials, ct) };
        });
    }

    private static async Task<string?> ExchangeAsync(OpenIdConnectConfiguration provider, SsoData settings, string secret, string code, string verifier, string address, IHttpClientFactory clients, ILogger logger, CancellationToken ct)
    {
        try
        {
            using var client = clients.CreateClient(Outside.Client);
            using var answer = await client.PostAsync(provider.TokenEndpoint, new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["grant_type"] = "authorization_code", ["code"] = code, ["redirect_uri"] = address, ["client_id"] = settings.ClientId, ["client_secret"] = secret, ["code_verifier"] = verifier,
            }), ct);
            if (answer.IsSuccessStatusCode)
                return new OpenIdConnectMessage(await answer.Content.ReadAsStringAsync(ct)).IdToken;
            logger.LogWarning("The sign-in provider refused the code with {Status}.", (int)answer.StatusCode);
        }
        catch (Exception e) when (!ct.IsCancellationRequested && (e is HttpRequestException or TaskCanceledException or JsonException or ArgumentException))
        {
            logger.LogWarning(e, "The sign-in provider could not be asked.");
        }
        return null;
    }

    private static async Task<OpenIdConnectConfiguration?> ProviderAsync(SsoData settings, IHttpClientFactory clients, ILogger logger, CancellationToken ct)
    {
        try
        {
            var provider = await Providers.GetOrAdd(settings.Authority, authority => new(
                authority + "/.well-known/openid-configuration", new OpenIdConnectConfigurationRetriever(), new HttpDocumentRetriever(clients.CreateClient(Outside.Client)) { RequireHttps = true })).GetConfigurationAsync(ct);
            // Both come from the provider and are called or shown, so they must be encrypted as well.
            return provider.AuthorizationEndpoint?.StartsWith("https://", StringComparison.OrdinalIgnoreCase) == true && provider.TokenEndpoint?.StartsWith("https://", StringComparison.OrdinalIgnoreCase) == true ? provider : null;
        }
        catch (Exception e) when (!ct.IsCancellationRequested)
        {
            logger.LogWarning(e, "The settings of the sign-in provider could not be read.");
            return null;
        }
    }

    public static string ReturnAddress(HttpContext context) =>
        (context.RequestServices.GetRequiredService<TenantCatalog>().All.GetValueOrDefault(context.User.FindFirst(TokenUser.TenantClaim)?.Value ?? "")?.Link("") ?? $"{context.Request.Scheme}://{context.Request.Host}") + "/api/v1/sso/callback";

    private static IResult Back(string problem) => Results.Redirect("/#sso-problem=" + problem);

    private static T? Read<T>(SecretBox box, string? text, string purpose) where T : class => box.Open(text, purpose) is { } json ? JsonSerializer.Deserialize<T>(json) : null;
    private static string? Claim(JsonWebToken token, string name) => token.TryGetClaim(name, out var claim) ? claim.Value : null;
    private static string Random() => Base64UrlEncoder.Encode(RandomNumberGenerator.GetBytes(32));
    private static bool Same(string a, string b) => CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(a), Encoding.UTF8.GetBytes(b));

    // Lax: the browser comes back from another site and must bring it along.
    private static void Remember(HttpContext context, string value, TimeSpan time) => context.Response.Cookies.Append(Cookie, value,
        new() { HttpOnly = true, Secure = context.Request.IsHttps, SameSite = SameSiteMode.Lax, Path = "/api/v1/sso", MaxAge = time, IsEssential = true });

    private static void Forget(HttpContext context) => context.Response.Cookies.Delete(Cookie, new() { Path = "/api/v1/sso" });
}
