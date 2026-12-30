using Microsoft.Extensions.Options;

namespace Hrms.Platform;

public sealed class TenantOptions
{
    public string Name { get; set; } = "";
    public string ConnectionString { get; set; } = "";
    public string TimeZone { get; set; } = "Asia/Dhaka";

    /// <summary>Where people open the program, such as https://hr.example.com. It stands in emails and in the list for job sites.</summary>
    public string? Address { get; set; }
    public EmailOptions? Email { get; set; }
    public MailboxOptions? Mailbox { get; set; }

    /// <summary>A page of the program, or nothing while the address is not known.</summary>
    public string? Link(string page) => Words.IsWebAddress(Address) ? Address!.TrimEnd('/') + page : null;
}

/// <summary>The mail server that sends for this customer. It holds a password, so it belongs to the configuration like the database.</summary>
public sealed class EmailOptions
{
    public string Host { get; set; } = "";
    /// <summary>465 encrypts from the start. Every other port must offer STARTTLS.</summary>
    public int Port { get; set; } = 587;
    public string? UserName { get; set; }
    public string? Password { get; set; }
    public string From { get; set; } = "";
    public string? FromName { get; set; }
    /// <summary>Only for a mail server on the same machine.</summary>
    public bool Unencrypted { get; set; }
}

/// <summary>The mailbox to which employees of this customer write to HR, read by IMAP.</summary>
public sealed class MailboxOptions
{
    public string Host { get; set; } = "";
    /// <summary>993 encrypts from the start. Every other port must offer STARTTLS.</summary>
    public int Port { get; set; } = 993;
    public string UserName { get; set; } = "";
    public string? Password { get; set; }
    /// <summary>Only for a mail server on the same machine.</summary>
    public bool Unencrypted { get; set; }
}

/// <summary>
/// The customers of this installation, from the "Tenants" section of the configuration.
/// One connection string per customer gives each its own database. Two customers may also share
/// one database: every row carries a TenantId and is filtered by it either way.
/// </summary>
public sealed class TenantCatalog(IOptionsMonitor<Dictionary<string, TenantOptions>> options)
{
    public IReadOnlyDictionary<string, TenantOptions> All => options.CurrentValue;

    public TenantOptions Get(string tenantId) =>
        options.CurrentValue.TryGetValue(tenantId, out var tenant)
            ? tenant
            : throw new ForbiddenException("This account does not belong to a known customer.");
}

/// <summary>Who is calling. Built only from the verified token, never from the request body, a header or the AI.</summary>
public interface ICurrentUser
{
    string TenantId { get; }
    string UserId { get; }

    /// <summary>What other people see. Never used to decide what somebody may do.</summary>
    string DisplayName { get; }
    Guid? EmploymentId { get; }

    /// <summary>Which of the two names of a record the caller reads: "en" or "bn".</summary>
    string Language { get; }
    bool IsInRole(string role);

    /// <summary>
    /// The positions for which the caller has one of these roles only through an own role that is limited to a part of the company.
    /// Such a right does not count in <see cref="IsInRole"/>, so what does not ask for it stays closed.
    /// </summary>
    IReadOnlyCollection<Guid> PositionsAs(params string[] roles) => [];
}

/// <summary>A caller for command-line work and tests.</summary>
public sealed class SystemUser(string tenantId) : ICurrentUser
{
    public string TenantId { get; } = tenantId;
    public string UserId => "system";
    public string DisplayName => "System";
    public Guid? EmploymentId => null;
    public string Language => "en";
    public bool IsInRole(string role) => true;
}

/// <summary>
/// Work that is due by the clock and not by a click. Every module may bring some. It runs for each customer every few minutes,
/// as the system, so it must be harmless to run twice.
/// </summary>
public interface IBackgroundWork
{
    Task RunAsync(CancellationToken ct);
}

/// <summary>The same, twice a minute: for what somebody waits for, such as an email.</summary>
public interface IPromptWork
{
    Task RunAsync(CancellationToken ct);
}

public static class Roles
{
    public const string HrAdmin = "HrAdmin";
    public const string HrHead = "HrHead";
    public const string Management = "Management";

    /// <summary>Gives accounts and roles to people. It has no access to employee data by itself.</summary>
    public const string Administrator = "Administrator";

    /// <summary>Keeps salaries, runs payroll and pays loans and expenses. HR without this role sees no salary.</summary>
    public const string Payroll = "Payroll";

    /// <summary>Makes trainings and exams, gives them to people and marks answers. It sees nothing else about people than HR gave out in the directory.</summary>
    public const string Training = "TrainingManager";

    /// <summary>Looks into grievances. Nobody else in HR reads them, except the head of HR.</summary>
    public const string Cases = "CaseHandler";

    /// <summary>Answers the questions of employees, except the confidential ones.</summary>
    public const string Helpdesk = "HelpdeskAgent";

    /// <summary>Keeps the company's things: what there is, who has it and in what state.</summary>
    public const string Assets = "AssetManager";

    /// <summary>Keeps the calendar of what the law asks for, with its proof, and looks into incidents.</summary>
    public const string Compliance = "ComplianceOfficer";

    /// <summary>Reads who changed what, with the values, and changes nothing. What is confidential stays closed to it.</summary>
    public const string Auditor = "Auditor";

    public static readonly IReadOnlyList<string> All = [HrAdmin, HrHead, Payroll, Training, Cases, Helpdesk, Assets, Compliance, Management, Administrator, Auditor];

    public static bool IsHr(this ICurrentUser user) => user.IsInRole(HrAdmin) || user.IsInRole(HrHead);

    /// <summary>May make trainings and exams and see how everybody gets on with them.</summary>
    public static bool IsTrainer(this ICurrentUser user) => user.IsInRole(Training) || user.IsHr();

    /// <summary>May see what everybody is paid.</summary>
    public static bool SeesSalaries(this ICurrentUser user) => user.IsInRole(Payroll) || user.IsInRole(HrHead);

    public static void RequireRole(this ICurrentUser user, params string[] roles)
    {
        if (!roles.Any(user.IsInRole))
            throw new ForbiddenException("You do not have permission for this action.");
    }
}

/// <summary>Today's date where the customer is, which is not always the server's date.</summary>
public sealed class BusinessCalendar(TimeProvider clock, TenantCatalog tenants, ICurrentUser user)
{
    public DateTimeOffset Now => clock.GetUtcNow();

    public DateOnly Today => DateOnly.FromDateTime(LocalNow);
    public DateTime LocalNow => Local(Now);

    /// <summary>The clock on the wall at the customer.</summary>
    public DateTime Local(DateTimeOffset moment) => TimeZoneInfo.ConvertTime(moment, Zone).DateTime;

    public DateTimeOffset Moment(DateTime local) => new(DateTime.SpecifyKind(local, DateTimeKind.Unspecified), Zone.GetUtcOffset(local));

    private TimeZoneInfo Zone => TimeZoneInfo.FindSystemTimeZoneById(tenants.Get(user.TenantId).TimeZone);
}
