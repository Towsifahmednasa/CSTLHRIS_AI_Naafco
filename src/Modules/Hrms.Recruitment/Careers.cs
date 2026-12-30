using Hrms.Contracts;
using Hrms.Platform;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;

namespace Hrms.Recruitment;

/// <summary>What the public may read and send, without signing in. Nothing here tells whether somebody has applied, except to that person.</summary>
public sealed class Careers(
    HrmsDbContext db, ICurrentUser user, TimeProvider clock, IPositionDirectory positions, RecruitmentService service, TenantCatalog tenants, CandidateMail mail, InterviewTimes times, IEvents events, IPaidItems pay)
{
    public sealed record Job(Guid Id, string Number, string Position, string Department, string? Place, int Seats, DateOnly Until, string Description, IReadOnlyList<Criterion> Criteria, DateOnly Since, RequisitionMore More);

    public async Task<object> PageAsync(CancellationToken ct)
    {
        var settings = await OpenPage(ct);
        return new { Company = tenants.Get(user.TenantId).Name, Intro = user.Language == "bn" ? settings.IntroBn ?? settings.Intro : settings.Intro, Currency = await pay.CurrencyAsync(ct), Jobs = await JobsAsync(ct) };
    }

    public async Task<IReadOnlyList<Job>> JobsAsync(CancellationToken ct)
    {
        var rows = await service.Published().AsNoTracking().OrderByDescending(r => r.Id).Take(500).ToListAsync(ct);
        var found = await positions.GetAsync(rows.Select(r => r.PositionId).Distinct().ToList(), ct);
        return rows.Select(r => new Job(r.Id, r.Number, found[r.PositionId].Title, found[r.PositionId].Department, r.Place, r.Seats - r.Hired,
            r.PublishedUntil!.Value, r.Description, r.Criteria, r.PublishedOn ?? DateOnly.FromDateTime(clock.GetUtcNow().UtcDateTime), Public(r.More))).ToList();
    }

    /// <summary>Why the seat is free is nobody's business outside, and the salary only when the company wants it.</summary>
    private static RequisitionMore Public(RequisitionMore more) =>
        more with { Cause = null, Replaces = null, MinSalary = more.ShowsSalary ? more.MinSalary : null, MaxSalary = more.ShowsSalary ? more.MaxSalary : null };

    /// <param name="address">Where this program was asked. The configured address goes first.</param>
    public async Task<string> FeedAsync(string address, CancellationToken ct)
    {
        await OpenPage(ct);
        return mail.Feed(await JobsAsync(ct), tenants.Get(user.TenantId).Link("") ?? address);
    }

    /// <summary>
    /// Takes an application and gives the code to follow it. Somebody who applied for the job before gets the same kind of answer,
    /// so that nobody can find out who applied where. Their first application stays.
    /// </summary>
    public async Task<string> ApplyAsync(string number, NewApplication body, UploadedFile? file, CancellationToken ct)
    {
        await OpenPage(ct);
        var requisition = await service.Published().SingleOrDefaultAsync(r => r.Number == number, ct) ?? throw new NotFoundException("Job");
        if (file is null)
            throw new DomainException("candidate.file", "The CV must be a PDF or Word (.docx) file of up to 5 MB.");
        var application = await service.AddAsync(requisition, body with { Channel = Channel.CareerPage, Source = null, ReferredById = null }, file, ct);
        var code = application.NewCode();
        if (await db.Set<JobApplication>().AsNoTracking().Include(a => a.Candidate).FirstOrDefaultAsync(a => a.RequisitionId == requisition.Id && a.CandidateId == application.CandidateId, ct) is { } first)
        {
            // The new application is not kept, so it must not be saved together with the email.
            db.ChangeTracker.Clear();
            await mail.AgainAsync(first, requisition, ct);
            await db.SaveChangesAsync(ct);
            return code;
        }
        await mail.ReceivedAsync(application, requisition, code, ct);
        await service.TellHrAsync(requisition, "NewApplication", $"/recruitment/{requisition.Id}", ct);
        await events.RaiseAsync(EventKinds.Applied, application.Id, new { RequisitionId = requisition.Id, requisition.Number }, ct);
        await db.SaveChangesAsync(ct);
        return code;
    }

    /// <summary>What the candidate may know: roughly how far it is, and when to come.</summary>
    public async Task<object> StatusAsync(string? email, string? code, CancellationToken ct)
    {
        var (application, requisition) = await Find(email, code, ct);
        var position = (await positions.GetAsync([requisition.PositionId], ct))[requisition.PositionId].Title;
        var now = clock.GetUtcNow();
        var choice = application.Stage == Stage.Interview ? await times.OpenAsync(application.Id, ct) : null;
        return new
        {
            requisition.Number, Position = position, application.IsActive, Step = Step(application.Stage),
            AppliedAt = application.Moves.Min(m => m.At), application.Candidate.KeepUntil,
            Choice = choice is null ? null : new { choice.Minutes, choice.Place, Times = await times.FreeAsync(choice, ct) },
            Interviews = (await db.Set<Interview>().Where(i => application.IsActive && i.ApplicationId == application.Id && i.CancelledAt == null && i.At >= now)
                .Select(i => new { i.At, i.Minutes, i.Place }).ToListAsync(ct)).Distinct().OrderBy(i => i.At),
            Tests = await db.Set<Assessment>().Where(t => application.IsActive && t.ApplicationId == application.Id && t.ScoredAt == null)
                .OrderBy(t => t.DueOn).Select(t => new { t.Title, t.Instructions, t.DueOn }).ToListAsync(ct),
        };
    }

    public async Task WithdrawAsync(string? email, string? code, CancellationToken ct)
    {
        var (application, requisition) = await Find(email, code, ct);
        application.Move(Stage.Withdrawn, EndCause.CandidateWithdrew, null, user, clock.GetUtcNow());
        await service.EndAsync(application, requisition, ct);
        await service.TellHrAsync(requisition, "CandidateWithdrew", $"/applications/{application.Id}", ct);
        await db.SaveChangesAsync(ct);
    }

    public async Task ChooseAsync(ChosenTime body, CancellationToken ct)
    {
        var (application, requisition) = await Find(body.Email, body.Code, ct);
        await times.ChooseAsync(application, requisition, body.At, ct);
    }

    /// <summary>A correction, or something new that HR should know.</summary>
    public async Task WriteAsync(string? email, string? code, string? text, CancellationToken ct)
    {
        var (application, requisition) = await Find(email, code, ct);
        application.EnsureActive();
        if (string.IsNullOrWhiteSpace(text))
            throw new DomainException("application.message", "Write a message of up to 4000 characters.");
        application.AddMessage($"[{clock.GetUtcNow():yyyy-MM-dd}] {text.Trim()}");
        await service.TellHrAsync(requisition, "CandidateWrote", $"/applications/{application.Id}", ct);
        await db.SaveChangesAsync(ct);
    }

    /// <summary>A rejection is not hinted at as one: HR tells the candidate in person or in a letter.</summary>
    internal static string Step(Stage stage) => stage switch
    {
        Stage.Applied => "Received", Stage.Screening => "InReview", Stage.Interview => "Interview", Stage.Offer => "Offer", Stage.Hired => "Hired", _ => "Ended",
    };

    private async Task<(JobApplication, Requisition)> Find(string? email, string? code, CancellationToken ct)
    {
        await OpenPage(ct);
        var (address, hash) = ((email ?? "").Trim().ToLowerInvariant(), JobApplication.HashOf(code ?? ""));
        var application = await db.Set<JobApplication>().Include(a => a.Candidate).Include(a => a.Moves)
            .SingleOrDefaultAsync(a => a.CodeHash == hash && a.Candidate.Email == address, ct) ?? throw new NotFoundException("Application");
        return (application, await db.Set<Requisition>().SingleAsync(r => r.Id == application.RequisitionId, ct));
    }

    private async Task<HiringSettings> OpenPage(CancellationToken ct) =>
        await db.Set<HiringSettings>().AsNoTracking().SingleOrDefaultAsync(ct) is { IsCareerPageOn: true } settings ? settings : throw new NotFoundException("Career page");
}

