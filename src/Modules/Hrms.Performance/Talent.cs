using Hrms.Contracts;
using Hrms.Platform;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;

namespace Hrms.Performance;

/// <summary>What the manager or HR thinks somebody can still become. Never shown to the person: it is an opinion about the future, not a mark.</summary>
[Confidential(Roles.HrAdmin, Roles.HrHead)]
public sealed class Potential(Guid employmentId) : TenantEntity
{
    public Guid EmploymentId { get; private set; } = employmentId;
    /// <summary>1 to 3: in the right place now, can grow in it, ready for much more.</summary>
    [Sensitive] public int Level { get; private set; }
    [Sensitive] public string? Note { get; private set; }
    public DateOnly On { get; private set; }
    public string ByName { get; private set; } = "";

    public void Set(int level, string? note, DateOnly on, string by)
    {
        if (level is < 1 or > 3)
            throw new DomainException("skills.potential", "Choose one of the three steps.");
        (Level, Note, On, ByName) = (level, PerformanceModule.Long(note), on, by);
    }
}

public sealed record Agreed(string What, bool IsDone);

/// <summary>What was said in one of the regular talks between a manager and somebody of the team.</summary>
public sealed class Talk(Guid employmentId, Guid leaderId) : TenantEntity
{
    public Guid EmploymentId { get; private set; } = employmentId;
    public Guid LeaderId { get; private set; } = leaderId;
    public DateOnly On { get; private set; }
    /// <summary>Both read this.</summary>
    [Sensitive] public string Text { get; private set; } = "";
    /// <summary>Only the manager who wrote it reads this.</summary>
    [Sensitive] public string? Own { get; private set; }
    public List<Agreed> Steps { get; internal set; } = [];
    public DateOnly? NextOn { get; private set; }
    /// <summary>What the employee adds.</summary>
    [Sensitive] public string? Answer { get; internal set; }

    public void Set(TalkNoteBody b, DateOnly today)
    {
        if (b.On > today || b.On < today.AddYears(-1) || b.NextOn <= b.On || b.NextOn > today.AddYears(1) || b.Steps?.Count > 20)
            throw new DomainException("performance.talk", "The talk was today or before, and the next one comes after it.");
        (On, Text, Own, NextOn) = (b.On, PerformanceModule.Text(b.Text, 2000), PerformanceModule.Long(b.Own), b.NextOn);
        Steps = (b.Steps ?? []).Select(s => s with { What = PerformanceModule.Text(s.What) }).ToList();
    }
}

public sealed record TalkNoteBody(Guid EmploymentId, DateOnly On, string? Text, string? Own, List<Agreed>? Steps, DateOnly? NextOn);

/// <summary>For the salary-rise plan: the ratings of the last cycle that is closed.</summary>
internal sealed class LatestRatings(HrmsDbContext db, ICurrentUser user) : IRatings
{
    public async Task<Ratings?> LatestAsync(CancellationToken ct)
    {
        if (await db.Set<Cycle>().AsNoTracking().Where(c => c.State == CycleState.Closed).OrderByDescending(c => c.To).FirstOrDefaultAsync(ct) is not { } cycle)
            return null;
        var scale = (await db.Set<PerformanceSettings>().AsNoTracking().SingleAsync(ct)).Data.Ratings;
        var of = await db.Set<Review>().AsNoTracking().Where(r => r.CycleId == cycle.Id && r.Final != null).ToDictionaryAsync(r => r.EmploymentId, r => r.Final!.Value, ct);
        return new(cycle.Name, scale.OrderBy(s => s.Value).Select(s => new RatingStep(s.Value, user.Language == "bn" ? s.NameBn ?? s.Name : s.Name)).ToList(), of);
    }
}

