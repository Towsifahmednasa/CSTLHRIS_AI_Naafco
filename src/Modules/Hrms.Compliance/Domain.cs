using Hrms.Contracts;
using Hrms.Platform;

namespace Hrms.Compliance;

/// <param name="AnswerDays">Days that somebody has to answer an allegation.</param>
/// <param name="AppealDays">Days in which they can object to the decision.</param>
/// <param name="WarningMonths">After so many months a warning no longer counts.</param>
public sealed record ComplianceSettingsData(int AnswerDays, int AppealDays, int WarningMonths);

public sealed class ComplianceSettings(ComplianceSettingsData data) : TenantEntity
{
    private ComplianceSettings() : this(null!) { }

    public ComplianceSettingsData Data { get; private set; } = data;

    public void Set(ComplianceSettingsData d) => Data = d is { AnswerDays: >= 1 and <= 90, AppealDays: >= 1 and <= 90, WarningMonths: >= 1 and <= 60 } ? d : throw new DomainException("comp.settings", "Check the days and months.");
}

public enum Area { Labour, Tax, Safety, Licence, Data, Other }
public enum Frequency { Once, Monthly, EveryTwoMonths, Quarterly, HalfYearly, Yearly }

/// <summary>Something that the law, an authority or a contract asks the company to do.</summary>
/// <param name="Source">Where it is written.</param>
/// <param name="WarnDays">So many days before, the owner is reminded.</param>
public sealed record DutyData(string Title, string? TitleBn, string? About, Area Area, string? Source, Frequency Frequency, DateOnly FirstDue, Guid OwnerId, int WarnDays, bool NeedsProof, bool IsRetired = false)
{
    public string In(bool bangla) => bangla ? TitleBn ?? Title : Title;

    public DutyData Checked() => WarnDays is < 0 or > 180 || !Enum.IsDefined(Area) || !Enum.IsDefined(Frequency) || FirstDue.Year is < 2000 or > 2200
        ? throw new DomainException("comp.duty", "Check the day, how often it comes, and the reminder.")
        : this with { Title = Words.Text(Title), TitleBn = Words.Optional(TitleBn), About = Words.Optional(About, 2000), Source = Words.Optional(Source, 500) };

    /// <summary>The days on which it is due, from one day to another.</summary>
    public IEnumerable<DateOnly> Days(DateOnly from, DateOnly to)
    {
        var months = Frequency switch { Frequency.Monthly => 1, Frequency.EveryTwoMonths => 2, Frequency.Quarterly => 3, Frequency.HalfYearly => 6, Frequency.Yearly => 12, _ => 0 };
        if (months == 0)
        {
            if (FirstDue <= to)
                yield return FirstDue; // also when it is late already
            yield break;
        }
        // Counted from the first day each time, so that the 31st comes back after a shorter month.
        for (var i = 0; FirstDue.AddMonths(i * months) is var day && day <= to; i++)
        {
            if (day >= from)
                yield return day;
        }
    }
}

public sealed class Duty(DutyData data) : TenantEntity
{
    private Duty() : this(null!) { }

    public DutyData Data { get; internal set; } = data;
}

public enum DutyState { Open, Done, NotNeeded }

/// <summary>The duty on one day.</summary>
public sealed class DutyTask(Guid dutyId, DateOnly due, Guid ownerId) : TenantEntity
{
    public Guid DutyId { get; private set; } = dutyId;
    public DateOnly Due { get; private set; } = due;
    public Guid OwnerId { get; internal set; } = ownerId;
    public DutyState State { get; internal set; }
    public DateOnly? DoneOn { get; internal set; }
    public string? DoneBy { get; internal set; }
    public string? Note { get; internal set; }
    public bool ToldSoon { get; internal set; }
    public bool ToldLate { get; internal set; }
}

public enum FileOwner { DutyTask, Incident, Discipline, Contractor, ContractorWorker }

/// <summary>Proof of a duty, a picture of an incident, or a paper of a contractor.</summary>
/// <param name="isShared">For a disciplinary case: the employee sees it too.</param>
public sealed class ComplianceFile(FileOwner owner, Guid ownerId, string name, string contentType, byte[] content, bool isShared, string addedBy, DateTimeOffset addedAt) : TenantEntity, INotAudited
{
    public FileOwner Owner { get; private set; } = owner;
    public Guid OwnerId { get; private set; } = ownerId;
    public string Name { get; private set; } = name;
    public string ContentType { get; private set; } = contentType;
    public byte[] Content { get; private set; } = content;
    public bool IsShared { get; private set; } = isShared;
    public string AddedBy { get; private set; } = addedBy;
    public DateTimeOffset AddedAt { get; private set; } = addedAt;
}