public sealed record CandidateProof(string? Email, string? Code, string? Text);
public sealed record SettingsBody(bool IsCareerPageOn, string? Intro, string? IntroBn, string? Letter, string? LetterBn);

public static class CareerEndpoints
{
    /// <summary>The caller opens the group to everybody, finds the company in the address and limits how often it may be called.</summary>
    public static void MapCareers(this RouteGroupBuilder careers)
    {
        careers.MapGet("/", (Careers service, CancellationToken ct) => service.PageAsync(ct));
        // For job sites, which come to fetch it.
        careers.MapGet("/jobs.xml", async (Careers service, HttpRequest request, CancellationToken ct) => Results.Text(await service.FeedAsync($"{request.Scheme}://{request.Host}", ct), "application/xml", System.Text.Encoding.UTF8));

        careers.MapPost("/{number}/applications", async (
            string number, [FromForm] string? fullName, [FromForm] string? email, [FromForm] string? phone, [FromForm] string? message, [FromForm] bool? consent,
            [FromForm] string? website, IFormFile? cv, Careers service, CancellationToken ct) =>
        {
            // People do not see this field. Programs that fill in every form do.
            if (!string.IsNullOrEmpty(website))
                throw new DomainException("application.message", "The application could not be read.");
            return Results.Json(new
            {
                Code = await service.ApplyAsync(number, new(fullName, email, phone, null, consent == true, Message: message), await RecruitmentModule.ReadAsync(cv, ct), ct),
            }, statusCode: StatusCodes.Status201Created);
        })
        // Nobody is signed in here, so there is no session that another site could misuse.
        .DisableAntiforgery().WithMetadata(new RequestSizeLimitAttribute(6 * 1024 * 1024));

        careers.MapPost("/status", (CandidateProof body, Careers service, CancellationToken ct) => service.StatusAsync(body.Email, body.Code, ct));
        careers.MapPost("/withdraw", async (CandidateProof body, Careers service, CancellationToken ct) =>
        {
            await service.WithdrawAsync(body.Email, body.Code, ct);
            return new { Done = true };
        });
        careers.MapPost("/time", async (ChosenTime body, Careers service, CancellationToken ct) =>
        {
            await service.ChooseAsync(body, ct);
            return new { Done = true };
        });
        careers.MapPost("/message", async (CandidateProof body, Careers service, CancellationToken ct) =>
        {
            await service.WriteAsync(body.Email, body.Code, body.Text, ct);
            return new { Done = true };
        });
    }

