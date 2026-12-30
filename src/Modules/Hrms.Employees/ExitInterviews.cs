using System.Text.Json.Serialization;
using Hrms.Contracts;
using Hrms.Platform;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;

namespace Hrms.Employees;

[JsonConverter(typeof(JsonStringEnumConverter<ExitCause>))]
public enum ExitCause { Pay, Growth, Manager, Workload, WorkContent, Team, Conditions, Commute, Family, Health, Study, OtherOffer, Abroad, Other }

[JsonConverter(typeof(JsonStringEnumConverter<ExitTopic>))]
public enum ExitTopic { Work, Manager, Pay, Growth, Team, Conditions }

/// <param name="Main">What weighed most. The others only helped to decide.</param>
/// <param name="Ratings">From 1, very bad, to 5, very good.</param>
public sealed record ExitAnswers(
    ExitCause Main, List<ExitCause> Others, Dictionary<ExitTopic, int> Ratings, bool? WouldRecommend, bool? WouldReturn, string? NextEmployer, string? Liked, string? ToImprove, string? Other)
{
    public ExitAnswers Checked()
    {
        if (!Enum.IsDefined(Main) || Others is null || !Others.All(Enum.IsDefined) || Ratings is null || Ratings.Any(r => !Enum.IsDefined(r.Key) || r.Value is < 1 or > 5))
            throw new DomainException("exit.answers", "Choose the main reason, and give 1 to 5 for each point.");
        return this with
        {
            Others = Others.Where(o => o != Main).Distinct().ToList(), NextEmployer = Words.Optional(NextEmployer), Liked = Words.Optional(Liked, 2000), ToImprove = Words.Optional(ToImprove, 2000), Other = Words.Optional(Other, 2000),
        };
    }
}

/// <summary>Why somebody leaves, in their own words. The manager never reads it.</summary>
[Confidential(Roles.HrAdmin, Roles.HrHead)]
public sealed class ExitInterview(Guid employmentId) : TenantEntity
{
    public Guid EmploymentId { get; private set; } = employmentId;
    [Sensitive] public ExitAnswers Answers { get; internal set; } = new(ExitCause.Other, [], [], null, null, null, null, null, null);
    public DateOnly HeldOn { get; internal set; }
    public string ByName { get; internal set; } = "";
    public bool IsByEmployee { get; internal set; }
}

internal static class ExitEndpoints
{
    /// <summary>Fewer talks than this say nothing about a department, but a lot about one person.</summary>
    private const int Smallest = 3;

    public static void MapExits(this IEndpointRouteBuilder employees)
    {
        employees.MapGet("/{id:guid}/exit", async (Guid id, EmployeeService service, HrmsDbContext db, ICurrentUser user, CancellationToken ct) =>
        {
            var employment = await service.LoadPrivateAsync(id, ct);
            var held = await db.Set<ExitInterview>().AsNoTracking().SingleOrDefaultAsync(x => x.EmploymentId == id, ct);
            return new { employment.LastDay, held?.Answers, held?.HeldOn, held?.ByName, CanWrite = employment.LastDay is not null && (user.EmploymentId == id ? held is null or { IsByEmployee: true } : await service.IsHrOfAsync(id, ct, true)) };
        });

        // The person writes it alone, or HR during the talk. What HR wrote the person cannot change any more.
        employees.MapPut("/{id:guid}/exit", async (Guid id, ExitAnswers body, EmployeeService service, HrmsDbContext db, ICurrentUser user, BusinessCalendar calendar, CancellationToken ct) =>
        {
            var employment = await service.LoadPrivateAsync(id, ct);
            var own = user.EmploymentId == id;
            if (!own)
                await service.RequireEntryAsync(id, ct);
            if (employment.LastDay is null)
                throw new DomainException("exit.stays", "This employee has no last working day.");
            var held = await db.Set<ExitInterview>().SingleOrDefaultAsync(x => x.EmploymentId == id, ct);
            if (own && held is { IsByEmployee: false })
                throw new ConflictException("HR has written this talk down already. Tell HR what should change.");
            if (held is null)
                db.Add(held = new ExitInterview(id));
            (held.Answers, held.HeldOn, held.ByName, held.IsByEmployee) = (body.Checked(), calendar.Today, user.DisplayName, own);
            await db.SaveChangesAsync(ct);
            return new { held.Id };
        });

        employees.MapGet("/exits", async (int year, Leavers leavers, HrmsDbContext db, ICurrentUser user, CancellationToken ct) => await SummaryAsync(year, leavers, db, user, ct));

        employees.MapGet("/exits.xlsx", async (int year, Leavers leavers, HrmsDbContext db, ICurrentUser user, CancellationToken ct) =>
        {
            user.RequireRole(Roles.HrAdmin, Roles.HrHead);
            var (people, talks) = await OfYearAsync(year, leavers, db, ct);
            return Excel.File($"leavers-{year}", ["Employee no.", "Name", "Department", "Position", "Hire date", "Last day", "Reason on file", "Main reason", "Other reasons", .. Enum.GetNames<ExitTopic>(), "Would recommend", "Would return", "Next employer", "Liked", "To improve"],
                people.Select(p =>
                {
                    var a = talks.GetValueOrDefault(p.Id)?.Answers;
                    return (object?[])[p.EmployeeNo, p.FullName, p.Department, p.Position, p.HireDate, p.LastDay, p.ReasonCode, a?.Main.ToString(), a is null ? null : string.Join(", ", a.Others), .. Enum.GetValues<ExitTopic>().Select(t => a?.Ratings.TryGetValue(t, out var r) == true ? (object?)r : null),
                        YesNo(a?.WouldRecommend), YesNo(a?.WouldReturn), a?.NextEmployer, a?.Liked, a?.ToImprove];
                }));
        });
    }

