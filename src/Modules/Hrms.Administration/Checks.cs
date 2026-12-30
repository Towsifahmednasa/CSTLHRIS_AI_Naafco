using Hrms.Contracts;
using Hrms.Platform;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Hrms.Administration;

/// <summary>Somebody has looked at this step of the setup and is content.</summary>
public sealed record SetupMark(string Key, string ByName, DateOnly On);

public sealed record MarkBody(bool IsDone);

internal sealed class CompanySteps(HrmsDbContext db) : ISetupSteps
{
    public async Task<IReadOnlyList<SetupStep>> StepsAsync(CancellationToken ct)
    {
        var data = (await db.Set<CompanyProfile>().AsNoTracking().SingleOrDefaultAsync(ct))?.Data;
        return
        [
            new(10, "company", data is { Name: not null, Address: not null }, "/company"), new(11, "logo", await db.Set<CompanyLogo>().AnyAsync(ct), "/company"),
            new(12, "areas", null, "/company?tab=parts"), new(91, "email", null, "/system"),
        ];
    }
}

/// <summary>The way of a new company to its first day with the program, and the look at the quality of the records afterwards.</summary>
internal static class CheckEndpoints
{
    private static readonly string[] Keepers = [Roles.Administrator, Roles.HrAdmin, Roles.HrHead, Roles.Payroll];

    public static void MapChecks(this IEndpointRouteBuilder api)
    {
        var setup = api.MapGroup("/setup").WithTags("Setup");
        setup.MapGet("/", async (IServiceProvider services, HrmsDbContext db, ICurrentUser user, CancellationToken ct) =>
        {
            user.RequireRole(Keepers);
            var profile = await db.Set<CompanyProfile>().AsNoTracking().SingleOrDefaultAsync(ct);
            var marks = profile?.SetupMarks.ToDictionary(m => m.Key) ?? [];
            return (await StepsAsync(services, profile, ct)).Select(s => new { s.Key, s.Link, s.Count, IsSeen = s.IsDone is null, IsDone = s.IsDone == true || marks.ContainsKey(s.Key), Mark = marks.GetValueOrDefault(s.Key) });
        });

        // For what only a person can judge, and for what a company does not need.
        setup.MapPut("/{key}", async (string key, MarkBody body, IServiceProvider services, Company company, HrmsDbContext db, ICurrentUser user, BusinessCalendar calendar, CancellationToken ct) =>
        {
            user.RequireRole(Keepers);
            var profile = await db.Set<CompanyProfile>().SingleOrDefaultAsync(ct);
            if ((await StepsAsync(services, profile, ct)).All(s => s.Key != key))
                throw new NotFoundException("Step");
            if (profile is null)
                db.Add(profile = new CompanyProfile());
            profile.Mark(key, body.IsDone ? new(key, user.DisplayName, calendar.Today) : null);
            await company.SaveAsync(ct);
            return new { Key = key };
        });

        // In no area, like the open matters: only the fixed roles count, because it looks into several modules at once.
        var check = api.MapGroup("/data-check").WithTags("Data check");
        check.MapGet("/", async (IServiceProvider services, IEmployeeDirectory employees, ICompany company, ICurrentUser user, CancellationToken ct) =>
        {
            var flaws = await FlawsAsync(services, company, user, ct);
            return new { People = (await employees.EveryoneAsync(ct)).Count, Kinds = flaws.GroupBy(f => f.Kind).Select(g => new { Kind = g.Key, Count = g.Count(), Items = g.Take(500).Select(f => new { f.Name, f.Link, f.Other }) }) };
        });
        check.MapGet("/export.xlsx", async (IServiceProvider services, ICompany company, ICurrentUser user, CancellationToken ct) =>
            Excel.File("data-check", ["Kind", "Name", "Same as, or who"], (await FlawsAsync(services, company, user, ct)).Select(f => new object?[] { f.Kind, f.Name, f.Other })));
    }

    private static async Task<List<SetupStep>> StepsAsync(IServiceProvider services, CompanyProfile? profile, CancellationToken ct)
    {
        var (off, all) = ((IReadOnlySet<string>)(profile?.OffAreas.ToHashSet() ?? []), new List<SetupStep>());
        foreach (var source in services.GetServices<ISetupSteps>().Where(s => !Areas.IsOff(s.GetType(), off)))
            all.AddRange(await source.StepsAsync(ct));
        return all.OrderBy(s => s.Order).ToList();
    }

    private static async Task<List<Flaw>> FlawsAsync(IServiceProvider services, ICompany company, ICurrentUser user, CancellationToken ct)
    {
        user.RequireRole(Roles.HrAdmin, Roles.HrHead, Roles.Payroll);
        var (off, all) = (await company.OffAsync(ct), new List<Flaw>());
        foreach (var source in services.GetServices<IDataCheck>().Where(s => !Areas.IsOff(s.GetType(), off)))
            all.AddRange(await source.FlawsAsync(ct));
        return all;
    }
}