public enum IncidentKind { Accident, NearMiss, Fire, Security, Data, Other }
public enum Severity { Low, Medium, High, Critical }
public enum IncidentState { Reported, Investigating, Closed }

public sealed record IncidentAction(string Id, string Text, Guid OwnerId, DateOnly Due, DateOnly? DoneOn, bool IsReminded);

/// <summary>What the labour inspector and the insurer ask for.</summary>
public sealed record IncidentMore(
    string? HurtPeople = null, string? Injury = null, string? BodyPart = null, string? Treatment = null, string? Witnesses = null, string? Equipment = null, string? DoneAtOnce = null,
    bool MustTellAuthority = false, DateOnly? ToldAuthorityOn = null, string? AuthorityNo = null)
{
    public IncidentMore Checked() => this with
    {
        HurtPeople = Words.Optional(HurtPeople, 500), Injury = Words.Optional(Injury), BodyPart = Words.Optional(BodyPart), Treatment = Words.Optional(Treatment, 500), Witnesses = Words.Optional(Witnesses, 500),
        Equipment = Words.Optional(Equipment), DoneAtOnce = Words.Optional(DoneAtOnce, 1000), AuthorityNo = Words.Optional(AuthorityNo, 50),
    };
}

/// <summary>Something went wrong, or nearly did.</summary>
public sealed class Incident(string number, IncidentKind kind, DateTime at, string place, string text, Guid? reportedById, string reportedBy) : TenantEntity
{
    public string Number { get; private set; } = number;
    public IncidentKind Kind { get; internal set; } = kind;
    public DateTime At { get; private set; } = at;
    public string Place { get; private set; } = place;
    [Sensitive] public string Text { get; private set; } = text;
    public Guid? ReportedById { get; private set; } = reportedById;
    public string ReportedBy { get; private set; } = reportedBy;
    public IncidentState State { get; internal set; }
    public Severity Severity { get; internal set; } = Severity.Medium;
    public int Hurt { get; internal set; }
    public int LostDays { get; internal set; }
    [Sensitive] public string? Cause { get; internal set; }
    [Sensitive] public string? Result { get; internal set; }
    [Sensitive] public IncidentMore More { get; internal set; } = new();
    public List<IncidentAction> Actions { get; internal set; } = [];
    public DateOnly? ClosedOn { get; internal set; }
    public string? ClosedBy { get; internal set; }
}

public enum DisciplineState { Raised, Dropped, Noticed, Answered, Proposed, Decided, Appealed, Final }
public enum DisciplineOutcome { NoAction, VerbalWarning, WrittenWarning, FinalWarning, Suspension, Dismissal }

/// <summary>An allegation against an employee, from the first word to the end of the appeal.</summary>
[Confidential(Roles.Cases, Roles.HrHead)]
public sealed class Discipline(string number, Guid employmentId, string text, DateOnly on, string raisedBy, string raisedByUserId) : TenantEntity
{
    public string Number { get; private set; } = number;
    public Guid EmploymentId { get; private set; } = employmentId;

    /// <summary>What whoever raised it wrote. The employee reads the notice, not this.</summary>
    [Sensitive] public string Text { get; private set; } = text;
    public DateOnly On { get; private set; } = on;
    public string RaisedBy { get; private set; } = raisedBy;
    public string RaisedByUserId { get; private set; } = raisedByUserId;
    public DisciplineState State { get; internal set; }

    [Sensitive] public string? Notice { get; internal set; }
    public DateOnly? NoticedOn { get; internal set; }
    public DateOnly? AnswerBy { get; internal set; }
    [Sensitive] public string? Answer { get; internal set; }
    public DateOnly? AnsweredOn { get; internal set; }
    public DateTime? HearingAt { get; internal set; }
    public string? HearingPlace { get; internal set; }
    [Sensitive] public string? HearingNotes { get; internal set; }

    public DisciplineOutcome? Outcome { get; internal set; }
    [Sensitive] public string? Reason { get; internal set; }
    public string? ProposedByUserId { get; internal set; }
    public Guid? RequestId { get; internal set; }
    public DateOnly? DecidedOn { get; internal set; }
    public DateOnly? CountsUntil { get; internal set; }
    public DateOnly? AppealBy { get; internal set; }
    [Sensitive] public string? Appeal { get; internal set; }
    [Sensitive] public string? AppealAnswer { get; internal set; }
    public string? AppealDecidedBy { get; internal set; }
    public bool ToldAnswerLate { get; internal set; }
    public byte[] RowVersion { get; private set; } = [];

    /// <summary>The employee knows of it.</summary>
    public bool IsKnown => NoticedOn is not null;
}
