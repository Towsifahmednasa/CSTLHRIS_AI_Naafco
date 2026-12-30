using System.Globalization;
using System.Text.Json;
using Hrms.Contracts;
using Hrms.Platform;
using Microsoft.EntityFrameworkCore;

namespace Hrms.Recruitment;

public sealed record RequisitionBody(
    Guid PositionId, Guid? HiringManagerId, int Seats, string? Reason, string? Description, DateOnly NeededBy, List<Criterion>? Criteria, RequisitionMore? More = null);

public sealed record NewApplication(
    string? FullName, string? Email, string? Phone, string? Source, bool Consent, Channel Channel = Channel.Other, Guid? ReferredById = null, string? Message = null);
public sealed record OfferBody(decimal Salary, string? Currency, DateOnly StartDate, Guid? ManagerId, DateOnly? AnswerBy = null, OfferMore? More = null);
public sealed record InterviewPlan(List<Guid> InterviewerIds, string? Round, DateTimeOffset At, int Minutes, string? Place, bool TellCandidate = false);
public sealed record UploadedFile(string Name, byte[] Content);

/// <summary>What the approvers see and approve.</summary>
public sealed record RequisitionPayload(
    string Number, string Position, string Department, string Grade, int Seats, int Vacant, string? HiringManager,
    DateOnly NeededBy, string Reason, string Description, IReadOnlyList<Criterion> Criteria, RequisitionMore? More = null);

public sealed record OfferPayload(
    Guid ApplicationId, string Number, string Position, string Department, string Grade, decimal Salary, string Currency, DateOnly StartDate, string? Manager, OfferMore? More = null);

