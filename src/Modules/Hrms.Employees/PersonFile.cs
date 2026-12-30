using System.Text.Json.Serialization;
using Hrms.Contracts;
using Hrms.Platform;

namespace Hrms.Employees;

[JsonConverter(typeof(JsonStringEnumConverter<Relation>))]
public enum Relation { Spouse, Son, Daughter, Father, Mother, Brother, Sister, Other }

[JsonConverter(typeof(JsonStringEnumConverter<PaperKind>))]
public enum PaperKind { Passport, DrivingLicence, BirthCertificate, TaxNumber, WorkPermit, Visa, ProfessionalLicence, Other }

[JsonConverter(typeof(JsonStringEnumConverter<EducationLevel>))]
public enum EducationLevel { Primary, Secondary, HigherSecondary, Diploma, Bachelor, Master, Doctorate, Professional, Other }

[JsonConverter(typeof(JsonStringEnumConverter<LanguageLevel>))]
public enum LanguageLevel { Basic, Good, Fluent, Native }

/// <param name="NomineePercent">What part of the provident fund and the other dues goes to this person when the employee dies.</param>
public sealed record FamilyMember(
    Relation Relation, string Name, DateOnly? BornOn, Gender? Gender, string? NationalId, string? Phone, string? Occupation, bool IsDependant, decimal? NomineePercent);

/// <summary>A passport, a licence, a permit: a number that somebody issued, often with an end.</summary>
public sealed record IdentityPaper(PaperKind Kind, string Number, string? Country, string? IssuedBy, string? IssuedAt, DateOnly? IssuedOn, DateOnly? ExpiresOn);

public sealed record Education(EducationLevel Level, string Degree, string Institute, string? Subject, string? Result, int? Year, string? Country);

public sealed record EarlierJob(string Employer, string Position, DateOnly? From, DateOnly? Until, string? Place, string? WhyLeft);

public sealed record KnownLanguage(string Name, LanguageLevel Speaking, LanguageLevel Reading, LanguageLevel Writing);

/// <summary>The part of the personal details that is only read and written as a whole, so it needs no columns of its own.</summary>
public record PersonMore
{
    public string? Title { get; init; }
    public string? GivenName { get; init; }
    public string? FamilyName { get; init; }
    public string? KnownAs { get; init; }
    public string? BirthPlace { get; init; }
    public string? BirthCountry { get; init; }
    public string? SecondNationality { get; init; }
    public string? Religion { get; init; }
    public string? Disability { get; init; }
    public DateOnly? MarriedSince { get; init; }
    public string? PreferredLanguage { get; init; }
    public string? PrivateEmail { get; init; }
    public string? SecondPhone { get; init; }
    public string? PresentArea { get; init; }
    public string? PresentDistrict { get; init; }
    public string? PresentPostCode { get; init; }
    public string? PresentCountry { get; init; }
    public string? PermanentArea { get; init; }
    public string? PermanentDistrict { get; init; }
    public string? PermanentPostCode { get; init; }
    public string? PermanentCountry { get; init; }
    public List<FamilyMember>? Family { get; init; }
    public List<IdentityPaper>? Papers { get; init; }
    public List<Education>? Education { get; init; }
    public List<EarlierJob>? EarlierJobs { get; init; }
    public List<KnownLanguage>? Languages { get; init; }

    /// <summary>This part alone, also when it is called on something larger.</summary>
    public PersonMore Alone() => new(this);

    public PersonMore Cleaned()
    {
        var (family, papers, education, jobs, languages) = (Family ?? [], Papers ?? [], Education ?? [], EarlierJobs ?? [], Languages ?? []);
        if (family.Count > 20 || papers.Count > 20 || education.Count > 20 || jobs.Count > 30 || languages.Count > 20)
            throw new DomainException("person.many", "One of the lists is too long.");
        family = family.Select(f => f with { Name = Words.Text(f.Name), NationalId = Short(f.NationalId), Phone = Short(f.Phone), Occupation = Words.Optional(f.Occupation) }).ToList();
        var shares = family.Where(f => f.NomineePercent is not null and not 0).ToList();
        if (family.Any(f => f.NomineePercent is < 0 or > 100) || (shares.Count > 0 && shares.Sum(f => f.NomineePercent) != 100))
            throw new DomainException("person.nominees", "The shares of the nominees must make 100 percent together.");
        papers = papers.Select(p => p with { Number = Words.Text(p.Number, 50), Country = Words.Optional(p.Country), IssuedBy = Words.Optional(p.IssuedBy), IssuedAt = Words.Optional(p.IssuedAt) }).ToList();
        if (papers.Any(p => p.ExpiresOn < p.IssuedOn) || jobs.Any(j => j.Until < j.From))
            throw new DomainException("person.period", "Something ends before it begins. Check the dates.");
        education = education.Select(e => e with { Degree = Words.Text(e.Degree), Institute = Words.Text(e.Institute), Subject = Words.Optional(e.Subject), Result = Words.Optional(e.Result), Country = Words.Optional(e.Country) }).ToList();
        if (education.Any(e => e.Year is < 1940 or > 2100))
            throw new DomainException("person.year", "Check the year of the education.");
        return new PersonMore
        {
            Title = Short(Title), GivenName = Words.Optional(GivenName), FamilyName = Words.Optional(FamilyName), KnownAs = Words.Optional(KnownAs),
            BirthPlace = Words.Optional(BirthPlace), BirthCountry = Words.Optional(BirthCountry), SecondNationality = Words.Optional(SecondNationality),
            Religion = Words.Optional(Religion), Disability = Words.Optional(Disability, 500), MarriedSince = MarriedSince, PreferredLanguage = Words.Optional(PreferredLanguage),
            PrivateEmail = Words.Optional(PrivateEmail), SecondPhone = Short(SecondPhone),
            PresentArea = Words.Optional(PresentArea), PresentDistrict = Words.Optional(PresentDistrict), PresentPostCode = Short(PresentPostCode), PresentCountry = Words.Optional(PresentCountry),
            PermanentArea = Words.Optional(PermanentArea), PermanentDistrict = Words.Optional(PermanentDistrict), PermanentPostCode = Short(PermanentPostCode), PermanentCountry = Words.Optional(PermanentCountry),
            Family = family, Papers = papers, Education = education,
            EarlierJobs = jobs.Select(j => j with { Employer = Words.Text(j.Employer), Position = Words.Text(j.Position), Place = Words.Optional(j.Place), WhyLeft = Words.Optional(j.WhyLeft) }).ToList(),
            Languages = languages.Select(l => l with { Name = Words.Text(l.Name) }).ToList(),
        };

        static string? Short(string? value) => Words.Optional(value, 50);
    }
}

