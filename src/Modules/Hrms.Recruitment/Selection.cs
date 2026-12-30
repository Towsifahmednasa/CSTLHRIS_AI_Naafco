using Hrms.Contracts;
using Hrms.Platform;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;

namespace Hrms.Recruitment;

public sealed record AssessmentBody(string? Title, string? Instructions, DateOnly? DueOn, int MaxScore, int PassScore);
public sealed record MarkBody(decimal Score, string? Comment);
public sealed record CheckBody(CheckKind Kind, string? Contact, bool Consent);
public sealed record FindingBody(CheckState State, string? Notes);

/// <summary>Tests, checks and the offer letter of one application.</summary>
internal static class SelectionEndpoints
{
    public static void MapSelection(this IEndpointRouteBuilder group)
    {
        group.MapPost("/applications/{id:guid}/tests", async (
            Guid id, AssessmentBody body, HrmsDbContext db, ICurrentUser user, RecruitmentService service, CancellationToken ct) =>
        {
            user.RequireRole(Roles.HrAdmin);
            var (application, _) = await service.FindApplication(id, ct);
            application.EnsureActive();
            var test = new Assessment(id, body.Title, body.Instructions, body.DueOn, body.MaxScore, body.PassScore);
            db.Add(test);
            await db.SaveChangesAsync(ct);
            return Results.Json(new { test.Id }, statusCode: StatusCodes.Status201Created);
        });

        group.MapPut("/tests/{id:guid}/result", async (
            Guid id, MarkBody body, HrmsDbContext db, ICurrentUser user, RecruitmentService service, TimeProvider clock, CancellationToken ct) =>
        {
            var test = await db.Set<Assessment>().SingleOrDefaultAsync(t => t.Id == id, ct) ?? throw new NotFoundException("Test");
            // HR or the hiring manager: whoever may open the application.
            (await service.FindApplication(test.ApplicationId, ct)).Item1.EnsureActive();
            test.Mark(body.Score, body.Comment, user, clock.GetUtcNow());
            await db.SaveChangesAsync(ct);
            return new { Id = id };
        });

        group.MapDelete("/tests/{id:guid}", async (Guid id, HrmsDbContext db, ICurrentUser user, CancellationToken ct) =>
        {
            user.RequireRole(Roles.HrAdmin);
            var test = await db.Set<Assessment>().SingleOrDefaultAsync(t => t.Id == id, ct) ?? throw new NotFoundException("Test");
            if (test.ScoredAt is not null)
                throw new DomainException("assessment.done", "A test with a result stays.");
            db.Remove(test);
            await db.SaveChangesAsync(ct);
            return new { Id = id };
        });

        group.MapPost("/applications/{id:guid}/inquiries", async (
            Guid id, CheckBody body, HrmsDbContext db, ICurrentUser user, RecruitmentService service, TimeProvider clock, CancellationToken ct) =>
        {
            user.RequireRole(Roles.HrAdmin);
            var (application, _) = await service.FindApplication(id, ct);
            application.EnsureActive();
            var check = new CandidateCheck(id, body.Kind, body.Contact, body.Consent, clock.GetUtcNow());
            db.Add(check);
            await db.SaveChangesAsync(ct);
            return Results.Json(new { check.Id }, statusCode: StatusCodes.Status201Created);
        });

        group.MapPut("/inquiries/{id:guid}/result", async (Guid id, FindingBody body, HrmsDbContext db, ICurrentUser user, TimeProvider clock, CancellationToken ct) =>
        {
            user.RequireRole(Roles.HrAdmin);
            (await db.Set<CandidateCheck>().SingleOrDefaultAsync(c => c.Id == id, ct) ?? throw new NotFoundException("Check"))
                .Finish(body.State, body.Notes, user, clock.GetUtcNow());
            await db.SaveChangesAsync(ct);
            return new { Id = id };
        });

        group.MapDelete("/inquiries/{id:guid}", async (Guid id, HrmsDbContext db, ICurrentUser user, CancellationToken ct) =>
        {
            user.RequireRole(Roles.HrAdmin);
            var check = await db.Set<CandidateCheck>().SingleOrDefaultAsync(c => c.Id == id, ct) ?? throw new NotFoundException("Check");
            if (check.State != CheckState.Open)
                throw new DomainException("check.done", "A finished check stays.");
            db.Remove(check);
            await db.SaveChangesAsync(ct);
            return new { Id = id };
        });

        // The wording and the values. The screen puts them together, with dates and amounts in the language of the letter.
        group.MapGet("/applications/{id:guid}/letter", async (
            Guid id, HrmsDbContext db, ICurrentUser user, RecruitmentService service, IPositionDirectory positions, IEmployeeDirectory employees,
            TenantCatalog tenants, BusinessCalendar calendar, CancellationToken ct) =>
        {
            user.RequireRole(Roles.HrAdmin);
            var (application, requisition) = await service.FindApplication(id, ct);
            if (await service.CurrentOffer(id, ct) is not { State: OfferState.Approved or OfferState.Accepted } offer)
                throw new DomainException("offer.not_approved", "Only an approved offer has a letter.");
            var position = (await positions.GetAsync([requisition.PositionId], ct))[requisition.PositionId];
            var settings = await db.Set<HiringSettings>().AsNoTracking().SingleOrDefaultAsync(ct);
            var manager = offer.ManagerId is { } m ? (await employees.NamesAsync([m], ct)).GetValueOrDefault(m) : null;
            return new
            {
                Text = user.Language == "bn" ? settings?.LetterBn ?? HiringSettings.DefaultLetterBn : settings?.Letter ?? HiringSettings.DefaultLetter,
                Company = tenants.Get(user.TenantId).Name, Candidate = application.Candidate.FullName, requisition.Number,
                Position = position.Title, position.Department, position.Grade, Manager = manager,
                offer.Salary, offer.Currency, offer.StartDate, offer.AnswerBy, offer.More, Today = calendar.Today,
            };
        });

        group.MapPost("/applications/{id:guid}/questions/draft", (Guid id, JobDrafts drafts, CancellationToken ct) => drafts.QuestionsAsync(id, ct));
        group.MapPost("/applications/{id:guid}/summary/draft", (Guid id, JobDrafts drafts, CancellationToken ct) => drafts.SummaryAsync(id, ct));
    }
}