    /// <summary>The same jobs for colleagues, who can suggest somebody.</summary>
    internal static void MapJobs(this IEndpointRouteBuilder group)
    {
        group.MapGet("/jobs", (Careers service, CancellationToken ct) => service.JobsAsync(ct));

        group.MapPost("/jobs/{id:guid}/referrals", async (
            Guid id, [FromForm] string? fullName, [FromForm] string? email, [FromForm] string? phone, [FromForm] string? message, [FromForm] bool? consent,
            IFormFile? cv, RecruitmentService service, CancellationToken ct) =>
            Results.Json(new
            {
                Id = await service.ReferAsync(id, new(fullName, email, phone, null, consent == true, Message: message), await RecruitmentModule.ReadAsync(cv, ct), ct),
            }, statusCode: StatusCodes.Status201Created))
        .DisableAntiforgery().WithMetadata(new RequestSizeLimitAttribute(6 * 1024 * 1024));

        group.MapGet("/referrals", async (HrmsDbContext db, ICurrentUser user, IPositionDirectory positions, CancellationToken ct) =>
        {
            var rows = await (from a in db.Set<JobApplication>()
                              join r in db.Set<Requisition>() on a.RequisitionId equals r.Id
                              where user.EmploymentId != null && a.ReferredById == user.EmploymentId
                              orderby a.Id descending
                              select new { a.Id, a.Candidate.FullName, a.Stage, r.PositionId }).Take(100).ToListAsync(ct);
            var found = await positions.GetAsync(rows.Select(r => r.PositionId).Distinct().ToList(), ct);
            return rows.Select(r => new { r.Id, r.FullName, Position = found[r.PositionId].Title, Step = Careers.Step(r.Stage) });
        });
    }

    internal static void MapHiringSettings(this IEndpointRouteBuilder group)
    {
        group.MapGet("/settings", async (HrmsDbContext db, ICurrentUser user, CancellationToken ct) =>
        {
            user.RequireRole(Roles.HrAdmin, Roles.HrHead);
            var settings = await db.Set<HiringSettings>().AsNoTracking().SingleOrDefaultAsync(ct) ?? new HiringSettings();
            return new
            {
                settings.IsCareerPageOn, settings.Intro, settings.IntroBn, Letter = settings.Letter ?? HiringSettings.DefaultLetter,
                LetterBn = settings.LetterBn ?? HiringSettings.DefaultLetterBn, Company = user.TenantId,
            };
        });

        group.MapPut("/settings", async (SettingsBody body, HrmsDbContext db, ICurrentUser user, CancellationToken ct) =>
        {
            user.RequireRole(Roles.HrAdmin);
            var settings = await db.Set<HiringSettings>().SingleOrDefaultAsync(ct);
            if (settings is null)
                db.Add(settings = new HiringSettings());
            settings.Set(body.IsCareerPageOn, body.Intro, body.IntroBn, body.Letter, body.LetterBn);
            await db.SaveChangesAsync(ct);
            return new { settings.IsCareerPageOn };
        });
    }
}