public sealed class RecruitmentService(
    HrmsDbContext db, ICurrentUser user, TimeProvider clock, BusinessCalendar calendar,
    IPositionDirectory positions, IEmployeeDirectory employees, IWorkflowService workflow, IHiring hiring,
    IDrafting drafting, INotifications notifications, IAccountDirectory accounts, CandidateMail mail, IEmail email)
{
    public const string RequisitionType = "recruitment.requisition";
    public const string OfferType = "recruitment.offer";

    /// <summary>HR works with every requisition, a hiring manager with their own.</summary>
    public IQueryable<Requisition> Visible() =>
        db.Set<Requisition>().Where(r => user.IsHr() || (r.HiringManagerId != null && r.HiringManagerId == user.EmploymentId));

    public async Task<Guid> SaveRequisitionAsync(Guid? id, RequisitionBody body, CancellationToken ct)
    {
        Requisition requisition;
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        // Held until the end, so that two requisitions cannot ask for the same empty seat.
        var position = await positions.LockAsync(id is null ? body.PositionId : (await Find(id.Value, ct)).PositionId, ct)
            ?? throw new NotFoundException("Position");
        if (id is null)
        {
            var manager = user.IsInRole(Roles.HrAdmin) ? body.HiringManagerId : user.EmploymentId;
            if (!user.IsInRole(Roles.HrAdmin) && !(manager is { } me && await employees.HasReportsAsync(me, ct)))
                throw new ForbiddenException("Only HR or a manager can ask for new people.");
            requisition = new Requisition(await NextNumber(ct), position.Id, manager);
            db.Add(requisition);
        }
        else
        {
            requisition = await Find(id.Value, ct);
        }
        requisition.Describe(body.Seats, body.Reason, body.Description, body.NeededBy, body.Criteria, body.More);

        var vacant = await Vacant(position, requisition.Id, ct);
        if (!position.IsActive || requisition.Seats > vacant)
            throw new DomainException("requisition.no_seats", $"Only {vacant} approved seats of this position are free.");
        var managerName = requisition.HiringManagerId is { } hiringManager
            ? (await employees.NamesAsync([hiringManager], ct)).GetValueOrDefault(hiringManager) ?? throw new NotFoundException("Hiring manager") : null;
        var submission = new WorkflowSubmission(RequisitionType, $"{position.Title} ({requisition.Number})", requisition.Id, null,
            Json(new RequisitionPayload(requisition.Number, position.Title, position.Department, position.Grade, requisition.Seats, vacant,
                managerName, requisition.NeededBy, requisition.Reason, requisition.Description, requisition.Criteria, requisition.More)),
            requisition.HiringManagerId, null, null, position.DepartmentId, new Dictionary<string, string>
            {
                ["seats"] = requisition.Seats.ToString(CultureInfo.InvariantCulture), ["gradeRank"] = position.GradeRank.ToString(CultureInfo.InvariantCulture),
            });
        requisition.RequestId = await Submit(requisition.RequestId, submission, ct);
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return requisition.Id;
    }

    public async Task CloseAsync(Guid id, CancellationToken ct)
    {
        user.RequireRole(Roles.HrAdmin);
        var requisition = await Find(id, ct);
        requisition.Close();
        requisition.Unpublish();
        await LetGo(requisition.RequestId, ct);
        await db.SaveChangesAsync(ct);
    }

    public async Task PublishAsync(Guid id, bool isPublished, DateOnly? until, string? place, CancellationToken ct)
    {
        user.RequireRole(Roles.HrAdmin);
        var requisition = await Find(id, ct);
        if (isPublished)
            requisition.Publish(until ?? throw new DomainException("posting.until", "Give a last day that has not passed."), place, calendar.Today);
        else
            requisition.Unpublish();
        await db.SaveChangesAsync(ct);
    }

    /// <summary>The jobs that people can apply for today.</summary>
    public IQueryable<Requisition> Published()
    {
        var today = calendar.Today;
        return db.Set<Requisition>().Where(r => r.State == RequisitionState.Open && r.IsPublished && r.PublishedUntil >= today);
    }

    public async Task<Guid> ApplyAsync(Guid requisitionId, NewApplication body, UploadedFile? file, CancellationToken ct)
    {
        user.RequireRole(Roles.HrAdmin);
        var application = await AddAsync(await Find(requisitionId, ct), body, file, ct);
        await db.SaveChangesAsync(ct);
        return application.Id;
    }

    /// <summary>A colleague suggests somebody for a published job, with that person's agreement.</summary>
    public async Task<Guid> ReferAsync(Guid requisitionId, NewApplication body, UploadedFile? file, CancellationToken ct)
    {
        var me = user.EmploymentId ?? throw new ForbiddenException("Only an employee can suggest somebody.");
        var requisition = await Published().SingleOrDefaultAsync(r => r.Id == requisitionId, ct) ?? throw new NotFoundException("Job");
        var application = await AddAsync(requisition, body with { Channel = Channel.Referral, ReferredById = me, Source = user.DisplayName }, file, ct);
        await TellHrAsync(requisition, "NewApplication", $"/recruitment/{requisition.Id}", ct);
        await db.SaveChangesAsync(ct);
        return application.Id;
    }

    /// <summary>One notice for a requisition is enough until somebody has read it.</summary>
    internal async Task TellHrAsync(Requisition requisition, string kind, string link, CancellationToken ct)
    {
        var people = await accounts.FindAsync(requisition.HiringManagerId is { } manager ? [manager] : [], [Roles.HrAdmin], ct);
        var title = (await positions.GetAsync([requisition.PositionId], ct))[requisition.PositionId].MainTitle;
        await notifications.SendUnlessUnreadAsync(new(kind, title, requisition.Number, link), people.Select(p => p.UserId).ToList(), ct);
    }

    /// <summary>The caller checks who may add somebody, and saves.</summary>
    internal async Task<JobApplication> AddAsync(Requisition requisition, NewApplication body, UploadedFile? file, CancellationToken ct)
    {
        requisition.EnsureOpen();
        if (!body.Consent)
            throw new DomainException("candidate.consent", "The candidate must agree that their details are kept.");
        var now = clock.GetUtcNow();
        var candidate = new Candidate(body.FullName, body.Email, body.Phone, now);
        if (await db.Set<Candidate>().FirstOrDefaultAsync(c => c.Email == candidate.Email, ct) is { } known)
        {
            candidate = known;
            candidate.Agree(now);
        }
        var application = new JobApplication(requisition.Id, candidate, body.Channel, body.Source, body.ReferredById, body.Message, user, now);
        db.Add(application);
        if (file is not null)
            db.Add(new CandidateFile(application.Id, file.Name, file.Content));
        return application;
    }

    public async Task ReviewAsync(Guid id, List<CriterionCheck>? checks, CancellationToken ct)
    {
        var (application, requisition) = await FindApplication(id, ct);
        application.Review(checks, requisition.Criteria.Count, user);
        await db.SaveChangesAsync(ct);
    }

    public async Task MoveAsync(Guid id, Stage to, EndCause? cause, string? reason, CancellationToken ct)
    {
        user.RequireRole(Roles.HrAdmin);
        var (application, requisition) = await FindApplication(id, ct);
        if (to is not (Stage.Rejected or Stage.Withdrawn))
            requisition.EnsureOpen();
        application.Move(to, cause, reason, user, clock.GetUtcNow());
        if (!application.IsActive)
            await EndAsync(application, requisition, ct);
        await db.SaveChangesAsync(ct);
    }

    /// <summary>The seat becomes free again when the candidate leaves, and nobody waits for the interview. The caller saves.</summary>
    internal async Task EndAsync(JobApplication application, Requisition requisition, CancellationToken ct)
    {
        if (await CurrentOffer(application.Id, ct) is { } offer)
        {
            offer.Cancel();
            await LetGo(offer.RequestId, ct);
        }
        var waiting = await db.Set<Interview>().Where(i => i.ApplicationId == application.Id && i.ScoredAt == null && i.CancelledAt == null).ToListAsync(ct);
        await CancelAsync(waiting, requisition, ct);
        foreach (var choice in await db.Set<InterviewChoice>().Where(c => c.ApplicationId == application.Id && c.IsOpen).ToListAsync(ct))
            choice.Close();
    }

    /// <summary>Asks each of them for an interview in one round, and says who has another one at that time.</summary>
    public async Task<(IReadOnlyList<Guid> Ids, IReadOnlyList<string> Busy)> PlanInterviewsAsync(Guid id, InterviewPlan plan, CancellationToken ct)
    {
        user.RequireRole(Roles.HrAdmin);
        var (application, requisition) = await FindApplication(id, ct);
        if (application.Stage != Stage.Interview)
            throw new DomainException("application.stage", "Move the application to the interview step first.");
        var people = plan.InterviewerIds.Distinct().ToList();
        var names = await employees.NamesAsync(people, ct);
        if (people.Count is 0 or > 10 || people.Any(p => !names.ContainsKey(p)))
            throw new NotFoundException("Interviewer");
        var interviews = people.Select(p => new Interview(id, p, plan.Round, plan.At, plan.Minutes, plan.Place)).ToList();
        var end = plan.At.AddMinutes(plan.Minutes);
        var busy = await db.Set<Interview>().Where(i => people.Contains(i.InterviewerId) && i.CancelledAt == null && i.At < end && i.At.AddMinutes(i.Minutes) > plan.At)
            .Select(i => i.InterviewerId).Distinct().ToListAsync(ct);
        db.AddRange(interviews);
        await TellInterviewersAsync(requisition, "InterviewPlanned", people, ct);
        if (plan.TellCandidate)
            await mail.InterviewAsync(application, requisition, interviews[0], InterviewNews.Planned, ct);
        await db.SaveChangesAsync(ct);
        return (interviews.Select(i => i.Id).ToList(), busy.Select(b => names[b]).ToList());
    }

    public async Task ChangeInterviewAsync(Guid interviewId, DateTimeOffset at, int minutes, string? place, bool tellCandidate, CancellationToken ct)
    {
        var (interview, application, requisition) = await FindInterview(interviewId, ct);
        interview.Plan(at, minutes, place);
        await TellInterviewersAsync(requisition, "InterviewMoved", [interview.InterviewerId], ct);
        if (tellCandidate)
            await mail.InterviewAsync(application, requisition, interview, InterviewNews.Moved, ct);
        await db.SaveChangesAsync(ct);
    }

    public async Task CancelInterviewAsync(Guid interviewId, bool tellCandidate, CancellationToken ct)
    {
        var (interview, application, requisition) = await FindInterview(interviewId, ct);
        await CancelAsync([interview], requisition, ct);
        if (tellCandidate)
            await mail.InterviewAsync(application, requisition, interview, InterviewNews.Cancelled, ct);
        await db.SaveChangesAsync(ct);
    }

    private async Task CancelAsync(IReadOnlyList<Interview> interviews, Requisition requisition, CancellationToken ct)
    {
        foreach (var interview in interviews)
            interview.Cancel(clock.GetUtcNow());
        if (interviews.Count > 0)
            await TellInterviewersAsync(requisition, "InterviewCancelled", interviews.Select(i => i.InterviewerId).Distinct().ToList(), ct);
    }

    private async Task<(Interview, JobApplication, Requisition)> FindInterview(Guid id, CancellationToken ct)
    {
        user.RequireRole(Roles.HrAdmin);
        var interview = await db.Set<Interview>().SingleOrDefaultAsync(i => i.Id == id, ct) ?? throw new NotFoundException("Interview");
        var (application, requisition) = await FindApplication(interview.ApplicationId, ct);
        return (interview, application, requisition);
    }

    public async Task WriteAsync(Guid applicationId, string? subject, string? text, CancellationToken ct)
    {
        user.RequireRole(Roles.HrAdmin);
        mail.Write((await FindApplication(applicationId, ct)).Item1, subject, text);
        await db.SaveChangesAsync(ct);
    }

    /// <summary>A notice names the job, never the candidate, whose name must be able to disappear.</summary>
    internal async Task TellInterviewersAsync(Requisition requisition, string kind, IReadOnlyCollection<Guid> interviewers, CancellationToken ct) =>
        await notifications.SendAsync(new(kind, (await positions.GetAsync([requisition.PositionId], ct))[requisition.PositionId].MainTitle, requisition.Number, "/interviews"),
            interviewers, ct);

    public async Task ScoreAsync(Guid interviewId, Recommendation recommendation, List<int?>? ratings, string? comment, CancellationToken ct)
    {
        var interview = await db.Set<Interview>()
            .SingleOrDefaultAsync(i => i.Id == interviewId && i.InterviewerId == user.EmploymentId, ct) ?? throw new NotFoundException("Interview");
        var criteria = await (from a in db.Set<JobApplication>() join r in db.Set<Requisition>() on a.RequisitionId equals r.Id
            where a.Id == interview.ApplicationId select r.Criteria).SingleAsync(ct);
        interview.Score(recommendation, ratings, criteria.Count, comment, clock.GetUtcNow());
        await db.SaveChangesAsync(ct);
    }

    /// <summary>Makes an offer, or sends one that was returned again. Nobody hears of it before the last approval.</summary>
    public async Task<Guid> OfferAsync(Guid id, OfferBody body, CancellationToken ct)
    {
        user.RequireRole(Roles.HrAdmin);
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        var (application, requisition) = await FindApplication(id, ct);
        requisition.EnsureOpen();
        var position = (await positions.LockAsync(requisition.PositionId, ct))!;
        var offer = await CurrentOffer(id, ct);
        var status = offer is null ? (RequestStatus?)null : (await workflow.StatusesAsync([offer.RequestId!.Value], ct))[offer.RequestId.Value];
        if (status is RequestStatus.Pending or RequestStatus.Approved)
            throw new ConflictException("This candidate already has an offer.");
        if (status == RequestStatus.Rejected)
        {
            offer!.Cancel();
            await db.SaveChangesAsync(ct);
            offer = null;
        }
        if (application.Stage is not (Stage.Interview or Stage.Offer))
            throw new DomainException("application.stage", "An offer comes after the interview.");
        if (!await db.Set<Interview>().AnyAsync(i => i.ApplicationId == id && i.ScoredAt != null, ct))
            throw new DomainException("offer.no_interview", "At least one interview result is needed before an offer.");
        if (body.StartDate < calendar.Today)
            throw new DomainException("offer.date", "The start date has passed.");
        var others = await (from o in db.Set<Offer>()
                            join a in db.Set<JobApplication>() on o.ApplicationId equals a.Id
                            where a.RequisitionId == requisition.Id && a.Id != id && a.Stage == Stage.Offer
                                && o.State != OfferState.Cancelled && o.State != OfferState.Declined
                            select o.Id).CountAsync(ct);
        if (requisition.Hired + others >= requisition.Seats)
            throw new DomainException("offer.no_seats", "Every seat of this requisition already has an offer.");

        if (offer is null)
            db.Add(offer = new Offer(id));
        offer.Set(body.Salary, body.Currency, body.StartDate, body.ManagerId, body.AnswerBy, body.More);
        if (application.Stage != Stage.Offer)
            application.Add(Stage.Offer, null, user, clock.GetUtcNow());
        var manager = body.ManagerId is { } m
            ? (await employees.NamesAsync([m], ct)).GetValueOrDefault(m) ?? throw new NotFoundException("Manager") : null;
        offer.RequestId = await Submit(offer.RequestId, new WorkflowSubmission(
            OfferType, application.Candidate.FullName, offer.Id, null,
            Json(new OfferPayload(id, requisition.Number, position.Title, position.Department, position.Grade, offer.Salary, offer.Currency, offer.StartDate, manager, offer.More)),
            requisition.HiringManagerId, null, null, position.DepartmentId, new Dictionary<string, string>
            {
                ["salary"] = offer.Salary.ToString(CultureInfo.InvariantCulture), ["gradeRank"] = position.GradeRank.ToString(CultureInfo.InvariantCulture),
            }), ct);
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return offer.RequestId.Value;
    }

    public async Task AnswerAsync(Guid id, bool accepted, CancellationToken ct)
    {
        user.RequireRole(Roles.HrAdmin);
        var (application, _) = await FindApplication(id, ct);
        application.EnsureActive();
        var offer = await CurrentOffer(id, ct) ?? throw new NotFoundException("Offer");
        offer.Answer(accepted);
        await db.SaveChangesAsync(ct);
    }

    /// <summary>Makes the employee, counts the seat and ends the application, all or nothing.</summary>
    public async Task<Guid> HireAsync(Guid id, string employeeNo, string reasonCode, CancellationToken ct)
    {
        user.RequireRole(Roles.HrAdmin);
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        var (application, requisition) = await FindApplication(id, ct);
        application.EnsureActive();
        if (await CurrentOffer(id, ct) is not { State: OfferState.Accepted } offer)
            throw new DomainException("offer.not_accepted", "The candidate must accept the offer first.");
        if (await db.Set<CandidateCheck>().AnyAsync(c => c.ApplicationId == id && c.State == CheckState.Open, ct))
            throw new DomainException("check.open", "Finish the open checks of this candidate first.");
        var candidate = application.Candidate;
        var employment = await hiring.HireAsync(new NewHire(employeeNo, candidate.FullName, candidate.Email, candidate.Phone,
            offer.StartDate, requisition.PositionId, offer.ManagerId, reasonCode,
            EmploymentType: offer.More.EmploymentType, ContractUntil: offer.More.ContractUntil, ProbationMonths: offer.More.ProbationMonths ?? 6), ct);
        requisition.CountHire();
        application.Add(Stage.Hired, null, user, clock.GetUtcNow());
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return employment;
    }

    /// <summary>Removes what identifies the person, and the CV. The steps stay, for the count and the audit.</summary>
    public async Task EraseAsync(Guid candidateId, CancellationToken ct)
    {
        user.RequireRole(Roles.HrAdmin);
        await ForgetAsync(candidateId, ct);
        await db.SaveChangesAsync(ct);
    }

    /// <summary>The caller saves.</summary>
    internal async Task ForgetAsync(Guid candidateId, CancellationToken ct)
    {
        var candidate = await db.Set<Candidate>().SingleOrDefaultAsync(c => c.Id == candidateId, ct) ?? throw new NotFoundException("Candidate");
        var applications = await db.Set<JobApplication>().Include(a => a.Moves).Where(a => a.CandidateId == candidateId).ToListAsync(ct);
        if (applications.Any(a => a.IsActive))
            throw new DomainException("candidate.active", "End the candidate's applications first.");
        var ids = applications.Select(a => a.Id).ToList();
        candidate.Erase();
        foreach (var application in applications)
            application.Forget();
        foreach (var interview in await db.Set<Interview>().Where(i => ids.Contains(i.ApplicationId)).ToListAsync(ct))
            interview.Forget();
        foreach (var test in await db.Set<Assessment>().Where(t => ids.Contains(t.ApplicationId)).ToListAsync(ct))
            test.Forget();
        db.RemoveRange(await db.Set<CandidateCheck>().Where(c => ids.Contains(c.ApplicationId)).ToListAsync(ct));
        await drafting.ForgetAsync(ids, ct);
        await email.ForgetAsync(ids, ct);
        await workflow.ForgetAsync(await db.Set<Offer>().Where(o => ids.Contains(o.ApplicationId)).Select(o => o.Id).ToListAsync(ct), ct);
        db.RemoveRange(await db.Set<CandidateFile>().Where(f => ids.Contains(f.ApplicationId)).ToListAsync(ct));
    }

    public async Task<Requisition> Find(Guid id, CancellationToken ct) =>
        await Visible().SingleOrDefaultAsync(r => r.Id == id, ct) ?? throw new NotFoundException("Requisition");

    public async Task<(JobApplication, Requisition)> FindApplication(Guid id, CancellationToken ct)
    {
        var application = await db.Set<JobApplication>().Include(a => a.Candidate).Include(a => a.Moves).SingleOrDefaultAsync(a => a.Id == id, ct)
            ?? throw new NotFoundException("Application");
        return (application, await Visible().SingleOrDefaultAsync(r => r.Id == application.RequisitionId, ct) ?? throw new NotFoundException("Application"));
    }

    public Task<Offer?> CurrentOffer(Guid applicationId, CancellationToken ct) =>
        db.Set<Offer>().SingleOrDefaultAsync(o =>
            o.ApplicationId == applicationId && o.State != OfferState.Cancelled && o.State != OfferState.Declined, ct);

    /// <summary>Approved seats that nobody holds and no other requisition is filling.</summary>
    private async Task<int> Vacant(PositionInfo position, Guid except, CancellationToken ct)
    {
        var others = await db.Set<Requisition>()
            .Where(r => r.PositionId == position.Id && r.Id != except && r.State != RequisitionState.Closed).SumAsync(r => r.Seats - r.Hired, ct);
        return Math.Max(0, position.ApprovedHeadcount - await employees.SeatsTakenAsync(position.Id, ct) - others);
    }

    private async Task<Guid> Submit(Guid? requestId, WorkflowSubmission submission, CancellationToken ct)
    {
        if (requestId is not { } id)
            return await workflow.SubmitAsync(submission, ct);
        await workflow.ResubmitAsync(id, submission, ct);
        return id;
    }

    /// <summary>Nobody needs to decide about something that has ended.</summary>
    private async Task LetGo(Guid? requestId, CancellationToken ct)
    {
        if (requestId is { } id && (await workflow.StatusesAsync([id], ct))[id] is RequestStatus.Pending or RequestStatus.Returned)
            await workflow.WithdrawAsync(id, null, ct);
    }

    private async Task<string> NextNumber(CancellationToken ct)
    {
        var start = $"REQ-{calendar.Today.Year}-";
        // Two at the same moment get the same number, and the unique index stops the second.
        return start + (await db.Set<Requisition>().CountAsync(r => r.Number.StartsWith(start), ct) + 1).ToString("0000");
    }

    private static string Json<T>(T payload) => JsonSerializer.Serialize(payload, JsonSerializerOptions.Web);
}