/// <summary>The next talk that a manager promised.</summary>
internal sealed class DueTalks(HrmsDbContext db, ICurrentUser user, IEmployeeDirectory employees) : IOpenMatters
{
    public async Task<IReadOnlyList<Matter>> MattersAsync(DateOnly until, CancellationToken ct)
    {
        if (user.EmploymentId is not { } me)
            return [];
        var team = await employees.TeamAsync(me, ct);
        // Only the last talk with each person counts: the one after it settles the day.
        var due = (await db.Set<Talk>().AsNoTracking().Where(t => t.LeaderId == me && team.Contains(t.EmploymentId)).Select(t => new { t.EmploymentId, t.On, t.NextOn }).ToListAsync(ct))
            .GroupBy(t => t.EmploymentId).Select(g => g.MaxBy(t => t.On)!).Where(t => t.NextOn <= until).ToList();
        var names = await employees.NamesAsync(due.Select(d => d.EmploymentId).ToList(), ct);
        return due.Select(d => new Matter("Talk", names.GetValueOrDefault(d.EmploymentId, ""), null, null, d.NextOn!.Value, "/performance?tab=talks")).ToList();
    }
}

/// <summary>Jobs that are hard to lose and for which nobody could take over today. HR said how much the loss would hurt.</summary>
internal sealed class JobsWithoutSuccessor(HrmsDbContext db, ICurrentUser user, IPositionDirectory positions, IEmployeeDirectory employees, BusinessCalendar calendar) : IOpenMatters
{
    public async Task<IReadOnlyList<Matter>> MattersAsync(DateOnly until, CancellationToken ct)
    {
        if (!user.IsInRole(Roles.HrAdmin) && !user.IsInRole(Roles.HrHead))
            return [];
        var plans = await db.Set<SuccessionPlan>().AsNoTracking().Where(p => p.Risk == LossRisk.High).ToListAsync(ct);
        var left = await employees.LeftAsync(plans.SelectMany(p => p.Successors.Select(s => s.EmploymentId)).Distinct().ToList(), ct);
        var bare = plans.Where(p => !p.Successors.Any(s => s.Readiness == Readiness.Now && !left.Contains(s.EmploymentId))).ToList();
        var found = await positions.GetAsync(bare.Select(p => p.PositionId).ToList(), ct);
        return bare.Where(p => found.ContainsKey(p.PositionId)).Select(p => new Matter("NoSuccessor", found[p.PositionId].Title, null, null, calendar.Today, "/skills?tab=succession")).ToList();
    }
}

internal static class TalentEndpoints
{
    private sealed record PotentialBody(int Level, string? Note);
    private sealed record AnswerBody(string? Answer);
    private sealed record StepDoneBody(int Index, bool IsDone);

    /// <summary>Cuts the scale of the ratings into three equal parts: low, middle, high.</summary>
    public static int Third(int rating, int most) => most <= 1 ? 2 : Math.Clamp((int)Math.Ceiling((rating - 0.5) * 3 / most), 1, 3);

    public static void MapTalent(this RouteGroupBuilder skills)
    {
        // How well somebody works against what they can become.
        skills.MapGet("/nine-box", async (HrmsDbContext db, IRatings ratings, IEmployeeDirectory employees, BusinessCalendar calendar, ICurrentUser user, CancellationToken ct, Guid? departmentId = null) =>
        {
            var people = (await SkillEndpoints.MatrixPeopleAsync(departmentId, employees, calendar, user, ct)).Where(p => p.Id != user.EmploymentId).ToList();
            var (latest, potential) = (await ratings.LatestAsync(ct), await db.Set<Potential>().AsNoTracking().ToDictionaryAsync(p => p.EmploymentId, ct));
            return new
            {
                latest?.Cycle,
                People = people.Select(p =>
                {
                    var (rating, own) = (latest is not null && latest.Of.TryGetValue(p.Id, out var r) ? r : (int?)null, potential.GetValueOrDefault(p.Id));
                    return new
                    {
                        p.Id, p.EmployeeNo, p.FullName, p.Position, p.Department, Rating = latest?.Scale.FirstOrDefault(s => s.Value == rating)?.Name, Performance = rating is { } x ? Third(x, latest!.Scale.Count) : (int?)null,
                        Potential = own?.Level, own?.Note, own?.On, own?.ByName,
                    };
                }),
            };
        });
        skills.MapPut("/people/{id:guid}/potential", async (Guid id, PotentialBody body, HrmsDbContext db, GoalService goals, BusinessCalendar calendar, ICurrentUser user, CancellationToken ct) =>
        {
            if ((await goals.StandingAsync(id, ct)).IsSelf)
                throw new ForbiddenException("Somebody else has to do this for you.");
            var potential = await db.Set<Potential>().SingleOrDefaultAsync(p => p.EmploymentId == id, ct);
            if (potential is null)
                db.Add(potential = new Potential(id));
            potential.Set(body.Level, body.Note, calendar.Today, user.DisplayName);
            await db.SaveChangesAsync(ct);
            return new { Id = id };
        });
    }

