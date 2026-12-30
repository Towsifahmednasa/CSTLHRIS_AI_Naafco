using System.Security.Claims;
using Hrms.Contracts;
using Hrms.Platform;

namespace Hrms.WebApi;

/// <summary>Says of every address which area it belongs to. Own roles and the switches of the company count by that.</summary>
internal static class Access
{
    private const string GrantClaim = "grant";
    private const string Prefix = "/api/v1";

    public static ClaimsIdentity Identity(IReadOnlyList<Grant> grants) => new(grants.Select(g => new Claim(GrantClaim, $"{g.Area}|{g.Role}|{(g.CanChange ? "change" : "read")}|{(g.Positions is null ? "" : "," + string.Join(',', g.Positions))}")));

    /// <summary>Only from the identity that this program added itself, never from a claim that came in a token.</summary>
    public static IEnumerable<Grant> Grants(ClaimsPrincipal user) => user.Identities.Skip(1).SelectMany(i => i.FindAll(GrantClaim)).Select(c => c.Value.Split('|')).Select(p => new Grant(p[0], p[1], p[2] == "change", p[3].Length == 0 ? null : p[3].Split(',', StringSplitOptions.RemoveEmptyEntries).Select(Guid.Parse).ToList()));

    public static bool OnlyReads(HttpContext context) => HttpMethods.IsGet(context.Request.Method) || HttpMethods.IsHead(context.Request.Method) || context.GetEndpoint()?.Metadata.GetMetadata<OnlyAsks>() is not null;

    public static void MarkAreas(this RouteGroupBuilder api) => ((IEndpointConventionBuilder)api).Finally(endpoint =>
    {
        if (endpoint is RouteEndpointBuilder { RoutePattern.RawText: { } path } && Areas.OfPath(path[Prefix.Length..]) is { } area)
            endpoint.Metadata.Add(area);
    });

    /// <summary>Nothing of a part that the company has switched off answers, also not to somebody who kept the address.</summary>
    public static void UseCompanySwitches(this WebApplication app) => app.Use(async (context, next) =>
    {
        if (context.GetEndpoint()?.Metadata.GetMetadata<ProgramArea>() is { CanBeOff: true } area && context.User.HasClaim(c => c.Type == TokenUser.TenantClaim)
            && (await context.RequestServices.GetRequiredService<ICompany>().OffAsync(context.RequestAborted)).Contains(area.Key))
            throw new DomainException("area.off", "Your company has switched this part off.");
        await next(context);
    });
}
