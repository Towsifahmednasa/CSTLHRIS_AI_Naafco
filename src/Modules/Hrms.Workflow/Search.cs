using Hrms.Contracts;
using Hrms.Platform;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Hrms.Workflow;

/// <summary>Requests by the name of whom they concern or who sent them.</summary>
internal sealed class RequestSearch(HrmsDbContext db, WorkflowService service, BusinessCalendar calendar) : ISearch
{
    public async Task<IReadOnlyList<Found>> FindAsync(string text, int most, CancellationToken ct)
    {
        var seats = await service.SeatsAsync(ct);
        var fits = await db.Set<WorkflowRequest>().AsNoTracking().Include(r => r.Tasks).Where(r => r.SubjectName.Contains(text) || r.RequestedByName.Contains(text))
            .OrderByDescending(r => r.RequestedAt).Take(300).ToListAsync(ct);
        return fits.Where(r => service.CanOpen(r, seats)).Take(most).Select(r => new Found("Request", r.TransactionType, r.SubjectName, $"/approvals/{r.Id}", DateOnly.FromDateTime(calendar.Local(r.RequestedAt)))).ToList();
    }
}

internal static class SearchEndpoints
{
    private const int Most = 5;

    /// <summary>One box over all modules. Like the list of late work it is in no area.</summary>
    public static void MapSearch(this IEndpointRouteBuilder api) =>
        api.MapGet("/search", async (string text, IServiceProvider services, ICompany company, CancellationToken ct) =>
        {
            var wanted = text.Trim();
            var found = new List<Found>();
            if (wanted.Length is < 2 or > 100)
                return found;
            var off = await company.OffAsync(ct);
            foreach (var source in services.GetServices<ISearch>().Where(s => !Areas.IsOff(s.GetType(), off)))
                found.AddRange(await source.FindAsync(wanted, Most, ct));
            return found;
        }).WithTags("Search");
}
