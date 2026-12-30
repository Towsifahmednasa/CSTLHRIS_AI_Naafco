namespace Hrms.Contracts;

// What helpdesk, assets, documents and compliance ask of the other modules.

/// <summary>Provided by Time.</summary>
public interface IWorkDays
{
    /// <summary>The days off that everybody has: which days of the week, and the public holidays from this day on.</summary>
    Task<DaysOff> DaysOffAsync(DateOnly from, CancellationToken ct);
}

public sealed record DaysOff(IReadOnlySet<DayOfWeek> Weekly, IReadOnlySet<DateOnly> Holidays)
{
    public bool Includes(DateOnly day) => Weekly.Contains(day.DayOfWeek) || Holidays.Contains(day);
}

/// <param name="Link">The page with the policy.</param>
public sealed record PolicyPassage(string Title, int Version, int Page, string Text, string Link);

public sealed record SearchText(Guid Id, string Title, string Text);

/// <summary>Provided by Knowledge.</summary>
public interface IKnowledge
{
    /// <summary>Passages of the policies in force that the caller may read.</summary>
    Task<IReadOnlyList<PolicyPassage>> PoliciesAsync(string query, int take, CancellationToken ct);

    /// <summary>Those texts that share words with the query, the best first.</summary>
    IReadOnlyList<Guid> Rank(IReadOnlyList<SearchText> texts, string query, int take);
}

/// <param name="Kind">The screen has a sentence for each kind.</param>
/// <param name="Name">What it is about, such as the name of a device.</param>
/// <param name="Link">Where it is settled.</param>
public sealed record OpenPoint(string Kind, string Name, string Link);

/// <summary>Provided by each module in which an employee may still owe something when they leave.</summary>
public interface IClearance
{
    /// <summary>What is still open. The caller has checked that the user may know.</summary>
    Task<IReadOnlyList<OpenPoint>> OpenAsync(Guid employmentId, CancellationToken ct);
}

/// <summary>Somebody whose last working day is known, and what counts for their final settlement.</summary>
/// <param name="NoticeOn">When the letter came or was given.</param>
/// <param name="CompanyNoticeDays">From the last contract, where it says something. Null: the general rule holds.</param>
public sealed record Leaver(Guid Id, string EmployeeNo, string FullName, string Position, string Department, DateOnly HireDate, DateOnly LastDay, string? ReasonCode, DateOnly? NoticeOn, int? CompanyNoticeDays, int? EmployeeNoticeDays);

/// <summary>Provided by Employees. The caller has checked that the user may know.</summary>
public interface ILeavers
{
    /// <summary>Everybody whose last day is this one or later, the latest first; or only the one with this id.</summary>
    Task<IReadOnlyList<Leaver>> SinceAsync(DateOnly from, Guid? only, CancellationToken ct);
}

/// <param name="Relation">Spouse, Son and so on, as it is on record.</param>
public sealed record Relative(string Name, string Relation, DateOnly? BornOn);

/// <summary>Provided by Employees. The caller has checked that the user may know.</summary>
public interface IFamily
{
    Task<IReadOnlyList<Relative>> OfAsync(Guid employmentId, CancellationToken ct);
}

/// <param name="IsPaidOut">Whether the rules of this leave let unused days be paid out.</param>
public sealed record UnusedLeave(Guid LeaveTypeId, string Name, string? NameBn, decimal Days, bool IsPaidOut);

/// <summary>Provided by Time. The caller has checked that the user may know.</summary>
public interface IUnusedLeave
{
    /// <summary>The paid leave with a limit that is left in the year of this day.</summary>
    Task<IReadOnlyList<UnusedLeave>> LeftAsync(Guid employmentId, DateOnly on, CancellationToken ct);
}

/// <summary>Something with a day by which it should be done.</summary>
/// <param name="Kind">What it is. The screen has a word for each kind.</param>
/// <param name="Title">What it is about, in the language of the caller. For an approval, the type of the request.</param>
/// <param name="Who">The employee it concerns.</param>
/// <param name="Owner">Who has to act, where that is not the caller. A role is written with its name.</param>
/// <param name="Count">How many there are, where one line stands for several.</param>
public sealed record Matter(string Kind, string Title, string? Who, string? Owner, DateOnly Due, string Link, int Count = 1);

/// <summary>Provided by each module in which something can become late.</summary>
public interface IOpenMatters
{
    /// <summary>What is late or due until that day, as far as it is the business of the caller. Each module checks that by itself.</summary>
    Task<IReadOnlyList<Matter>> MattersAsync(DateOnly until, CancellationToken ct);
}

/// <summary>Something that the search box found.</summary>
/// <param name="Kind">What it is. The screen has a word for each kind.</param>
/// <param name="Title">For a request, the type of it.</param>
public sealed record Found(string Kind, string Title, string? Note, string Link, DateOnly? On = null);

/// <summary>Provided by each module with something to look for.</summary>
public interface ISearch
{
    /// <summary>The best few, as far as the caller may open them. Each module checks that by itself.</summary>
    Task<IReadOnlyList<Found>> FindAsync(string text, int most, CancellationToken ct);
}

/// <summary>Provided by Accounts.</summary>
public interface IPasswordCheck
{
    /// <summary>Whether the caller typed their own password. Wrong ones count as at the sign-in. Not to be called inside a transaction.</summary>
    Task RequireAsync(string? password, CancellationToken ct);
}

/// <summary>Provided by Payroll.</summary>
public interface ISalaryFacts
{
    /// <summary>The gross monthly salary in force today, written with its currency, or null. The caller has checked that the user may know.</summary>
    Task<string?> GrossAsync(Guid employmentId, CancellationToken ct);
}