    private static string? YesNo(bool? value) => value is { } v ? v ? "yes" : "no" : null;

    private static async Task<(List<Leaver> People, Dictionary<Guid, ExitInterview> Talks)> OfYearAsync(int year, Leavers leavers, HrmsDbContext db, CancellationToken ct)
    {
        if (year is < 2000 or > 2100)
            throw new DomainException("exit.year", "Choose a year.");
        var people = (await leavers.SinceAsync(new DateOnly(year, 1, 1), null, ct)).Where(l => l.LastDay.Year == year).ToList();
        var ids = people.Select(p => p.Id).ToList();
        return (people, await db.Set<ExitInterview>().AsNoTracking().Where(x => ids.Contains(x.EmploymentId)).ToDictionaryAsync(x => x.EmploymentId, ct));
    }

    private static async Task<object> SummaryAsync(int year, Leavers leavers, HrmsDbContext db, ICurrentUser user, CancellationToken ct)
    {
        user.RequireRole(Roles.HrAdmin, Roles.HrHead);
        var (people, talks) = await OfYearAsync(year, leavers, db, ct);
        var answers = talks.Values.Select(t => t.Answers).ToList();
        var names = await db.Set<EventReason>().AsNoTracking().Where(r => r.Event == EmployeeEvent.Separation).ToListAsync(ct);
        double? Average(IEnumerable<ExitAnswers> of, ExitTopic topic) => of.Where(a => a.Ratings.ContainsKey(topic)).Select(a => (double?)a.Ratings[topic]).Average() is { } v ? Math.Round(v, 1) : null;
        int? Share(Func<ExitAnswers, bool?> of) => answers.Select(of).OfType<bool>().ToList() is { Count: > 0 } said ? (int)Math.Round(100.0 * said.Count(x => x) / said.Count) : null;
        return new
        {
            Left = people.Count, Held = answers.Count,
            OnFile = people.GroupBy(p => p.ReasonCode).Select(g => new { Name = names.FirstOrDefault(n => n.Code == g.Key) is { } r ? user.Language == "bn" ? r.NameBn ?? r.Name : r.Name : g.Key ?? "–", Count = g.Count() }).OrderByDescending(r => r.Count),
            Causes = Enum.GetValues<ExitCause>().Select(c => new { Cause = c, Main = answers.Count(a => a.Main == c), Others = answers.Count(a => a.Others.Contains(c)) }).Where(c => c.Main + c.Others > 0).OrderByDescending(c => c.Main).ThenByDescending(c => c.Others),
            Ratings = Enum.GetValues<ExitTopic>().Select(t => new { Topic = t, Average = Average(answers, t) }), Recommend = Share(a => a.WouldRecommend), Return = Share(a => a.WouldReturn),
            Departments = people.GroupBy(p => p.Department).OrderByDescending(g => g.Count()).Select(g =>
            {
                var said = g.Select(p => talks.GetValueOrDefault(p.Id)?.Answers).OfType<ExitAnswers>().ToList();
                return new { Department = g.Key, Left = g.Count(), Held = said.Count, Main = said.Count >= Smallest ? said.GroupBy(a => a.Main).MaxBy(c => c.Count())!.Key : (ExitCause?)null };
            }),
            Missing = people.Where(p => !talks.ContainsKey(p.Id)).Take(50).Select(p => new { p.Id, p.FullName, p.LastDay }),
        };
    }
}
