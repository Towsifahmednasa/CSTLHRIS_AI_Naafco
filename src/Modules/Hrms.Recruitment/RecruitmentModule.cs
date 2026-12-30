using System.Text.Json;
using Hrms.Contracts;
using Hrms.Platform;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Microsoft.Extensions.DependencyInjection;

namespace Hrms.Recruitment;

public sealed class RecruitmentModel : IModuleModel
{
    public void Configure(ModelBuilder model)
    {
        model.Entity<Requisition>(r =>
        {
            r.ToTable("Requisition", "rec");
            r.HasIndex(x => new { x.TenantId, x.Number }).IsUnique();
            r.HasIndex(x => new { x.TenantId, x.PositionId });
            r.Property(x => x.Reason).HasMaxLength(1000);
            r.Property(x => x.Description).HasMaxLength(-1);
            r.Property(x => x.RowVersion).IsRowVersion();
            r.Property(x => x.More).IsJson();
            JsonList(r.Property(x => x.Criteria));
        });
        model.Entity<Candidate>(c =>
        {
            c.ToTable("Candidate", "rec");
            c.Property(x => x.PoolNote).HasMaxLength(1000);
            c.HasIndex(x => new { x.TenantId, x.Email }).IsUnique().HasFilter("[Email] IS NOT NULL");
        });
        model.Entity<JobApplication>(a =>
        {
            a.ToTable("Application", "rec");
            a.HasIndex(x => new { x.TenantId, x.RequisitionId, x.CandidateId }).IsUnique();
            a.HasOne<Requisition>().WithMany().HasForeignKey(x => x.RequisitionId).OnDelete(DeleteBehavior.Restrict);
            a.HasOne(x => x.Candidate).WithMany().HasForeignKey(x => x.CandidateId).OnDelete(DeleteBehavior.Restrict);
            a.HasMany(x => x.Moves).WithOne().HasForeignKey(x => x.ApplicationId).OnDelete(DeleteBehavior.Restrict);
            a.HasIndex(x => new { x.TenantId, x.ReferredById }).HasFilter("[ReferredById] IS NOT NULL");
            a.Property(x => x.Message).HasMaxLength(4000);
            a.Property(x => x.RowVersion).IsRowVersion();
            JsonList(a.Property(x => x.Checks));
        });
        model.Entity<StageMove>(m =>
        {
            m.ToTable("StageMove", "rec");
            m.Property(x => x.Reason).HasMaxLength(1000);
        });
        model.Entity<CandidateFile>(f =>
        {
            f.ToTable("CandidateFile", "rec");
            f.HasIndex(x => new { x.TenantId, x.ApplicationId }).IsUnique();
            f.HasOne<JobApplication>().WithMany().HasForeignKey(x => x.ApplicationId).OnDelete(DeleteBehavior.Restrict);
        });
        model.Entity<Interview>(i =>
        {
            i.ToTable("Interview", "rec");
            i.Property(x => x.Comment).HasMaxLength(2000);
            // One result for each interviewer in a round.
            i.HasIndex(x => new { x.TenantId, x.ApplicationId, x.InterviewerId, x.Round }).IsUnique().HasFilter("[CancelledAt] IS NULL");
            i.Property(x => x.Place).HasMaxLength(500);
            JsonList(i.Property(x => x.Ratings));
            i.HasIndex(x => new { x.TenantId, x.InterviewerId });
            i.HasOne<JobApplication>().WithMany().HasForeignKey(x => x.ApplicationId).OnDelete(DeleteBehavior.Restrict);
        });
        model.Entity<InterviewChoice>(c =>
        {
            c.ToTable("InterviewChoice", "rec");
            c.Property(x => x.Round).HasMaxLength(100);
            c.Property(x => x.Place).HasMaxLength(500);
            JsonList(c.Property(x => x.Interviewers));
            JsonList(c.Property(x => x.Times));
            c.HasIndex(x => new { x.TenantId, x.ApplicationId }).IsUnique().HasFilter("[IsOpen] = 1");
            c.HasOne<JobApplication>().WithMany().HasForeignKey(x => x.ApplicationId).OnDelete(DeleteBehavior.Restrict);
        });
        model.Entity<Assessment>(t =>
        {
            t.ToTable("Assessment", "rec");
            t.Property(x => x.Instructions).HasMaxLength(2000);
            t.Property(x => x.Comment).HasMaxLength(2000);
            t.Property(x => x.Score).HasPrecision(9, 2);
            t.HasIndex(x => new { x.TenantId, x.ApplicationId });
            t.HasOne<JobApplication>().WithMany().HasForeignKey(x => x.ApplicationId).OnDelete(DeleteBehavior.Restrict);
        });
        model.Entity<CandidateCheck>(c =>
        {
            c.ToTable("CandidateCheck", "rec");
            c.Property(x => x.Contact).HasMaxLength(500);
            c.Property(x => x.Notes).HasMaxLength(2000);
            c.HasIndex(x => new { x.TenantId, x.ApplicationId });
            c.HasOne<JobApplication>().WithMany().HasForeignKey(x => x.ApplicationId).OnDelete(DeleteBehavior.Restrict);
        });
        model.Entity<HiringSettings>(s =>
        {
            s.ToTable("HiringSettings", "rec");
            s.HasIndex(x => x.TenantId).IsUnique();
            foreach (var text in new[] { nameof(HiringSettings.Intro), nameof(HiringSettings.IntroBn), nameof(HiringSettings.Letter), nameof(HiringSettings.LetterBn) })
                s.Property(text).HasMaxLength(-1);
        });
        model.Entity<Offer>(o =>
        {
            o.ToTable("Offer", "rec");
            o.Property(x => x.Salary).HasPrecision(18, 2);
            o.Property(x => x.More).IsJson();
            o.Property(x => x.RowVersion).IsRowVersion();
            o.HasIndex(x => new { x.TenantId, x.ApplicationId }).IsUnique().HasDatabaseName("UX_Offer_OneCurrent")
                .HasFilter("[State] <> 'Cancelled' AND [State] <> 'Declined'");
            o.HasOne<JobApplication>().WithMany().HasForeignKey(x => x.ApplicationId).OnDelete(DeleteBehavior.Restrict);
        });
    }

