using System.Text.Json.Serialization;
using Hrms.Platform;

namespace Hrms.Employees;

[JsonConverter(typeof(JsonStringEnumConverter<EmployeeEvent>))]
public enum EmployeeEvent { Hire, Rehire, Transfer, Promotion, ManagerChange, Confirmation, ProbationExtension, Separation }

[JsonConverter(typeof(JsonStringEnumConverter<Gender>))]
public enum Gender { Female, Male, Other }

[JsonConverter(typeof(JsonStringEnumConverter<MaritalStatus>))]
public enum MaritalStatus { Single, Married, Divorced, Widowed }

[JsonConverter(typeof(JsonStringEnumConverter<EmploymentType>))]
public enum EmploymentType { Permanent, FixedTerm, Temporary, Intern }

public enum EmployeeStatus { NotStarted, Probation, Employed, Leaving, Left }

public sealed record EmergencyContact(string Name, string? Relation, string Phone);

/// <summary>What HR keeps about the human being. Everything but the name may be missing.</summary>
public sealed record PersonalDetails(
    string FullName, string? FullNameBn, string? Email, string? Phone, DateOnly? DateOfBirth, Gender? Gender, MaritalStatus? MaritalStatus,
    string? BloodGroup, string? NationalId, string? Nationality, string? FatherName, string? MotherName,
    string? PresentAddress, string? PermanentAddress, List<EmergencyContact>? EmergencyContacts) : PersonMore;

/// <summary>One human being, once, however often they are hired.</summary>
public sealed class Person : TenantEntity
{
    private Person() { }

    public Person(string fullName, string? email, string? phone, string? fullNameBn = null) =>
        (FullName, Email, Phone, FullNameBn) = (fullName, email, phone, fullNameBn);

    public string FullName { get; private set; } = "";
    public string? FullNameBn { get; private set; }
    [Sensitive] public string? Email { get; private set; }
    [Sensitive] public string? Phone { get; private set; }
    [Sensitive] public DateOnly? DateOfBirth { get; private set; }
    [Sensitive] public Gender? Gender { get; private set; }
    [Sensitive] public MaritalStatus? MaritalStatus { get; private set; }
    [Sensitive] public string? BloodGroup { get; private set; }
    [Sensitive] public string? NationalId { get; private set; }
    [Sensitive] public string? Nationality { get; private set; }
    [Sensitive] public string? FatherName { get; private set; }
    [Sensitive] public string? MotherName { get; private set; }
    [Sensitive] public string? PresentAddress { get; private set; }
    [Sensitive] public string? PermanentAddress { get; private set; }
    [Sensitive] public List<EmergencyContact> EmergencyContacts { get; private set; } = [];
    [Sensitive] public PersonMore More { get; private set; } = new();

    /// <summary>When the first of the identity papers ends. Kept beside them, so that it can be searched for.</summary>
    public DateOnly? PaperEndsOn { get; private set; }

    public PersonalDetails Details => new(FullName, FullNameBn, Email, Phone, DateOfBirth, Gender, MaritalStatus, BloodGroup, NationalId, Nationality,
        FatherName, MotherName, PresentAddress, PermanentAddress, EmergencyContacts)
    {
        Title = More.Title, GivenName = More.GivenName, FamilyName = More.FamilyName, KnownAs = More.KnownAs, BirthPlace = More.BirthPlace,
        BirthCountry = More.BirthCountry, SecondNationality = More.SecondNationality, Religion = More.Religion, Disability = More.Disability,
        MarriedSince = More.MarriedSince, PreferredLanguage = More.PreferredLanguage, PrivateEmail = More.PrivateEmail, SecondPhone = More.SecondPhone,
        PresentArea = More.PresentArea, PresentDistrict = More.PresentDistrict, PresentPostCode = More.PresentPostCode, PresentCountry = More.PresentCountry,
        PermanentArea = More.PermanentArea, PermanentDistrict = More.PermanentDistrict, PermanentPostCode = More.PermanentPostCode,
        PermanentCountry = More.PermanentCountry, Family = More.Family ?? [], Papers = More.Papers ?? [], Education = More.Education ?? [], EarlierJobs = More.EarlierJobs ?? [],
        Languages = More.Languages ?? [],
    };

