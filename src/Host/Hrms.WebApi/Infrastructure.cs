using System.Security.Claims;
using Hrms.Platform;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace Hrms.WebApi;

internal sealed class TokenUser(IHttpContextAccessor accessor) : ICurrentUser
{
    public const string TenantClaim = "tenant";

    private ClaimsPrincipal Principal => accessor.HttpContext?.User
        ?? throw new InvalidOperationException("There is no request, so there is no user.");

    public string TenantId => Required(TenantClaim);
    public string UserId => Required("sub");
    public string DisplayName => Principal.FindFirstValue("name") is { Length: > 0 } name ? name : UserId;
    public Guid? EmploymentId => Guid.TryParse(Principal.FindFirstValue("employment"), out var id) ? id : null;
    public string Language => accessor.HttpContext!.Request.Headers.AcceptLanguage.ToString().StartsWith("bn", StringComparison.OrdinalIgnoreCase) ? "bn" : "en";

    /// <summary>A fixed role counts everywhere. What an own role allows counts only in its area, and perhaps only for reading.</summary>
    public bool IsInRole(string role) => Principal.IsInRole(role) || GrantsHere().Any(g => g.Role == role && g.Positions is null);

    public IReadOnlyCollection<Guid> PositionsAs(params string[] roles) => GrantsHere().Where(g => roles.Contains(g.Role)).SelectMany(g => g.Positions ?? []).ToHashSet();

    private IEnumerable<Grant> GrantsHere() => accessor.HttpContext!.GetEndpoint()?.Metadata.GetMetadata<ProgramArea>() is { } area
        ? Access.Grants(Principal).Where(g => g.Area == area.Key && (g.CanChange || Access.OnlyReads(accessor.HttpContext!))) : [];

    private string Required(string claim) => Principal.FindFirstValue(claim) is { Length: > 0 } value
        ? value : throw new ForbiddenException("The sign-in token is incomplete.");
}

/// <summary>Turns known errors into clear answers. Anything else is logged and answered without details.</summary>
internal sealed class ErrorHandler(IProblemDetailsService problems) : IExceptionHandler
{
    public async ValueTask<bool> TryHandleAsync(HttpContext context, Exception exception, CancellationToken ct)
    {
        var (status, code, detail) = exception switch
        {
            DomainException e => (422, e.Code, e.Message),
            NotFoundException e => (404, "not_found", e.Message),
            ForbiddenException e => (403, "forbidden", e.Message),
            ConflictException e => (409, "conflict", e.Message),
            DbUpdateConcurrencyException => (409, "conflict", "Somebody else changed this record. Read it again and retry."),
            DbUpdateException { InnerException: SqlException { Number: 2601 or 2627 } } => (409, "duplicate", "A record with the same code already exists."),
            SqlException { Number: 1205 or 51205 } or DbUpdateException { InnerException: SqlException { Number: 1205 } }
                => (409, "conflict", "The system was busy with the same record. Try again."),
            _ => (0, "", ""),
        };
        if (status == 0)
            return false;
        context.Response.StatusCode = status;
        return await problems.TryWriteAsync(new ProblemDetailsContext
        {
            HttpContext = context,
            ProblemDetails = new ProblemDetails { Status = status, Detail = detail, Extensions = { ["code"] = code } },
        });
    }
}