[JsonConverter(typeof(JsonStringEnumConverter<FieldUse>))]
public enum FieldUse { Optional, Required, Hidden }

/// <summary>Which personal details this customer asks for. One row for each customer; without it the starting values apply.</summary>
public sealed class PersonForm : TenantEntity
{
    /// <summary>What a company may hide or demand. The name is always needed, so it is not among them.</summary>
    public static readonly string[] Fields =
    [
        "title", "givenName", "familyName", "knownAs", "fullNameBn", "dateOfBirth", "birthPlace", "birthCountry", "gender", "maritalStatus", "marriedSince", "bloodGroup",
        "nationalId", "nationality", "secondNationality", "religion", "disability", "preferredLanguage", "fatherName", "motherName", "email", "privateEmail", "phone", "secondPhone",
        "presentAddress", "presentArea", "presentDistrict", "presentPostCode", "presentCountry", "permanentAddress", "permanentArea", "permanentDistrict", "permanentPostCode",
        "permanentCountry", "emergencyContacts", "family", "papers", "education", "earlierJobs", "languages",
    ];

    /// <summary>Asked for by law in some countries and forbidden in others: a company turns them on knowingly.</summary>
    public static readonly string[] HiddenAtFirst = ["religion", "disability"];

    private PersonForm() { }

    public PersonForm(Dictionary<string, FieldUse> uses) => Set(uses);

    public Dictionary<string, FieldUse> Uses { get; private set; } = [];

    public void Set(Dictionary<string, FieldUse> uses)
    {
        if (uses.Keys.Except(Fields).Any() || !uses.Values.All(Enum.IsDefined))
            throw new DomainException("person.form", "One of these fields is not known.");
        Uses = Complete(uses);
    }

    public static Dictionary<string, FieldUse> Complete(Dictionary<string, FieldUse>? uses) =>
        Fields.ToDictionary(f => f, f => uses?.TryGetValue(f, out var use) == true ? use : HiddenAtFirst.Contains(f) ? FieldUse.Hidden : FieldUse.Optional);
}

[JsonConverter(typeof(JsonStringEnumConverter<WorkerCategory>))]
public enum WorkerCategory { Management, Officer, Staff, Worker }

/// <summary>What the contract says beyond its kind and its dates.</summary>
/// <param name="CompanyNoticeDays">The notice that the company gives. The one that the employee gives is often shorter.</param>
/// <param name="FullTimePercent">100 for full time, 50 for half.</param>
public sealed record ContractTerms(
    string? Number = null, DateOnly? SignedOn = null, WorkerCategory? Category = null, WorkPlace? WorkPlace = null, decimal? WeeklyHours = null, int? FullTimePercent = null,
    int? CompanyNoticeDays = null, int? EmployeeNoticeDays = null, bool MayWorkElsewhere = false, bool HasNonCompete = false)
{
    public ContractTerms Checked()
    {
        if (WeeklyHours is <= 0 or > 84 || FullTimePercent is < 1 or > 100 || CompanyNoticeDays is < 0 or > 365 || EmployeeNoticeDays is < 0 or > 365)
            throw new DomainException("employee.terms", "Check the hours, the percentage and the days of notice.");
        return this with { Number = Words.Optional(Number, 50) };
    }
}

/// <summary>Where and how somebody is reached at work, and whom else they answer to.</summary>
/// <param name="SeniorityFrom">Counts earlier service too, so it may lie before the hire date.</param>
/// <param name="OtherManagerId">A second line, for example in a project. It gives no rights.</param>
public sealed record WorkDetails(
    string? WorkEmail = null, string? WorkPhone = null, string? Extension = null, string? Building = null, string? Floor = null, string? Desk = null,
    DateOnly? SeniorityFrom = null, Guid? OtherManagerId = null, Guid? HrPartnerId = null)
{
    public WorkDetails Checked() => this with
    {
        WorkEmail = Words.Optional(WorkEmail), WorkPhone = Words.Optional(WorkPhone, 50), Extension = Words.Optional(Extension, 50),
        Building = Words.Optional(Building), Floor = Words.Optional(Floor, 50), Desk = Words.Optional(Desk, 50),
    };
}
