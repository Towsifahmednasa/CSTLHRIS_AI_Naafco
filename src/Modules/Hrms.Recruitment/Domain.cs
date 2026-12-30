using Hrms.Contracts;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Serialization;
using Hrms.Platform;

namespace Hrms.Recruitment;

/// <summary>Something the job needs. Candidates are compared with these only, never with anything personal.</summary>
public sealed record Criterion(string Text, bool Required);

public enum RequisitionState { Submitted, Open, Closed }

[JsonConverter(typeof(JsonStringEnumConverter<SeatCause>))]
public enum SeatCause { NewSeat, Replacement, Growth, Project }

/// <summary>What the job offers and asks for, beyond the description.</summary>
/// <param name="ShowsSalary">Whether the career page may tell the range.</param>
public sealed record RequisitionMore(
    SeatCause? Cause = null, string? Replaces = null, string? EmploymentType = null, WorkPlace? WorkPlace = null, decimal? WeeklyHours = null, decimal? MinSalary = null, decimal? MaxSalary = null,
    bool ShowsSalary = false, string? Education = null, int? MinYears = null, string? Benefits = null)
{
    public RequisitionMore Checked()
    {
        Employment.Check(EmploymentType);
        if (WeeklyHours is <= 0 or > 84 || MinSalary < 0 || MaxSalary < MinSalary || MaxSalary > 1_000_000_000 || MinYears is < 0 or > 60)
            throw new DomainException("requisition.more", "Check the hours, the salary range and the years of experience.");
        return this with { Replaces = Words.Optional(Replaces), Education = Words.Optional(Education, 500), Benefits = Words.Optional(Benefits, 2000) };
    }
}

/// <summary>What is offered beside the salary. The kind of employment, its end and the probation go on into the contract.</summary>
public sealed record OfferMore(string? EmploymentType = null, DateOnly? ContractUntil = null, int? ProbationMonths = null, decimal? SigningBonus = null, string? Allowances = null, string? Benefits = null)
{
    public OfferMore Checked(DateOnly startDate)
    {
        Employment.Check(EmploymentType);
        if (ProbationMonths is < 0 or > 36 || SigningBonus is < 0 or > 1_000_000_000 || ContractUntil <= startDate || (EmploymentType == "FixedTerm" && ContractUntil is null))
            throw new DomainException("offer.more", "Check the end of the contract, the probation and the bonus. A fixed term needs an end.");
        return this with { Allowances = Words.Optional(Allowances, 1000), Benefits = Words.Optional(Benefits, 2000) };
    }
}

internal static class Employment
{
    /// <summary>The kinds that Employees knows. A wrong word would only be found on the day of the hire.</summary>
    private static readonly string[] Kinds = ["Permanent", "FixedTerm", "Temporary", "Intern"];

    public static void Check(string? kind)
    {
        if (kind is not null && !Kinds.Contains(kind))
            throw new DomainException("employee.type", "Choose the kind of employment.");
    }
}

/// <summary>The permission to look for people for approved seats that are empty.</summary>
public sealed class Requisition : TenantEntity
{
    private Requisition() { }

    public Requisition(string number, Guid positionId, Guid? hiringManagerId)
    {
        (Number, PositionId, HiringManagerId) = (number, positionId, hiringManagerId);
    }

    public string Number { get; private set; } = "";
    public Guid PositionId { get; private set; }
    public Guid? HiringManagerId { get; private set; }
    public int Seats { get; private set; }
    public string Reason { get; private set; } = "";
    public string Description { get; private set; } = "";
    public DateOnly NeededBy { get; private set; }
    public List<Criterion> Criteria { get; private set; } = [];
    public RequisitionMore More { get; private set; } = new();
    public RequisitionState State { get; private set; }
    public Guid? RequestId { get; internal set; }
    public int Hired { get; private set; }
    public DateTimeOffset? OpenedAt { get; private set; }

    /// <summary>HR decides whether the job is shown, and until when. Colleagues see it too, to suggest somebody.</summary>
    public bool IsPublished { get; private set; }
    public DateOnly? PublishedUntil { get; private set; }
    public DateOnly? PublishedOn { get; private set; }
    public string? Place { get; private set; }
    public byte[] RowVersion { get; private set; } = [];