/// <summary>Provided by Records.</summary>
public interface ILegalHolds
{
    /// <summary>The employees about whom nothing may be deleted, because of a dispute.</summary>
    Task<IReadOnlySet<Guid>> HeldAsync(CancellationToken ct);
}

/// <summary>Provided by Records: who opened which paper.</summary>
public interface IAccessLog
{
    Task NoteAsync(string kind, Guid id, string name, Guid? employmentId, CancellationToken ct);
}

/// <summary>Provided by each module that keeps something which must not be kept for ever.</summary>
public interface IRetention
{
    /// <summary>What it keeps. The screen has a text for each kind.</summary>
    IReadOnlyList<string> Kinds { get; }

    /// <summary>How many records ended before that day, except those about these employees.</summary>
    Task<int> CountAsync(string kind, DateOnly before, IReadOnlySet<Guid> held, CancellationToken ct);

    /// <summary>Deletes them for good, inside the caller's transaction.</summary>
    Task<int> DeleteAsync(string kind, DateOnly before, IReadOnlySet<Guid> held, CancellationToken ct);
}

/// <param name="Needed">Who must confirm it: everybody employed today for whom it is meant.</param>
public sealed record PolicyReading(Guid PolicyId, string Title, int Version, DateOnly Since, int Needed, int Confirmed, IReadOnlyList<Guid> Missing);

/// <summary>Provided by Knowledge.</summary>
public interface IPolicyConfirmations
{
    /// <summary>The policies in force that people must confirm, and who has not yet.</summary>
    Task<IReadOnlyList<PolicyReading>> StateAsync(CancellationToken ct);
}

public sealed record EndingPaper(Guid EmploymentId, string Name, string Kind, string Title, DateOnly EndsOn);

/// <summary>Provided by Employees.</summary>
public interface IEmployeePapers
{
    /// <summary>Papers of people employed today that end by that day, the first first. The caller has checked that the user may know.</summary>
    Task<IReadOnlyList<EndingPaper>> EndingAsync(DateOnly until, CancellationToken ct);
}

/// <summary>What stands at the head of a letter. Empty lines are left out.</summary>
public sealed record CompanyInfo(string Name, string? NameBn, string? Address, string? AddressBn, string? Phone, string? Email, string? Website, string? RegistrationNo, string? TaxNo);

/// <summary>Provided by Administration.</summary>
public interface ICompany
{
    Task<CompanyInfo> InfoAsync(CancellationToken ct);

    /// <summary>The areas that the company has switched off, by <see cref="Hrms.Platform.ProgramArea.Key"/>.</summary>
    Task<IReadOnlySet<string>> OffAsync(CancellationToken ct);

    /// <summary>The logo, also for somebody who has not signed in yet.</summary>
    Task<(string ContentType, byte[] Content)?> LogoAsync(CancellationToken ct);
}

/// <summary>Provided by Administration. Tells other programs of the company, by webhook, that something happened. The caller saves.</summary>
public interface IEvents
{
    /// <param name="kind">One of <see cref="EventKinds"/>.</param>
    /// <param name="facts">Only ids, kinds and days. Names and amounts stay here: whoever may know them asks the API.</param>
    Task RaiseAsync(string kind, Guid id, object facts, CancellationToken ct);
}

public static class EventKinds
{
    public const string Hired = "employee.hired", Changed = "employee.changed", Leaving = "employee.leaving", Decided = "request.decided", Paid = "payroll.paid", Applied = "application.received";
    public static readonly string[] All = [Hired, Changed, Leaving, Decided, Paid, Applied];
}

public sealed record RatingStep(int Value, string Name);

/// <param name="Scale">The steps, the lowest first, in the language of the caller.</param>
/// <param name="Of">The rating that counts, by employee.</param>
public sealed record Ratings(string Cycle, IReadOnlyList<RatingStep> Scale, IReadOnlyDictionary<Guid, int> Of);

/// <summary>Provided by Performance.</summary>
public interface IRatings
{
    /// <summary>Those of the last cycle that is closed, or null. The caller checks whose rating the user may know.</summary>
    Task<Ratings?> LatestAsync(CancellationToken ct);
}

/// <summary>One thing that a new company has to settle before it works with the program.</summary>
/// <param name="Order">The order in which it makes sense to do them.</param>
/// <param name="Key">The screen has a name and a sentence for each.</param>
/// <param name="IsDone">What the data shows. Null: only a person can say that it was looked at.</param>
/// <param name="Link">Where it is settled.</param>
/// <param name="Count">How many there are already, or how many are still missing.</param>
public sealed record SetupStep(int Order, string Key, bool? IsDone, string Link, int? Count = null);

/// <summary>Provided by each module that a new company must set up. The caller has checked that the user may know.</summary>
public interface ISetupSteps
{
    Task<IReadOnlyList<SetupStep>> StepsAsync(CancellationToken ct);
}

/// <summary>Something in the records that is missing, or that cannot be right.</summary>
/// <param name="Kind">The screen has a sentence for each kind.</param>
/// <param name="Name">The person, unit or account.</param>
/// <param name="Link">Where it is put right.</param>
/// <param name="Other">Who or what it clashes with.</param>
public sealed record Flaw(string Kind, string Name, string Link, string? Other = null);

/// <summary>Provided by each module that can check its own records. HR and payroll ask; each module leaves out what the caller may not see.</summary>
public interface IDataCheck
{
    Task<IReadOnlyList<Flaw>> FlawsAsync(CancellationToken ct);
}