    private static void JsonList<T>(PropertyBuilder<List<T>> property) => property.HasMaxLength(-1).HasConversion(
        list => JsonSerializer.Serialize(list, JsonSerializerOptions.Default),
        json => JsonSerializer.Deserialize<List<T>>(json, JsonSerializerOptions.Default)!,
        new ValueComparer<List<T>>((a, b) => a!.SequenceEqual(b!), list => list.Count, list => list.ToList()));
}

public sealed record MoveBody(Stage To, string? Reason, EndCause? Cause = null);
public sealed record PostingBody(bool IsPublished, DateOnly? Until, string? Place);
public sealed record ReviewBody(List<CriterionCheck>? Checks);
public sealed record InterviewBody(List<Guid>? InterviewerIds, DateTimeOffset At, string? Round = null, int Minutes = 60, string? Place = null, bool TellCandidate = false);
public sealed record CancelInterviewBody(bool TellCandidate = false);
public sealed record LetterToCandidate(string? Subject, string? Text);
public sealed record InterviewChange(DateTimeOffset At, int Minutes, string? Place, bool TellCandidate = false);
public sealed record ScoreBody(Recommendation Recommendation, string? Comment, List<int?>? Ratings = null);
/// <param name="ReadPicture">The person agrees that a scanned CV goes to the AI service as it is, with the name on it.</param>
public sealed record DraftBody(bool ReadPicture = false);
public sealed record AnswerBody(bool Accepted);
public sealed record HireBody(string EmployeeNo, string ReasonCode);

public static class RecruitmentModule
{
    public static IServiceCollection AddRecruitment(this IServiceCollection services) => services
        .AddSingleton<IModuleModel, RecruitmentModel>()
        .AddScoped<RecruitmentService>()
        .AddScoped<IHiringFigures, HiringFigures>()
        .AddScoped<IOpenMatters, LateJobs>()
        .AddScoped<IAssistantTools, RecruitmentTools>()
        .AddScoped<CvReader>()
        .AddScoped<CandidateMail>()
        .AddScoped<InterviewTimes>()
        .AddScoped<JobDrafts>()
        .AddScoped<Careers>()
        .AddScoped<IBackgroundWork, HiringDeadlines>()
        .AddScoped<IApprovedChangeHandler, RecruitmentApprovals>();

