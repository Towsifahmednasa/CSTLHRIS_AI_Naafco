using Hrms.Contracts;
using Hrms.Platform;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;

namespace Hrms.Recruitment;

/// <summary>Several times for one interview. The candidate takes one of them, and only then the interview exists.</summary>
public sealed class InterviewChoice : TenantEntity
{
    public const int MostTimes = 12;

    private InterviewChoice() { }

    public InterviewChoice(Guid applicationId, IEnumerable<Guid> interviewers, IEnumerable<DateTimeOffset> times, string? round, int minutes, string? place, DateTimeOffset now)
    {
        (ApplicationId, Interviewers, Times) = (applicationId, interviewers.Distinct().ToList(), times.Distinct().Order().ToList());
        if (Times.Count is < 2 or > MostTimes || Times[0] <= now)
            throw new DomainException("interview.times", "Give 2 to 12 times that have not passed.");
        // The same limits as for an interview that HR plans.
        var sample = new Interview(applicationId, Interviewers.FirstOrDefault(), round, Times[0], minutes, place);
        (Round, Minutes, Place) = (sample.Round, sample.Minutes, sample.Place);
    }

    public Guid ApplicationId { get; private set; }
    public List<Guid> Interviewers { get; private set; } = [];
    public List<DateTimeOffset> Times { get; private set; } = [];
    public string Round { get; private set; } = "";
    public int Minutes { get; private set; }
    public string? Place { get; private set; }
    public bool IsOpen { get; private set; } = true;

    public void Close() => IsOpen = false;
}

public sealed record TimesBody(List<Guid>? InterviewerIds, List<DateTimeOffset>? Times, string? Round = null, int Minutes = 60, string? Place = null);
public sealed record ChosenTime(string? Email, string? Code, DateTimeOffset At);

public sealed class InterviewTimes(
    HrmsDbContext db, ICurrentUser user, TimeProvider clock, RecruitmentService service, IEmployeeDirectory employees, CandidateMail mail)
{
    /// <summary>Gives a new code, because a candidate whom HR entered never had one. It replaces an earlier code.</summary>
    public async Task<string> OfferAsync(Guid applicationId, TimesBody body, CancellationToken ct)
    {
        user.RequireRole(Roles.HrAdmin);
        var (application, requisition) = await service.FindApplication(applicationId, ct);
        if (application.Stage != Stage.Interview)
            throw new DomainException("application.stage", "Move the application to the interview step first.");
        if (await db.Set<HiringSettings>().AsNoTracking().SingleOrDefaultAsync(ct) is not { IsCareerPageOn: true })
            throw new DomainException("interview.page_off", "The candidate chooses on the career page. Open that page first.");
        var people = (body.InterviewerIds ?? []).Distinct().ToList();
        if (people.Count is 0 or > 10 || (await employees.NamesAsync(people, ct)).Count != people.Count)
            throw new NotFoundException("Interviewer");
        var choice = new InterviewChoice(applicationId, people, body.Times ?? [], body.Round, body.Minutes, body.Place, clock.GetUtcNow());
        await CloseAsync(applicationId, ct);
        db.Add(choice);
        var code = application.NewCode();
        await mail.ChooseAsync(application, requisition, code, ct);
        await db.SaveChangesAsync(ct);
        return code;
    }

    /// <summary>The caller saves.</summary>
    public async Task CloseAsync(Guid applicationId, CancellationToken ct)
    {
        foreach (var old in await db.Set<InterviewChoice>().Where(c => c.ApplicationId == applicationId && c.IsOpen).ToListAsync(ct))
            old.Close();
    }

    public Task<InterviewChoice?> OpenAsync(Guid applicationId, CancellationToken ct) =>
        db.Set<InterviewChoice>().FirstOrDefaultAsync(c => c.ApplicationId == applicationId && c.IsOpen, ct);

    /// <summary>Times that have not passed and at which none of the interviewers got another interview meanwhile.</summary>
    public async Task<IReadOnlyList<DateTimeOffset>> FreeAsync(InterviewChoice choice, CancellationToken ct)
    {
        var (people, now, day) = (choice.Interviewers, clock.GetUtcNow(), clock.GetUtcNow().AddDays(-1));
        var taken = await db.Set<Interview>().Where(i => people.Contains(i.InterviewerId) && i.CancelledAt == null && i.At > day).Select(i => new { i.At, i.Minutes }).ToListAsync(ct);
        return choice.Times.Where(at => at > now && !taken.Any(t => t.At < at.AddMinutes(choice.Minutes) && t.At.AddMinutes(t.Minutes) > at)).ToList();
    }

    public async Task ChooseAsync(JobApplication application, Requisition requisition, DateTimeOffset at, CancellationToken ct)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        // Two candidates could take the same hour of one interviewer.
        await db.HoldAsync("interview-times", ct);
        if (application.Stage != Stage.Interview || await OpenAsync(application.Id, ct) is not { } choice || !(await FreeAsync(choice, ct)).Contains(at))
            throw new DomainException("interview.time_gone", "This time is no longer free. Choose another one.");
        choice.Close();
        var interviews = choice.Interviewers.Select(p => new Interview(application.Id, p, choice.Round, at, choice.Minutes, choice.Place)).ToList();
        db.AddRange(interviews);
        await service.TellInterviewersAsync(requisition, "InterviewPlanned", choice.Interviewers, ct);
        await service.TellHrAsync(requisition, "TimeChosen", $"/applications/{application.Id}", ct);
        await mail.InterviewAsync(application, requisition, interviews[0], InterviewNews.Planned, ct);
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
    }
}