    public void Describe(int seats, string? reason, string? description, DateOnly neededBy, IReadOnlyList<Criterion>? criteria, RequisitionMore? more = null)
    {
        if (State != RequisitionState.Submitted)
            throw new DomainException("requisition.approved", "An approved requisition cannot be changed.");
        if (seats < 1)
            throw new DomainException("requisition.seats", "Ask for at least one seat.");
        if (criteria is null || criteria.Count is 0 or > 15 || criteria.Any(c => string.IsNullOrWhiteSpace(c.Text) || c.Text.Length > 300))
            throw new DomainException("requisition.criteria", "Give 1 to 15 criteria of up to 300 characters.");
        if (string.IsNullOrWhiteSpace(reason) || reason.Length > 1000 || string.IsNullOrWhiteSpace(description) || description.Length > 8000)
            throw new DomainException("requisition.text", "A reason and a job description are required.");
        (Seats, Reason, Description, NeededBy) = (seats, reason.Trim(), description.Trim(), neededBy);
        Criteria = criteria.Select(c => new Criterion(c.Text.Trim(), c.Required)).ToList();
        More = (more ?? new()).Checked();
    }

    public void Open(DateTimeOffset now) => (State, OpenedAt) = (RequisitionState.Open, now);

    public void Publish(DateOnly until, string? place, DateOnly today)
    {
        EnsureOpen();
        if (until < today || place?.Length > 200)
            throw new DomainException("posting.until", "Give a last day that has not passed.");
        PublishedOn = IsPublished ? PublishedOn ?? today : today;
        (IsPublished, PublishedUntil, Place) = (true, until, string.IsNullOrWhiteSpace(place) ? null : place.Trim());
    }

    public void Unpublish() => IsPublished = false;

    public void Close()
    {
        if (State == RequisitionState.Closed)
            throw new DomainException("requisition.closed", "This requisition is closed.");
        State = RequisitionState.Closed;
    }

    public void EnsureOpen()
    {
        if (State != RequisitionState.Open)
            throw new DomainException("requisition.not_open", "This requisition is not open.");
    }

    public void CountHire()
    {
        EnsureOpen();
        if (++Hired == Seats)
            State = RequisitionState.Closed;
    }
}

/// <summary>A person who agreed that the company may keep their details for hiring, until a date.</summary>
public sealed class Candidate : TenantEntity
{
    public static readonly int MonthsKept = 12;

    private Candidate() { }

    public Candidate(string? fullName, string? email, string? phone, DateTimeOffset consentAt)
    {
        if (string.IsNullOrWhiteSpace(fullName) || fullName.Length > 200 || string.IsNullOrWhiteSpace(email) || !email.Contains('@') || email.Length > 200)
            throw new DomainException("candidate.required", "A name and an email address are required.");
        (FullName, Email, Phone) = (fullName.Trim(), email.Trim().ToLowerInvariant(), string.IsNullOrWhiteSpace(phone) ? null : phone.Trim());
        Agree(consentAt);
    }

    [Sensitive] public string FullName { get; private set; } = "";
    [Sensitive] public string? Email { get; private set; }
    [Sensitive] public string? Phone { get; private set; }
    public DateTimeOffset ConsentAt { get; private set; }
    public DateOnly KeepUntil { get; private set; }
    public bool IsErased { get; private set; }

    /// <summary>HR wants to think of this person when another job opens.</summary>
    public DateOnly? InPoolSince { get; private set; }
    [Sensitive] public string? PoolNote { get; private set; }

    public void Remember(bool isIn, string? note, DateOnly today) =>
        (InPoolSince, PoolNote) = isIn ? ((DateOnly?)(InPoolSince ?? today), Words.Optional(note, 1000)) : ((DateOnly?)null, (string?)null);

    public void Agree(DateTimeOffset at) => (ConsentAt, KeepUntil) = (at, DateOnly.FromDateTime(at.UtcDateTime).AddMonths(MonthsKept));

    public void Erase() => (FullName, Email, Phone, PoolNote, InPoolSince, IsErased) = ("–", null, null, null, null, true);
}