    public static void MapRecruitment(this IEndpointRouteBuilder api)
    {
        var group = api.MapGroup("/recruitment").WithTags("Recruitment");
        MapRequisitions(group.MapGroup("/requisitions"));
        MapApplications(group.MapGroup("/applications"));
        group.MapSelection();
        group.MapTimesAndPool();
        group.MapJobs();
        group.MapHiringSettings();
        group.MapHiringReport();

        group.MapGet("/interviews/mine", async (HrmsDbContext db, ICurrentUser user, IPositionDirectory positions, CancellationToken ct) =>
        {
            var rows = await (from i in db.Set<Interview>()
                              join a in db.Set<JobApplication>() on i.ApplicationId equals a.Id
                              join r in db.Set<Requisition>() on a.RequisitionId equals r.Id
                              where i.InterviewerId == user.EmploymentId && i.CancelledAt == null && !a.Candidate.IsErased
                              orderby i.At descending
                              select new { i.Id, i.At, i.ScoredAt, i.Recommendation, i.Comment, i.Round, i.Minutes, i.Place, i.Ratings, Candidate = a.Candidate.FullName, ApplicationId = a.Id, r.PositionId, r.Criteria,
                                  Cv = db.Set<CandidateFile>().Where(f => f.ApplicationId == a.Id).Select(f => f.FileName).FirstOrDefault() })
                .Take(200).ToListAsync(ct);
            var found = await positions.GetAsync(rows.Select(r => r.PositionId).Distinct().ToList(), ct);
            return rows.Select(r => new { r.Id, r.At, r.ScoredAt, r.Recommendation, r.Comment, r.Round, r.Minutes, r.Place, r.Ratings, r.Candidate, r.ApplicationId, r.Criteria, r.Cv, Position = found[r.PositionId].Title });
        });

        group.MapPut("/interviews/{id:guid}/score", async (Guid id, ScoreBody body, RecruitmentService service, CancellationToken ct) =>
        {
            await service.ScoreAsync(id, body.Recommendation, body.Ratings, body.Comment, ct);
            return new { Id = id };
        });

        group.MapPut("/interviews/{id:guid}", async (Guid id, InterviewChange body, RecruitmentService service, CancellationToken ct) =>
        {
            await service.ChangeInterviewAsync(id, body.At, body.Minutes, body.Place, body.TellCandidate, ct);
            return new { Id = id };
        });

        group.MapPost("/interviews/{id:guid}/cancel", async (Guid id, CancelInterviewBody? body, RecruitmentService service, CancellationToken ct) =>
        {
            await service.CancelInterviewAsync(id, body?.TellCandidate == true, ct);
            return new { Id = id };
        });

        group.MapPost("/candidates/{id:guid}/erase", async (Guid id, RecruitmentService service, CancellationToken ct) =>
        {
            await service.EraseAsync(id, ct);
            return new { Id = id };
        });
    }