    public void Set(PersonalDetails d)
    {
        d = Clean(d);
        (FullName, FullNameBn, Email, Phone, DateOfBirth, Gender, MaritalStatus) = (d.FullName, d.FullNameBn, d.Email, d.Phone, d.DateOfBirth, d.Gender, d.MaritalStatus);
        (BloodGroup, NationalId, Nationality, FatherName, MotherName) = (d.BloodGroup, d.NationalId, d.Nationality, d.FatherName, d.MotherName);
        (PresentAddress, PermanentAddress, EmergencyContacts) = (d.PresentAddress, d.PermanentAddress, d.EmergencyContacts!);
        (More, PaperEndsOn) = (d.Alone(), d.Papers!.Min(p => p.ExpiresOn));
    }

    public static PersonalDetails Clean(PersonalDetails d)
    {
        var contacts = (d.EmergencyContacts ?? []).Select(c => new EmergencyContact(Text(c.Name, 200) ?? "", Text(c.Relation, 200), Text(c.Phone, 50) ?? "")).ToList();
        if (contacts.Count > 5 || contacts.Any(c => c.Name == "" || c.Phone == ""))
            throw new DomainException("person.contacts", "Give a name and a phone number for each emergency contact, up to five.");
        if (d.DateOfBirth is { } birth && (birth.Year < 1900 || birth > DateOnly.FromDateTime(DateTime.UtcNow).AddYears(-14)))
            throw new DomainException("person.birth", "Check the date of birth. Nobody under 14 may be employed.");
        var more = d.Cleaned();
        return new(Text(d.FullName, 200) ?? throw new DomainException("person.name", "The full name is required."),
            Text(d.FullNameBn, 200), Text(d.Email, 200), Text(d.Phone, 50), d.DateOfBirth, d.Gender, d.MaritalStatus, Text(d.BloodGroup, 10), Text(d.NationalId, 50),
            Text(d.Nationality, 100), Text(d.FatherName, 200), Text(d.MotherName, 200), Text(d.PresentAddress, 500), Text(d.PermanentAddress, 500), contacts)
        {
            Title = more.Title, GivenName = more.GivenName, FamilyName = more.FamilyName, KnownAs = more.KnownAs, BirthPlace = more.BirthPlace,
            BirthCountry = more.BirthCountry, SecondNationality = more.SecondNationality, Religion = more.Religion, Disability = more.Disability,
            MarriedSince = more.MarriedSince, PreferredLanguage = more.PreferredLanguage, PrivateEmail = more.PrivateEmail, SecondPhone = more.SecondPhone,
            PresentArea = more.PresentArea, PresentDistrict = more.PresentDistrict, PresentPostCode = more.PresentPostCode, PresentCountry = more.PresentCountry,
            PermanentArea = more.PermanentArea, PermanentDistrict = more.PermanentDistrict, PermanentPostCode = more.PermanentPostCode,
            PermanentCountry = more.PermanentCountry, Family = more.Family, Papers = more.Papers, Education = more.Education, EarlierJobs = more.EarlierJobs,
            Languages = more.Languages,
        };

        static string? Text(string? value, int max) => value?.Trim() is not { Length: > 0 } text ? null
            : text.Length <= max ? text : throw new DomainException("person.length", $"A text is too long: at most {max} characters.");
    }
}

/// <summary>Why a change was made. Each customer keeps their own list.</summary>
public sealed class EventReason(EmployeeEvent @event, string code, string name, string? nameBn) : TenantEntity
{
    public EmployeeEvent Event { get; private set; } = @event;
    public string Code { get; private set; } = code;
    public string Name { get; private set; } = name;
    public string? NameBn { get; private set; } = nameBn;

    public void Rename(string name, string? nameBn) => (Name, NameBn) = (name, nameBn);
}

/// <summary>What a person does from one date until another. Never edited: a change adds the next one.</summary>
public sealed class Assignment : TenantEntity
{
    public Guid EmploymentId { get; internal set; }
    public Guid PositionId { get; internal set; }
    public Guid? ManagerId { get; internal set; }
    public DateOnly EffectiveFrom { get; internal set; }