public sealed record PoolBody(bool IsIn, string? Note);

/// <summary>People who were good but got no job, kept in mind for the next one. Never longer than they agreed to.</summary>
internal static class TalentPool
{
    public static void MapTimesAndPool(this IEndpointRouteBuilder group)
    {
        group.MapPost("/applications/{id:guid}/times", async (Guid id, TimesBody body, InterviewTimes times, CancellationToken ct) => new { Code = await times.OfferAsync(id, body, ct) });

        group.MapDelete("/applications/{id:guid}/times", async (Guid id, HrmsDbContext db, ICurrentUser user, RecruitmentService service, InterviewTimes times, CancellationToken ct) =>
        {
            user.RequireRole(Roles.HrAdmin);
            await service.FindApplication(id, ct);
            await times.CloseAsync(id, ct);
            await db.SaveChangesAsync(ct);
            return new { Id = id };
        });

        group.MapPut("/candidates/{id:guid}/pool", async (Guid id, PoolBody body, HrmsDbContext db, ICurrentUser user, BusinessCalendar calendar, CancellationToken ct) =>
        {
            user.RequireRole(Roles.HrAdmin);
            var candidate = await db.Set<Candidate>().SingleOrDefaultAsync(c => c.Id == id && !c.IsErased, ct) ?? throw new NotFoundException("Candidate");
            candidate.Remember(body.IsIn, body.Note, calendar.Today);
            await db.SaveChangesAsync(ct);
            return new { Id = id };
        });

        group.MapGet("/pool", async (HrmsDbContext db, ICurrentUser user, IPositionDirectory positions, CancellationToken ct) =>
        {
            user.RequireRole(Roles.HrAdmin);
            var people = await db.Set<Candidate>().AsNoTracking().Where(c => c.InPoolSince != null && !c.IsErased).OrderByDescending(c => c.InPoolSince).Take(500).ToListAsync(ct);
            var ids = people.Select(p => p.Id).ToList();
            var applications = await (from a in db.Set<JobApplication>()
                                      join r in db.Set<Requisition>() on a.RequisitionId equals r.Id
                                      where ids.Contains(a.CandidateId)
                                      orderby a.Id descending
                                      select new { a.Id, a.CandidateId, a.Stage, a.Checks, r.PositionId }).ToListAsync(ct);
            var found = await positions.GetAsync(applications.Select(a => a.PositionId).Distinct().ToList(), ct);
            return people.Select(p => new
            {
                p.Id, p.FullName, p.Email, p.Phone, p.PoolNote, p.InPoolSince, p.KeepUntil,
                Applications = applications.Where(a => a.CandidateId == p.Id).Select(a => new
                {
                    a.Id, a.Stage, Position = found[a.PositionId].Title, Met = a.Checks.Count(c => c.Result == CheckResult.Met), Criteria = a.Checks.Count,
                }),
            });
        });

        // The candidate agreed to be kept for hiring, so nobody asks again. The date until which they agreed stays as it was.
        group.MapPost("/requisitions/{id:guid}/pool/{candidateId:guid}", async (
            Guid id, Guid candidateId, HrmsDbContext db, ICurrentUser user, RecruitmentService service, TimeProvider clock, CancellationToken ct) =>
        {
            user.RequireRole(Roles.HrAdmin);
            var requisition = await service.Find(id, ct);
            requisition.EnsureOpen();
            var candidate = await db.Set<Candidate>().SingleOrDefaultAsync(c => c.Id == candidateId && c.InPoolSince != null && !c.IsErased, ct) ?? throw new NotFoundException("Candidate");
            if (await db.Set<JobApplication>().AnyAsync(a => a.RequisitionId == id && a.CandidateId == candidateId, ct))
                throw new ConflictException("This candidate already applied for this job.");
            var application = new JobApplication(id, candidate, Channel.TalentPool, null, null, null, user, clock.GetUtcNow());
            db.Add(application);
            var cv = await (from f in db.Set<CandidateFile>().AsNoTracking()
                            join a in db.Set<JobApplication>() on f.ApplicationId equals a.Id
                            where a.CandidateId == candidateId orderby a.Id descending select f).FirstOrDefaultAsync(ct);
            if (cv is not null)
                db.Add(new CandidateFile(application.Id, cv.FileName, cv.Content));
            await db.SaveChangesAsync(ct);
            return Results.Json(new { application.Id }, statusCode: StatusCodes.Status201Created);
        });
    }
}