    private static void MapRequisitions(RouteGroupBuilder requisitions)
    {
        requisitions.MapGet("/", async (
            HrmsDbContext db, RecruitmentService service, IWorkflowService workflow, IPositionDirectory positions, CancellationToken ct) =>
        {
            var rows = await service.Visible().AsNoTracking().OrderByDescending(r => r.Id).Take(500).ToListAsync(ct);
            var ids = rows.Select(r => r.Id).ToList();
            var active = await db.Set<JobApplication>()
                .Where(a => ids.Contains(a.RequisitionId) && a.Stage != Stage.Hired && a.Stage != Stage.Rejected && a.Stage != Stage.Withdrawn)
                .GroupBy(a => a.RequisitionId).Select(g => new { g.Key, Count = g.Count() }).ToDictionaryAsync(g => g.Key, g => g.Count, ct);
            var found = await positions.GetAsync(rows.Select(r => r.PositionId).Distinct().ToList(), ct);
            var statuses = await workflow.StatusesAsync(rows.Select(r => r.RequestId).OfType<Guid>().ToList(), ct);
            return rows.Select(r => new
            {
                r.Id, r.Number, r.Seats, r.Hired, r.NeededBy, r.State, r.RequestId, r.IsPublished, r.PublishedUntil, Position = found[r.PositionId].Title, found[r.PositionId].Department,
                Approval = statuses[r.RequestId!.Value], Candidates = active.GetValueOrDefault(r.Id),
            });
        });

        requisitions.MapPost("/", async (RequisitionBody body, RecruitmentService service, CancellationToken ct) =>
            Results.Json(new { Id = await service.SaveRequisitionAsync(null, body, ct) }, statusCode: StatusCodes.Status201Created));

        requisitions.MapPost("/{id:guid}/resubmit", async (Guid id, RequisitionBody body, RecruitmentService service, CancellationToken ct) =>
            new { Id = await service.SaveRequisitionAsync(id, body, ct) });

        requisitions.MapPost("/{id:guid}/close", async (Guid id, RecruitmentService service, CancellationToken ct) =>
        {
            await service.CloseAsync(id, ct);
            return new { Id = id };
        });

        requisitions.MapPut("/{id:guid}/posting", async (Guid id, PostingBody body, RecruitmentService service, CancellationToken ct) =>
        {
            await service.PublishAsync(id, body.IsPublished, body.Until, body.Place, ct);
            return new { Id = id };
        });

        requisitions.MapPost("/draft", async (JobDraftBody body, JobDrafts drafts, CancellationToken ct) => await drafts.JobAsync(body.PositionId, body.Note, ct));

        requisitions.MapGet("/{id:guid}", async (
            Guid id, HrmsDbContext db, RecruitmentService service, IWorkflowService workflow, IPositionDirectory positions,
            IEmployeeDirectory employees, CancellationToken ct) =>
        {
            var r = await service.Find(id, ct);
            var position = (await positions.GetAsync([r.PositionId], ct))[r.PositionId];
            var names = await employees.NamesAsync(r.HiringManagerId is { } manager ? [manager] : [], ct);
            var applications = await db.Set<JobApplication>().AsNoTracking().Include(a => a.Candidate)
                .Where(a => a.RequisitionId == id).OrderBy(a => a.Id).ToListAsync(ct);
            return new
            {
                r.Id, r.Number, r.Seats, r.Hired, r.NeededBy, r.State, r.RequestId, r.Reason, r.Description, r.Criteria, r.More, r.PositionId, r.HiringManagerId,
                r.IsPublished, r.PublishedUntil, r.Place,
                Position = position.Title, position.Department, position.Grade, HiringManager = names.Values.FirstOrDefault(),
                Approval = (await workflow.StatusesAsync([r.RequestId!.Value], ct))[r.RequestId.Value],
                Applications = applications.Select(a => new
                {
                    a.Id, a.Candidate.FullName, a.Channel, a.Source, a.Stage, Met = a.Checks.Count(c => c.Result == CheckResult.Met), IsChecked = a.Checks.Count > 0,
                }),
            };
        });

        requisitions.MapPost("/{id:guid}/applications", async (
            Guid id, [FromForm] string? fullName, [FromForm] string? email, [FromForm] string? phone, [FromForm] string? source,
            [FromForm] bool? consent, [FromForm] Channel? channel, IFormFile? cv, RecruitmentService service, CancellationToken ct) =>
            Results.Json(new
            {
                Id = await service.ApplyAsync(id, new(fullName, email, phone, source, consent == true, channel ?? Channel.Other), await ReadAsync(cv, ct), ct),
            }, statusCode: StatusCodes.Status201Created))
        // The sign-in is a header that no other site can send, so the form needs no second token.
        .DisableAntiforgery().WithMetadata(new RequestSizeLimitAttribute(6 * 1024 * 1024));
    }