    public static void MapTalks(this RouteGroupBuilder performance)
    {
        // Those that the caller led, and those about the caller. HR does not read them: people would stop writing.
        performance.MapGet("/talks", async (HrmsDbContext db, IEmployeeDirectory employees, ICurrentUser user, CancellationToken ct) =>
        {
            var me = user.EmploymentId ?? throw new ForbiddenException("Only an employee can do this.");
            var talks = await db.Set<Talk>().AsNoTracking().Where(t => t.EmploymentId == me || t.LeaderId == me).OrderByDescending(t => t.On).Take(500).ToListAsync(ct);
            var team = await employees.TeamAsync(me, ct);
            var names = await employees.NamesAsync(talks.SelectMany(t => new[] { t.EmploymentId, t.LeaderId }).Concat(team).Distinct().ToList(), ct);
            return new
            {
                Team = team.Select(p => new { Id = p, Name = names.GetValueOrDefault(p), Last = talks.Where(t => t.EmploymentId == p && t.LeaderId == me).Max(t => (DateOnly?)t.On) }).OrderBy(p => p.Last ?? DateOnly.MinValue),
                Talks = talks.Select(t => new
                {
                    t.Id, t.EmploymentId, Employee = names.GetValueOrDefault(t.EmploymentId), Leader = names.GetValueOrDefault(t.LeaderId), IsMine = t.EmploymentId == me, t.On, t.Text, Own = t.LeaderId == me ? t.Own : null, t.Steps, t.NextOn, t.Answer,
                }),
            };
        });
        performance.MapPost("/talks", async (TalkNoteBody body, HrmsDbContext db, GoalService goals, INotifications notifications, BusinessCalendar calendar, ICurrentUser user, CancellationToken ct) =>
        {
            if (!(await goals.StandingAsync(body.EmploymentId, ct)).IsManager)
                throw new ForbiddenException("Only the manager writes down a talk.");
            var talk = new Talk(body.EmploymentId, user.EmploymentId!.Value);
            talk.Set(body, calendar.Today);
            db.Add(talk);
            await notifications.SendAsync(new("Talk", "", user.DisplayName, "/performance?tab=talks"), [body.EmploymentId], ct);
            await db.SaveChangesAsync(ct);
            return Results.Json(new { talk.Id }, statusCode: StatusCodes.Status201Created);
        });
        performance.MapPut("/talks/{id:guid}", (Guid id, TalkNoteBody body, HrmsDbContext db, BusinessCalendar calendar, ICurrentUser user, CancellationToken ct) =>
            ChangeAsync(id, talk => talk.LeaderId == user.EmploymentId, talk => talk.Set(body, calendar.Today), db, ct));
        performance.MapPost("/talks/{id:guid}/answer", (Guid id, AnswerBody body, HrmsDbContext db, ICurrentUser user, CancellationToken ct) =>
            ChangeAsync(id, talk => talk.EmploymentId == user.EmploymentId, talk => talk.Answer = PerformanceModule.Long(body.Answer), db, ct));
        performance.MapPost("/talks/{id:guid}/step", (Guid id, StepDoneBody body, HrmsDbContext db, ICurrentUser user, CancellationToken ct) =>
            ChangeAsync(id, talk => (talk.EmploymentId == user.EmploymentId || talk.LeaderId == user.EmploymentId) && body.Index >= 0 && body.Index < talk.Steps.Count,
                talk => talk.Steps = talk.Steps.Select((s, i) => i == body.Index ? s with { IsDone = body.IsDone } : s).ToList(), db, ct));
    }

    private static async Task<object> ChangeAsync(Guid id, Func<Talk, bool> may, Action<Talk> change, HrmsDbContext db, CancellationToken ct)
    {
        var talk = await db.Set<Talk>().SingleOrDefaultAsync(t => t.Id == id, ct);
        if (talk is null || !may(talk))
            throw new NotFoundException("Talk");
        change(talk);
        await db.SaveChangesAsync(ct);
        return new { Id = id };
    }
}