/// <summary>The CV as it was given. Kept apart, so that lists never load it.</summary>
public sealed class CandidateFile : TenantEntity
{
    private const int MaxBytes = 5 * 1024 * 1024;

    private CandidateFile() { }

    public CandidateFile(Guid applicationId, string fileName, byte[] content)
    {
        var (type, start) = Path.GetExtension(fileName).ToLowerInvariant() switch
        {
            ".pdf" => ("application/pdf", "%PDF-"u8.ToArray()),
            ".docx" => ("application/vnd.openxmlformats-officedocument.wordprocessingml.document", "PK\u0003\u0004"u8.ToArray()),
            _ => ("", []),
        };
        if (type == "" || content.Length > MaxBytes || !content.AsSpan().StartsWith(start))
            throw new DomainException("candidate.file", "The CV must be a PDF or Word (.docx) file of up to 5 MB.");
        (ApplicationId, FileName, ContentType, Content) = (applicationId, Path.GetFileName(fileName), type, content);
        Sha256 = Convert.ToHexString(SHA256.HashData(content));
    }

    public Guid ApplicationId { get; private set; }
    [Sensitive] public string FileName { get; private set; } = "";
    public string ContentType { get; private set; } = "";
    public string Sha256 { get; private set; } = "";
    [Sensitive] public byte[] Content { get; private set; } = [];
}

/// <summary>How the candidate came to us.</summary>
public enum Channel { Other, CareerPage, Referral, JobBoard, Agency, SocialMedia, WalkIn, TalentPool }

/// <summary>Why an application ended. Counted in the report, so it is a choice and not free text.</summary>
public enum EndCause { Other, MissingRequirement, TestResult, InterviewResult, CheckResult, BetterCandidate, Salary, JobClosed, NoAnswer, CandidateWithdrew }

public enum Stage { Applied, Screening, Interview, Offer, Hired, Rejected, Withdrawn }

[JsonConverter(typeof(JsonStringEnumConverter<CheckResult>))]
public enum CheckResult { Met, NotMet, Unknown }

/// <summary>What a reviewer found about one criterion, and where in the CV it stands.</summary>
public sealed record CriterionCheck(CheckResult Result, string? Evidence);

/// <summary>One step of an application, kept for the record.</summary>
public sealed class StageMove : TenantEntity
{
    public Guid ApplicationId { get; internal set; }
    public int Order { get; internal set; }
    public Stage To { get; internal set; }
    public EndCause? Cause { get; internal set; }
    [Sensitive] public string? Reason { get; internal set; }
    public string ByName { get; internal set; } = "";
    public DateTimeOffset At { get; internal set; }
}

public sealed class JobApplication : TenantEntity
{
    private readonly List<StageMove> _moves = [];

    private const int MaxMessage = 4000;

    private JobApplication() { }

    public JobApplication(Guid requisitionId, Candidate candidate, Channel channel, string? source, Guid? referredById, string? message, ICurrentUser user, DateTimeOffset now)
    {
        if (!Enum.IsDefined(channel))
            throw new DomainException("application.channel", "Choose how the candidate came to us.");
        (Channel, ReferredById) = (channel, referredById);
        AddMessage(message);
        (RequisitionId, Candidate, CandidateId) = (requisitionId, candidate, candidate.Id);
        Source = source?.Trim() is { Length: > 0 and <= 200 } text ? text : null;
        Add(Stage.Applied, null, user, now);
    }

    public Guid RequisitionId { get; private set; }
    public Guid CandidateId { get; private set; }
    public Candidate Candidate { get; private set; } = null!;
    public Channel Channel { get; private set; }
    public string? Source { get; private set; }
    public Guid? ReferredById { get; private set; }

    /// <summary>What the candidate wrote, with later corrections below it.</summary>
    [Sensitive] public string? Message { get; private set; }

    /// <summary>Proves on the career page that somebody is this candidate. Only its hash is kept.</summary>
    [Sensitive] public string? CodeHash { get; private set; }
    public Stage Stage { get; private set; }