    /// <summary>The last day it applies, or null while it is open.</summary>
    public DateOnly? EffectiveTo { get; internal set; }
    public EmployeeEvent Event { get; internal set; }
    public string ReasonCode { get; internal set; } = "";

    /// <summary>The approved request that made this record. Null for a hire or an import.</summary>
    public Guid? RequestId { get; internal set; }

    public bool AppliesOn(DateOnly date) => EffectiveFrom <= date && (EffectiveTo is null || EffectiveTo >= date);
}

/// <summary>Something that happened to the employment itself and not to the job: confirmed, probation extended, left.</summary>
public sealed class LifecycleEvent : TenantEntity
{
    public Guid EmploymentId { get; internal set; }
    public EmployeeEvent Event { get; internal set; }
    public DateOnly Date { get; internal set; }

    /// <summary>The new end of a probation.</summary>
    public DateOnly? Until { get; internal set; }
    public string ReasonCode { get; internal set; } = "";
    public Guid RequestId { get; internal set; }

    /// <summary>When the letter came or was given. The notice is counted from here.</summary>
    public DateOnly? NoticeOn { get; internal set; }
}

/// <summary>What was agreed, and for how long. A renewal adds the next one.</summary>
public sealed class EmploymentContract : TenantEntity
{
    public Guid EmploymentId { get; internal set; }
    public EmploymentType Type { get; internal set; }
    public DateOnly From { get; internal set; }

    /// <summary>The last day, or null for a contract without an end.</summary>
    public DateOnly? Until { get; internal set; }
    public string? Note { get; internal set; }
    public ContractTerms Terms { get; internal set; } = new();
}

/// <summary>The working relationship of one person with the company.</summary>
public sealed class Employment : TenantEntity
{
    private readonly List<Assignment> _assignments = [];
    private readonly List<LifecycleEvent> _events = [];
    private readonly List<EmploymentContract> _contracts = [];

    private Employment() { }

    /// <param name="jobFrom">When the present job is known to have begun: later than the hire only for people brought in from an older system.</param>
    public Employment(Person person, string employeeNo, DateOnly hireDate, Guid positionId, Guid? managerId, string reasonCode,
        EmploymentType type = EmploymentType.Permanent, DateOnly? contractUntil = null, DateOnly? probationUntil = null,
        EmployeeEvent @event = EmployeeEvent.Hire, DateOnly? jobFrom = null, ContractTerms? terms = null)
    {
        if (probationUntil < hireDate)
            throw new DomainException("employee.probation", "The probation cannot end before it begins.");
        (Person, PersonId, EmployeeNo, HireDate, ProbationUntil) = (person, person.Id, employeeNo, hireDate, probationUntil);
        _assignments.Add(new Assignment
        {
            EmploymentId = Id, PositionId = positionId, ManagerId = managerId,
            EffectiveFrom = jobFrom ?? hireDate, Event = @event, ReasonCode = reasonCode,
        });
        AddContract(type, hireDate, contractUntil, null, terms);
    }

    public Guid PersonId { get; private set; }
    public Person Person { get; private set; } = null!;
    public string EmployeeNo { get; private set; } = "";
    public DateOnly HireDate { get; private set; }

    /// <summary>Null when there is no probation.</summary>
    public DateOnly? ProbationUntil { get; private set; }
    public DateOnly? ConfirmedOn { get; private set; }

    /// <summary>The last working day, once a separation is approved.</summary>
    public DateOnly? LastDay { get; private set; }

    public DateOnly? RetiresOn { get; private set; }
    public WorkDetails Work { get; private set; } = new();

    /// <summary>What HR would answer if this person asked to come back. Null while nobody has said it.</summary>
    [Sensitive] public bool? MayReturn { get; private set; }
    [Sensitive] public string? MayReturnNote { get; private set; }

    /// <summary>Counts changes, so that two changes at the same moment collide instead of both being saved.</summary>
    public int ChangeCount { get; private set; }
    public byte[] RowVersion { get; private set; } = [];
    public IReadOnlyList<Assignment> Assignments => _assignments;
    public IReadOnlyList<LifecycleEvent> Events => _events;
    public IReadOnlyList<EmploymentContract> Contracts => _contracts;