/// <summary>Runs inside the transaction of the last approval.</summary>
internal sealed class RecruitmentApprovals(HrmsDbContext db, TimeProvider clock) : IApprovedChangeHandler
{
    public bool Handles(string transactionType) => transactionType is RecruitmentService.RequisitionType or RecruitmentService.OfferType;

    public IReadOnlyList<WorkflowFact> Facts(string transactionType) =>
        [new(transactionType == RecruitmentService.OfferType ? "salary" : "seats", true), new("gradeRank", true)];

    /// <summary>The seat becomes free again for somebody else.</summary>
    public async Task WithdrawnAsync(WorkflowRequestInfo request, CancellationToken ct)
    {
        if (request.TransactionType == RecruitmentService.RequisitionType)
        {
            if (await db.Set<Requisition>().SingleAsync(r => r.Id == request.SubjectId, ct) is { State: not RequisitionState.Closed } requisition)
                requisition.Close();
        }
        else
        {
            (await db.Set<Offer>().SingleAsync(o => o.Id == request.SubjectId, ct)).Cancel();
        }
    }

    public async Task ApplyAsync(WorkflowRequestInfo request, CancellationToken ct)
    {
        if (request.TransactionType == RecruitmentService.RequisitionType)
        {
            var requisition = await db.Set<Requisition>().SingleAsync(r => r.Id == request.SubjectId, ct);
            if (requisition.State == RequisitionState.Closed)
                throw new DomainException("requisition.closed", "This requisition is closed.");
            requisition.Open(clock.GetUtcNow());
            return;
        }
        var offer = await db.Set<Offer>().SingleAsync(o => o.Id == request.SubjectId, ct);
        if (offer.State != OfferState.Submitted)
            throw new DomainException("application.ended", "This candidate is no longer in the process.");
        offer.Approve();
    }
}