    /// <summary>One for each criterion of the requisition, in the same order. Empty until somebody has reviewed.</summary>
    [Sensitive] public List<CriterionCheck> Checks { get; private set; } = [];
    public string? CheckedByName { get; private set; }
    public byte[] RowVersion { get; private set; } = [];
    public IReadOnlyList<StageMove> Moves => _moves;
    public bool IsActive => Stage is not (Stage.Hired or Stage.Rejected or Stage.Withdrawn);

    public void AddMessage(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return;
        var whole = Message is null ? text.Trim() : $"{Message}\n\n{text.Trim()}";
        Message = whole.Length <= MaxMessage ? whole : throw new DomainException("application.message", "The message may hold 4000 characters.");
    }

    public string NewCode()
    {
        // No letters or digits that look alike.
        var code = RandomNumberGenerator.GetString("ABCDEFGHJKMNPQRSTUVWXYZ23456789", 10);
        CodeHash = HashOf(code);
        return code;
    }

    public static string HashOf(string code) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(code.Trim().ToUpperInvariant())));

    public void Review(IReadOnlyList<CriterionCheck>? checks, int criteria, ICurrentUser user)
    {
        EnsureActive();
        if (checks is null || checks.Count != criteria || checks.Any(c => c.Evidence?.Length > 1000))
            throw new DomainException("application.checks", "Give one result for each criterion.");
        (Checks, CheckedByName) = (checks.ToList(), user.DisplayName);
    }

    /// <summary>A step a person decides. An offer and a hire have their own rules and do not come through here.</summary>
    public void Move(Stage to, EndCause? cause, string? reason, ICurrentUser user, DateTimeOffset now)
    {
        var ends = to is Stage.Rejected or Stage.Withdrawn;
        var allowed = ends ? IsActive : (Stage, to) is (Stage.Applied, Stage.Screening) or (Stage.Screening, Stage.Interview)
            or (Stage.Rejected, Stage.Screening);
        if (!allowed)
            throw new DomainException("application.stage", "The application cannot go to this step from here.");
        if (to == Stage.Interview && Checks.Count == 0)
            throw new DomainException("application.unchecked", "Compare the CV with the criteria first.");
        if (cause is { } given && (!ends || !Enum.IsDefined(given)))
            throw new DomainException("application.reason", "Give a reason.");
        // A cause from the list says enough. Without one, or for anything else, the reason is written out.
        if ((ends || Stage == Stage.Rejected) && cause is null or EndCause.Other && string.IsNullOrWhiteSpace(reason))
            throw new DomainException("application.reason", "Give a reason.");
        Add(to, reason, user, now, ends ? cause ?? EndCause.Other : null);
    }

    public void Forget()
    {
        (Checks, Message, CodeHash) = ([], null, null);
        foreach (var move in _moves)
            move.Reason = null;
    }

    public void EnsureActive()
    {
        if (!IsActive)
            throw new DomainException("application.ended", "This application has ended.");
    }

    internal void Add(Stage to, string? reason, ICurrentUser user, DateTimeOffset now, EndCause? cause = null)
    {
        if (reason?.Length > 1000)
            throw new DomainException("application.reason", "The reason may hold 1000 characters.");
        Stage = to;
        _moves.Add(new StageMove
        {
            ApplicationId = Id, Order = _moves.Count + 1, To = to, Cause = cause, Reason = reason?.Trim(), ByName = user.DisplayName, At = now,
        });
    }
}

public enum Recommendation { Yes, Unsure, No }

/// <summary>One interviewer's meeting with a candidate, and what they thought of it.</summary>
public sealed class Interview : TenantEntity
{
    private Interview() { }

    public Interview(Guid applicationId, Guid interviewerId, string? round, DateTimeOffset at, int minutes, string? place)
    {
        (ApplicationId, InterviewerId, Round) = (applicationId, interviewerId, round?.Trim() ?? "");
        if (Round.Length > 100)
            throw new DomainException("interview.time", "The name of the round may hold 100 characters.");
        Plan(at, minutes, place);
    }