    public void SetWork(WorkDetails work, DateOnly? retiresOn, bool? mayReturn, string? mayReturnNote)
    {
        if (work.OtherManagerId == Id || work.HrPartnerId == Id)
            throw new DomainException("employee.manager_self", "An employee cannot be their own manager.");
        if (work.SeniorityFrom > HireDate)
            throw new DomainException("employee.seniority", "The seniority begins on the hire date or before it.");
        if (retiresOn <= HireDate)
            throw new DomainException("employee.retirement", "Nobody retires before they begin.");
        (Work, RetiresOn, MayReturn, MayReturnNote) = (work.Checked(), retiresOn, mayReturn, Words.Optional(mayReturnNote, 500));
    }

    public Assignment? On(DateOnly date) => _assignments.SingleOrDefault(a => a.AppliesOn(date));

    public Assignment Latest => _assignments.MaxBy(a => a.EffectiveFrom)!;

    public EmployeeStatus StatusOn(DateOnly today) =>
        LastDay is { } last ? last < today ? EmployeeStatus.Left : EmployeeStatus.Leaving
        : HireDate > today ? EmployeeStatus.NotStarted
        : ProbationUntil is not null && (ConfirmedOn is null || ConfirmedOn > today) ? EmployeeStatus.Probation : EmployeeStatus.Employed;

    /// <summary>Checks a change without making it, so that a bad request fails before anybody has to approve it.</summary>
    public void EnsureCanChange(EmployeeEvent @event, Guid positionId, Guid? managerId, DateOnly effectiveFrom)
    {
        if (@event is not (EmployeeEvent.Transfer or EmployeeEvent.Promotion or EmployeeEvent.ManagerChange))
            throw new DomainException("employee.event", "This is not a change of job.");
        EnsureStays();
        if (effectiveFrom <= Latest.EffectiveFrom)
            throw new DomainException("employee.date",
                $"The change must start after the latest one, which starts on {Latest.EffectiveFrom:yyyy-MM-dd}.");
        if (managerId == Id)
            throw new DomainException("employee.manager_self", "An employee cannot be their own manager.");
        if (@event == EmployeeEvent.ManagerChange)
        {
            if (positionId != Latest.PositionId || managerId == Latest.ManagerId)
                throw new DomainException("employee.same_manager", "Choose a manager other than the present one, and keep the position.");
        }
        else if (positionId == Latest.PositionId)
            throw new DomainException("employee.same_position", "Choose a position other than the present one.");
    }

    public void Change(EmployeeEvent @event, Guid positionId, Guid? managerId, DateOnly effectiveFrom, string reasonCode, Guid requestId)
    {
        EnsureCanChange(@event, positionId, managerId, effectiveFrom);
        Latest.EffectiveTo = effectiveFrom.AddDays(-1);
        _assignments.Add(new Assignment
        {
            EmploymentId = Id, PositionId = positionId, ManagerId = managerId,
            EffectiveFrom = effectiveFrom, Event = @event, ReasonCode = reasonCode, RequestId = requestId,
        });
        ChangeCount++;
    }

    /// <param name="date">The day of confirmation, the day an extension is decided, or the last working day.</param>
    public void EnsureCanHappen(EmployeeEvent @event, DateOnly date, DateOnly? until)
    {
        EnsureStays();
        if (date < HireDate)
            throw new DomainException("employee.before_hire", "The date lies before the hire date.");
        switch (@event)
        {
            case EmployeeEvent.Confirmation or EmployeeEvent.ProbationExtension when ProbationUntil is null || ConfirmedOn is not null:
                throw new DomainException("employee.no_probation", "This employee is not on probation.");
            case EmployeeEvent.ProbationExtension when until is null || until <= ProbationUntil:
                throw new DomainException("employee.extension", "The new end must be later than the present one.");
            case EmployeeEvent.Separation when date < Latest.EffectiveFrom:
                throw new DomainException("employee.separation_date", $"A later change is already approved, from {Latest.EffectiveFrom:yyyy-MM-dd}.");
            case EmployeeEvent.Confirmation or EmployeeEvent.ProbationExtension or EmployeeEvent.Separation:
                break;
            default:
                throw new DomainException("employee.event", "This event cannot be asked for here.");
        }
    }