    internal static async Task<UploadedFile?> ReadAsync(IFormFile? file, CancellationToken ct)
    {
        if (file is not { Length: > 0 })
            return null;
        using var memory = new MemoryStream();
        await file.CopyToAsync(memory, ct);
        return new(file.FileName, memory.ToArray());
    }

    private static void MapApplications(RouteGroupBuilder applications)
    {
        applications.MapGet("/{id:guid}", async (
            Guid id, HrmsDbContext db, ICurrentUser user, RecruitmentService service, IWorkflowService workflow, IPositionDirectory positions,
            IEmployeeDirectory employees, InterviewTimes times, CancellationToken ct) =>
        {
            var (a, r) = await service.FindApplication(id, ct);
            var position = (await positions.GetAsync([r.PositionId], ct))[r.PositionId];
            var interviews = await db.Set<Interview>().AsNoTracking().Where(i => i.ApplicationId == id).OrderBy(i => i.At).ToListAsync(ct);
            var offer = await db.Set<Offer>().AsNoTracking().Where(o => o.ApplicationId == id).OrderByDescending(o => o.Id).FirstOrDefaultAsync(ct);
            var names = await employees.NamesAsync(
                interviews.Select(i => i.InterviewerId).Concat(offer?.ManagerId is { } m ? [m] : []).Concat(a.ReferredById is { } friend ? [friend] : []).Distinct().ToList(), ct);
            var file = await db.Set<CandidateFile>().Where(f => f.ApplicationId == id).Select(f => f.FileName).SingleOrDefaultAsync(ct);
            // An interviewer who has not written their own result must not be led by somebody else's.
            var hidesResults = interviews.Any(i => i.InterviewerId == user.EmploymentId && i.ScoredAt is null && i.CancelledAt is null);
            var tests = await db.Set<Assessment>().AsNoTracking().Where(x => x.ApplicationId == id).OrderBy(x => x.Id).ToListAsync(ct);
            var checks = await db.Set<CandidateCheck>().AsNoTracking().Where(x => x.ApplicationId == id).OrderBy(x => x.Id).ToListAsync(ct);
            var choice = user.IsHr() ? await times.OpenAsync(id, ct) : null;
            return new
            {
                Choice = choice is null ? null : new { choice.Times, choice.Minutes, choice.Place, choice.Round },
                Pool = user.IsHr() && a.Candidate.InPoolSince is { } since ? new { Since = since, Note = a.Candidate.PoolNote } : null,
                a.Id, a.CandidateId, a.Candidate.FullName, a.Channel, a.Source, a.Stage, a.IsActive, a.CheckedByName, a.Checks, r.Criteria, Cv = file,
                Email = user.IsHr() ? a.Candidate.Email : null, Phone = user.IsHr() ? a.Candidate.Phone : null,
                a.Message, ReferredBy = a.ReferredById is { } friend2 ? names.GetValueOrDefault(friend2) : null,
                a.Candidate.ConsentAt, a.Candidate.KeepUntil, a.Candidate.IsErased,
                Requisition = new { r.Id, r.Number, r.State, Position = position.Title, position.Department, r.HiringManagerId },
                Moves = a.Moves.OrderBy(x => x.Order).Select(x => new { x.To, x.Cause, x.Reason, x.ByName, x.At }),
                Interviews = interviews.Select(i => new
                {
                    i.Id, i.Round, i.At, i.Minutes, i.Place, IsCancelled = i.CancelledAt is not null, Interviewer = names.GetValueOrDefault(i.InterviewerId), IsDone = i.ScoredAt is not null,
                    Recommendation = hidesResults ? null : i.Recommendation, Comment = hidesResults ? null : i.Comment,
                    Ratings = hidesResults ? [] : i.Ratings,
                }),
                HidesResults = hidesResults,
                Tests = tests.Select(x => new
                {
                    x.Id, x.Title, x.Instructions, x.DueOn, x.MaxScore, x.PassScore, x.ScoredByName, IsDone = x.ScoredAt is not null,
                    Score = hidesResults ? null : x.Score, IsPassed = hidesResults ? null : x.IsPassed, Comment = hidesResults ? null : x.Comment,
                }),
                // Who was asked and what they said is for HR. The hiring manager sees where it stands.
                Inquiries = checks.Select(x => new
                {
                    x.Id, x.Kind, x.State, x.ConsentAt, x.DoneAt, x.DoneByName, Contact = user.IsHr() ? x.Contact : null, Notes = user.IsHr() ? x.Notes : null,
                }),
                Offer = offer is null ? null : new
                {
                    offer.Salary, offer.Currency, offer.StartDate, offer.AnswerBy, offer.ManagerId, offer.More, offer.State, offer.RequestId,
                    Manager = offer.ManagerId is { } id2 ? names.GetValueOrDefault(id2) : null,
                    Approval = (await workflow.StatusesAsync([offer.RequestId!.Value], ct))[offer.RequestId.Value],
                },
            };
        });

        applications.MapGet("/{id:guid}/cv", async (Guid id, HrmsDbContext db, ICurrentUser user, RecruitmentService service, HttpContext http, CancellationToken ct) =>
        {
            if (!await db.Set<Interview>().AnyAsync(i => i.ApplicationId == id && i.InterviewerId == user.EmploymentId, ct))
                await service.FindApplication(id, ct);
            var file = await db.Set<CandidateFile>().AsNoTracking().SingleOrDefaultAsync(f => f.ApplicationId == id, ct) ?? throw new NotFoundException("CV");
            http.Response.Headers.XContentTypeOptions = "nosniff";
            http.Response.Headers.CacheControl = "no-store";
            return Results.File(file.Content, file.ContentType, file.FileName);
        });

        applications.MapPut("/{id:guid}/checks", async (Guid id, ReviewBody body, RecruitmentService service, CancellationToken ct) =>
        {
            await service.ReviewAsync(id, body.Checks, ct);
            return new { Id = id };
        });

        applications.MapGet("/{id:guid}/emails", async (Guid id, RecruitmentService service, IEmail email, ICurrentUser user, CancellationToken ct) =>
        {
            user.RequireRole(Roles.HrAdmin, Roles.HrHead);
            await service.FindApplication(id, ct);
            return new { email.IsOn, Items = await email.AboutAsync(id, ct) };
        });
        applications.MapPost("/{id:guid}/emails", async (Guid id, LetterToCandidate body, RecruitmentService service, CancellationToken ct) =>
        {
            await service.WriteAsync(id, body.Subject, body.Text, ct);
            return new { Id = id };
        });

        // A proposal only. The reviewer corrects it in the form and saves it as their own.
        applications.MapPost("/{id:guid}/checks/draft", async (Guid id, DraftBody? body, CvReader reader, CancellationToken ct) =>
            new { Checks = await reader.DraftAsync(id, body?.ReadPicture == true, ct) });

        applications.MapPost("/{id:guid}/stage", async (Guid id, MoveBody body, RecruitmentService service, CancellationToken ct) =>
        {
            await service.MoveAsync(id, body.To, body.Cause, body.Reason, ct);
            return new { Id = id };
        });

        applications.MapPost("/{id:guid}/interviews", async (Guid id, InterviewBody body, RecruitmentService service, CancellationToken ct) =>
        {
            var (ids, busy) = await service.PlanInterviewsAsync(id, new(body.InterviewerIds ?? [], body.Round, body.At, body.Minutes, body.Place, body.TellCandidate), ct);
            return Results.Json(new { Ids = ids, Busy = busy }, statusCode: StatusCodes.Status201Created);
        });

        applications.MapPost("/{id:guid}/offer", async (Guid id, OfferBody body, RecruitmentService service, CancellationToken ct) =>
            Results.Accepted(value: new { RequestId = await service.OfferAsync(id, body, ct) }));

        applications.MapPost("/{id:guid}/offer/answer", async (Guid id, AnswerBody body, RecruitmentService service, CancellationToken ct) =>
        {
            await service.AnswerAsync(id, body.Accepted, ct);
            return new { Id = id };
        });

        applications.MapPost("/{id:guid}/hire", async (Guid id, HireBody body, RecruitmentService service, CancellationToken ct) =>
            new { EmploymentId = await service.HireAsync(id, body.EmployeeNo, body.ReasonCode, ct) });
    }
}