    public Guid ApplicationId { get; private set; }
    public Guid InterviewerId { get; private set; }
    /// <summary>Several people can see a candidate in one round, and one person in several rounds.</summary>
    public string Round { get; private set; } = "";
    public DateTimeOffset At { get; private set; }
    public int Minutes { get; private set; }
    public string? Place { get; private set; }
    public DateTimeOffset? CancelledAt { get; private set; }

    /// <summary>The interviewer has been asked for the missing result.</summary>
    public bool IsReminded { get; internal set; }

    /// <summary>1 to 5 for each criterion of the requisition, in the same order. Empty where it was not talked about.</summary>
    [Sensitive] public List<int?> Ratings { get; private set; } = [];
    public Recommendation? Recommendation { get; private set; }
    [Sensitive] public string? Comment { get; private set; }
    public DateTimeOffset? ScoredAt { get; private set; }

    public void Plan(DateTimeOffset at, int minutes, string? place)
    {
        EnsureWaiting();
        if (minutes is < 5 or > 600 || place?.Length > 500)
            throw new DomainException("interview.time", "An interview takes 5 to 600 minutes.");
        (At, Minutes, Place, IsReminded) = (at, minutes, string.IsNullOrWhiteSpace(place) ? null : place.Trim(), false);
    }

    public void Cancel(DateTimeOffset now)
    {
        EnsureWaiting();
        CancelledAt = now;
    }

    private void EnsureWaiting()
    {
        if (ScoredAt is not null || CancelledAt is not null)
            throw new DomainException("interview.over", "This interview is over or cancelled.");
    }

    public void Score(Recommendation recommendation, IReadOnlyList<int?>? ratings, int criteria, string? comment, DateTimeOffset now)
    {
        if (CancelledAt is not null)
            throw new DomainException("interview.over", "This interview is over or cancelled.");
        ratings ??= new int?[criteria];
        if (ratings.Count != criteria || ratings.Any(r => r is < 1 or > 5))
            throw new DomainException("interview.ratings", "Rate each criterion from 1 to 5, or leave it empty.");
        if (ScoredAt is not null)
            throw new ConflictException("This interview already has its result.");
        if (string.IsNullOrWhiteSpace(comment) || comment.Length > 2000)
            throw new DomainException("interview.comment", "Write what the recommendation rests on.");
        (Recommendation, Ratings, Comment, ScoredAt) = (recommendation, ratings.ToList(), comment.Trim(), now);
    }

    public void Forget() => Comment = null;
}

public enum OfferState { Submitted, Approved, Accepted, Declined, Cancelled }

[Confidential(Roles.Payroll, Roles.HrHead)]
public sealed class Offer : TenantEntity
{
    private Offer() { }

    public Offer(Guid applicationId) => ApplicationId = applicationId;

    public Guid ApplicationId { get; private set; }
    [Sensitive] public decimal Salary { get; private set; }
    public string Currency { get; private set; } = "";
    public DateOnly StartDate { get; private set; }
    public Guid? ManagerId { get; private set; }
    public DateOnly? AnswerBy { get; private set; }
    [Sensitive] public OfferMore More { get; private set; } = new();
    public Guid? RequestId { get; internal set; }
    public OfferState State { get; private set; }
    public byte[] RowVersion { get; private set; } = [];

    public void Set(decimal salary, string? currency, DateOnly startDate, Guid? managerId, DateOnly? answerBy, OfferMore? more = null)
    {
        if (answerBy > startDate)
            throw new DomainException("offer.answer_by", "The last day to answer must not be after the start date.");
        if (salary is <= 0 or >= 1_000_000_000_000 || currency is not { Length: 3 } || !currency.All(char.IsAsciiLetterUpper))
            throw new DomainException("offer.salary", "Give a salary above zero and a currency such as BDT.");
        (Salary, Currency, StartDate, ManagerId, AnswerBy) = (salary, currency, startDate, managerId, answerBy);
        More = (more ?? new()).Checked(startDate);
    }

    public void Approve() => State = OfferState.Approved;
    public void Cancel() => State = OfferState.Cancelled;

    public void Answer(bool accepted)
    {
        if (State != OfferState.Approved)
            throw new DomainException("offer.not_approved", "Only an approved offer can be answered.");
        State = accepted ? OfferState.Accepted : OfferState.Declined;
    }
}