    public void Happen(EmployeeEvent @event, DateOnly date, DateOnly? until, string reasonCode, Guid requestId, DateOnly? noticeOn = null)
    {
        EnsureCanHappen(@event, date, until);
        _events.Add(new LifecycleEvent
        {
            EmploymentId = Id, Event = @event, Date = date, Until = @event == EmployeeEvent.ProbationExtension ? until : null, ReasonCode = reasonCode, RequestId = requestId, NoticeOn = noticeOn,
        });
        if (@event == EmployeeEvent.Confirmation)
            ConfirmedOn = date;
        else if (@event == EmployeeEvent.ProbationExtension)
            ProbationUntil = until;
        else
            Latest.EffectiveTo = LastDay = date;
        ChangeCount++;
    }

    /// <summary>The manager leaves: from that day on this person reports to somebody else.</summary>
    public void FollowManager(Guid leaving, Guid? next, DateOnly from, Guid requestId)
    {
        foreach (var job in _assignments.Where(a => a.ManagerId == leaving && (a.EffectiveTo is null || a.EffectiveTo >= from)).ToList())
        {
            if (job.EffectiveFrom >= from) // not begun yet, so nothing of the past changes
            {
                job.ManagerId = next;
                continue;
            }
            _assignments.Add(new Assignment
            {
                EmploymentId = Id, PositionId = job.PositionId, ManagerId = next, EffectiveFrom = from, EffectiveTo = job.EffectiveTo,
                Event = EmployeeEvent.ManagerChange, ReasonCode = "MANAGER_LEFT", RequestId = requestId,
            });
            job.EffectiveTo = from.AddDays(-1);
        }
        ChangeCount++;
    }

    public void AddContract(EmploymentType type, DateOnly from, DateOnly? until, string? note, ContractTerms? terms = null)
    {
        if (until < from || (type == EmploymentType.FixedTerm && until is null))
            throw new DomainException("employee.contract", "A fixed-term contract needs an end, and no contract ends before it begins.");
        if (note?.Length > 200)
            throw new DomainException("person.length", "A text is too long: at most 200 characters.");
        if (_contracts.Count > 0 && from <= _contracts.Max(c => c.From))
            throw new DomainException("employee.contract_date", "The new contract must begin after the present one.");
        _contracts.Add(new EmploymentContract { EmploymentId = Id, Type = type, From = from, Until = until, Note = note, Terms = (terms ?? new()).Checked() });
    }

    private void EnsureStays()
    {
        if (LastDay is not null)
            throw new DomainException("employee.leaving", "This employee is leaving or has left.");
    }
}

public enum DocumentKind { Contract, Identity, Certificate, Medical, Letter, Other }

public sealed class EmployeeDocument(
    Guid employmentId, DocumentKind kind, string title, string fileName, string contentType, DateOnly? expiresOn, bool isShared, string addedByName, DateTimeOffset addedAt)
    : TenantEntity
{
    public const int MaxBytes = 10 * 1024 * 1024;

    public Guid EmploymentId { get; private set; } = employmentId;
    public DocumentKind Kind { get; private set; } = kind;
    public string Title { get; private set; } = title;
    public string FileName { get; private set; } = fileName;
    public string ContentType { get; private set; } = contentType;
    public DateOnly? ExpiresOn { get; private set; } = expiresOn;

    /// <summary>Whether the employee sees it too. HR always does; a manager never.</summary>
    public bool IsShared { get; private set; } = isShared;
    public string AddedByName { get; private set; } = addedByName;
    public DateTimeOffset AddedAt { get; private set; } = addedAt;

    /// <summary>The people concerned were told that it ends.</summary>
    public bool ToldEnding { get; internal set; }
}

/// <summary>Kept apart, so that a list of documents never loads the files.</summary>
public sealed class EmployeeDocumentFile(Guid documentId, byte[] content) : TenantEntity
{
    public Guid DocumentId { get; private set; } = documentId;
    [Sensitive] public byte[] Content { get; private set; } = content;
}
