using System.Text.Json.Serialization;
namespace Hrms.Contracts;

// What modules may ask of each other. A module project references this project, never another module.

/// <param name="Title">In the language of the caller.</param>
/// <param name="MainTitle">The same for everybody, for what other people will read.</param>
public sealed record PositionInfo(
    Guid Id, string Code, string Title, string Department, string Grade, int GradeRank, int ApprovedHeadcount, bool IsActive, Guid DepartmentId, string MainTitle, Guid GradeId);

/// <param name="LocationId">Its own place, or that of the nearest unit above it that has one.</param>
public sealed record UnitChoice(Guid Id, string Name, Guid? ParentId, Guid? LocationId);
public sealed record Choice(Guid Id, string Name);

/// <summary>What a rule can be about, in the language of the caller.</summary>
public sealed record OrgChoices(IReadOnlyList<UnitChoice> Units, IReadOnlyList<Choice> Positions, IReadOnlyList<Choice> Grades, IReadOnlyList<Choice> Locations);

/// <summary>Provided by Organization.</summary>
public interface IPositionDirectory
{
    Task<OrgChoices> ChoicesAsync(CancellationToken ct);

    Task<IReadOnlyDictionary<Guid, PositionInfo>> GetAsync(IReadOnlyCollection<Guid> ids, CancellationToken ct);

    /// <summary>
    /// Reads the position and holds it until the transaction ends, so that two people
    /// cannot take the last approved seat at the same moment.
    /// </summary>
    Task<PositionInfo?> LockAsync(Guid id, CancellationToken ct);

    Task<IReadOnlyList<Guid>> FindAsync(Guid? departmentId, Guid? gradeId, CancellationToken ct);

    /// <summary>The positions of these units and of every unit below them.</summary>
    Task<IReadOnlyList<Guid>> UnderAsync(IReadOnlyCollection<Guid> unitIds, CancellationToken ct);

    /// <summary>The positions that lead this unit and the ones above it, the nearest first.</summary>
    Task<IReadOnlyList<Guid>> HeadsAsync(Guid departmentId, CancellationToken ct);
}

/// <summary>An employee and the job they hold on one day.</summary>
public sealed record EmployeeInfo(
    Guid Id, string EmployeeNo, string FullName, DateOnly HireDate, string Position, string Department, string Grade, Guid? ManagerId, Guid DepartmentId, DateOnly? LastDay,
    Guid GradeId, int GradeRank, Guid PositionId);

/// <summary>For whom the caller acts as HR: for everybody, or for the people of the part of the company that an own role is limited to.</summary>
public sealed record HrScope(bool IsAll, IReadOnlySet<Guid> People)
{
    public bool Has(Guid employmentId) => IsAll || People.Contains(employmentId);
}

/// <summary>Provided by Employees.</summary>
public interface IEmployeeDirectory
{
    /// <param name="toEnter">Only as the HR administrator, who enters and changes things.</param>
    Task<HrScope> HrScopeAsync(CancellationToken ct, bool toEnter = false);

    /// <summary>The people this user may see who are employed on that day: everybody for HR, otherwise the user and their team.</summary>
    Task<(int Total, IReadOnlyList<EmployeeInfo> Items)> VisibleAsync(DateOnly on, string? search, int skip, int take, CancellationToken ct);

    /// <summary>The same for a stretch of time: also those who joined or left in it, with the last job they held in it.</summary>
    Task<(int Total, IReadOnlyList<EmployeeInfo> Items)> VisibleBetweenAsync(DateOnly from, DateOnly to, string? search, int skip, int take, CancellationToken ct);

    /// <summary>Everybody employed today, whatever the caller may see. The module that asks must check what it shows.</summary>
    Task<IReadOnlyList<EmployeeInfo>> EveryoneAsync(CancellationToken ct);

    /// <summary>One of them, or an answer that the employee was not found.</summary>
    Task<EmployeeInfo> GetVisibleAsync(Guid employmentId, DateOnly on, CancellationToken ct);

    /// <summary>The same with the last job they held until today, also when they have left.</summary>
    Task<EmployeeInfo> GetLastKnownAsync(Guid employmentId, CancellationToken ct);

    Task<IReadOnlyDictionary<string, Guid>> IdsByNumberAsync(IReadOnlyCollection<string> employeeNumbers, CancellationToken ct);

    Task<IReadOnlyDictionary<Guid, string>> NamesAsync(IReadOnlyCollection<Guid> employmentIds, CancellationToken ct);

    /// <summary>Only for sending: the addresses of these people, without those who have none.</summary>
    Task<IReadOnlyDictionary<Guid, string>> EmailsAsync(IReadOnlyCollection<Guid> employmentIds, CancellationToken ct);

    /// <summary>How many people hold the position today, or will from a date already approved.</summary>
    Task<int> SeatsTakenAsync(Guid positionId, CancellationToken ct);

    /// <summary>Who holds the position today, the longest employed first.</summary>
    Task<IReadOnlyList<Guid>> HoldersAsync(Guid positionId, CancellationToken ct);

    /// <summary>The people who report to this manager today.</summary>
    Task<IReadOnlyList<Guid>> TeamAsync(Guid managerId, CancellationToken ct);

    Task<bool> HasReportsAsync(Guid employmentId, CancellationToken ct);

    /// <summary>Those of them whose last working day has passed.</summary>
    Task<IReadOnlyList<Guid>> LeftAsync(IReadOnlyCollection<Guid> employmentIds, CancellationToken ct);

    /// <summary>Everybody whose last working day was before that day.</summary>
    Task<IReadOnlyList<Guid>> LeftBeforeAsync(DateOnly day, CancellationToken ct);
}

public sealed record TrainingHint(Guid CourseId, string Title, int Minutes);

/// <summary>Provided by Learning: the open trainings that teach a skill.</summary>
public interface ITrainingHints
{
    Task<ILookup<Guid, TrainingHint>> BySkillAsync(CancellationToken ct);
}

/// <summary>Provided by Performance.</summary>
public interface ISkillCatalogue
{
    /// <summary>The skills in use, by name in the language of the caller.</summary>
    Task<IReadOnlyList<Choice>> SkillsAsync(CancellationToken ct);

    /// <summary>The skills in which this person has not reached the level that the job needs, with that level.</summary>
    Task<IReadOnlyDictionary<Guid, int>> MissingAsync(EmployeeInfo employee, CancellationToken ct);
}

/// <summary>Where somebody does the work.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<WorkPlace>))]
public enum WorkPlace { OnSite, Hybrid, Remote, Field }

public sealed record NewHire(
    string EmployeeNo, string FullName, string? Email, string? Phone, DateOnly HireDate, Guid PositionId, Guid? ManagerId, string ReasonCode,
    string? FullNameBn = null, string? EmploymentType = null, DateOnly? ContractUntil = null, int ProbationMonths = 6);

/// <summary>Provided by Employees. Makes a candidate an employee, inside the caller's transaction.</summary>
public interface IHiring
{
    Task<Guid> HireAsync(NewHire hire, CancellationToken ct);
}

/// <summary>Somebody who can sign in.</summary>
public sealed record AccountInfo(string UserId, string Name, Guid? EmploymentId, IReadOnlyList<string> Roles);

/// <summary>Provided by Accounts. Closed accounts are never returned.</summary>
public interface IAccountDirectory
{
    Task<AccountInfo?> GetAsync(string userId, CancellationToken ct);

    Task<IReadOnlyList<AccountInfo>> ByUserIdsAsync(IReadOnlyCollection<string> userIds, CancellationToken ct);

    /// <summary>The accounts of these employees, and those that hold one of these roles.</summary>
    Task<IReadOnlyList<AccountInfo>> FindAsync(IReadOnlyCollection<Guid> employmentIds, IReadOnlyCollection<string> roles, CancellationToken ct);
}

/// <param name="Kind">What happened. The screen has a sentence for each kind, with the topic and the name in it.</param>
/// <param name="Link">The page that it is about.</param>
public sealed record Notice(string Kind, string Topic, string Name, string Link);

/// <summary>Provided by Workflow. The caller saves, so that nobody hears of something that did not happen.</summary>
public interface INotifications
{
    Task SendAsync(Notice notice, IReadOnlyCollection<Guid> employmentIds, CancellationToken ct);
    void Send(Notice notice, IReadOnlyCollection<string> userIds);

    /// <summary>For something that can happen many times a day: skips whoever has not yet read the last one about the same page.</summary>
    Task SendUnlessUnreadAsync(Notice notice, IReadOnlyCollection<string> userIds, CancellationToken ct);
}

public enum EmailState { Waiting, Sent, Failed }
public sealed record EmailInfo(string Subject, DateTimeOffset At, EmailState State);

/// <summary>Provided by Administration. The caller saves, so that no email tells of something that did not happen.</summary>
public interface IEmail
{
    /// <summary>The company has a mail server. Without one, <see cref="Send"/> does nothing.</summary>
    bool IsOn { get; }

    /// <param name="about">The record that it is about, so that it can be found and forgotten with it.</param>
    /// <param name="calendar">An appointment that goes with it, as a calendar file.</param>
    void Send(string? to, string subject, string body, Guid? about = null, string? calendar = null);
    Task<IReadOnlyList<EmailInfo>> AboutAsync(Guid about, CancellationToken ct);

    /// <summary>Removes the emails about these records. The caller saves.</summary>
    Task ForgetAsync(IReadOnlyCollection<Guid> about, CancellationToken ct);
}

public enum RequestStatus { Pending, Returned, Rejected, Approved, Withdrawn }

/// <param name="SubjectId">The record that the request is about.</param>
/// <param name="SubjectEmploymentId">The employee it is about, if any. That person may not decide it.</param>
/// <param name="DepartmentId">The unit whose head may have to approve.</param>
/// <param name="Facts">What the conditions of a step may look at, by the names that the handler lists.</param>
public sealed record WorkflowSubmission(
    string TransactionType,
    string SubjectName,
    Guid SubjectId,
    Guid? SubjectEmploymentId,
    string PayloadJson,
    Guid? CurrentManagerId,
    Guid? NewManagerId,
    string? IdempotencyKey = null,
    Guid? DepartmentId = null,
    IReadOnlyDictionary<string, string>? Facts = null);

/// <summary>Something that a condition of a workflow may look at, such as the salary of an offer.</summary>
public sealed record WorkflowFact(string Name, bool IsNumber);

public sealed record WorkflowRequestInfo(Guid Id, string TransactionType, Guid SubjectId, string RequestedBy, string PayloadJson);

/// <summary>Provided by Workflow.</summary>
public interface IWorkflowService
{
    Task<Guid> SubmitAsync(WorkflowSubmission submission, CancellationToken ct);

    /// <summary>Sends a returned request again with a new payload. Every earlier approval is void.</summary>
    Task ResubmitAsync(Guid requestId, WorkflowSubmission submission, CancellationToken ct);

    /// <summary>Ends a request that nobody has finished deciding. For the person who made it, and for HR.</summary>
    Task WithdrawAsync(Guid requestId, string? comment, CancellationToken ct);

    /// <summary>Takes the name of a person who must be forgotten out of the requests about these records, and out of the news. The caller saves.</summary>
    Task ForgetAsync(IReadOnlyCollection<Guid> subjectIds, CancellationToken ct);

    /// <summary>Whether the caller has a part in this request, or oversees it.</summary>
    Task<bool> CanOpenAsync(Guid requestId, CancellationToken ct);

    /// <summary>The record that a request is about.</summary>
    Task<Guid?> SubjectAsync(Guid requestId, CancellationToken ct);

    Task<IReadOnlyDictionary<Guid, RequestStatus>> StatusesAsync(IReadOnlyCollection<Guid> requestIds, CancellationToken ct);
}

/// <summary>
/// Provided by the module that owns the data. Runs inside the transaction of the last approval,
/// and must check its own rules again: the world may have changed since the request was made.
/// </summary>
public interface IApprovedChangeHandler
{
    bool Handles(string transactionType);
    Task ApplyAsync(WorkflowRequestInfo request, CancellationToken ct);

    /// <summary>The request was withdrawn, so what was waiting for it can be let go.</summary>
    Task WithdrawnAsync(WorkflowRequestInfo request, CancellationToken ct) => Task.CompletedTask;

    IReadOnlyList<WorkflowFact> Facts(string transactionType) => [];

    /// <summary>The request shows salaries, so of HR only those who may see salaries can open it.</summary>
    bool ShowsSalaries(string transactionType) => false;

    /// <summary>Of HR only the head, and whoever has a part in it, can open the request.</summary>
    bool IsConfidential(string transactionType) => false;

    /// <summary>One line says all that there is to decide, so that an approver can take several at once.</summary>
    bool IsShort(string transactionType) => false;
}

/// <summary>Provided by whoever builds on the timesheets of a closed month, such as payroll.</summary>
public interface ITimesheetUse
{
    Task<bool> IsUsedAsync(DateOnly month, CancellationToken ct);
}

/// <summary>For a service that both sends requests and handles their approval. It is made only when it is needed, because Workflow asks for all handlers first.</summary>
public sealed class LazyHandler<T>(IServiceProvider services, params string[] types) : IApprovedChangeHandler where T : IApprovedChangeHandler
{
    private T Service => (T)(services.GetService(typeof(T)) ?? throw new InvalidOperationException($"{typeof(T).Name} is not registered."));

    public bool Handles(string transactionType) => types.Contains(transactionType);
    public Task ApplyAsync(WorkflowRequestInfo request, CancellationToken ct) => Service.ApplyAsync(request, ct);
    public Task WithdrawnAsync(WorkflowRequestInfo request, CancellationToken ct) => Service.WithdrawnAsync(request, ct);
    public IReadOnlyList<WorkflowFact> Facts(string transactionType) => Service.Facts(transactionType);
    public bool ShowsSalaries(string transactionType) => Service.ShowsSalaries(transactionType);
    public bool IsConfidential(string transactionType) => Service.IsConfidential(transactionType);
    public bool IsShort(string transactionType) => Service.IsShort(transactionType);
}

/// <param name="Absent">Days without leave and without a punch.</param>
/// <param name="Late">On how many days somebody came late.</param>
/// <param name="OvertimeMinutes">Only what counts.</param>
public sealed record TimeTotals(decimal UnpaidLeave, decimal Absent, int Late, int OvertimeMinutes);

/// <summary>Provided by Time.</summary>
public interface ITimesheets
{
    /// <summary>The totals of a closed month, or null when attendance was not kept in it. An open month is refused.</summary>
    Task<IReadOnlyDictionary<Guid, TimeTotals>?> ClosedAsync(DateOnly month, CancellationToken ct);
}

/// <summary>Something approved elsewhere that is paid with the salary: leave days, or an amount. A negative amount is owed by the employee.</summary>
public sealed record PayrollItem(PayrollItemKind Kind, Guid Id, Guid EmploymentId, decimal? Days, decimal? Amount, string? Note);

public enum PayrollItemKind { LeaveDays, Expense }

/// <summary>Provided by each module that has something to pay with the salary. Payroll keeps in mind what it has paid already.</summary>
public interface IPayrollSource
{
    Task<IReadOnlyList<PayrollItem>> ApprovedAsync(CancellationToken ct);
}

/// <summary>Provided by Payroll.</summary>
public interface IPaidItems
{
    /// <summary>In the salary of which month these were paid. What is missing was not paid yet.</summary>
    Task<IReadOnlyDictionary<Guid, DateOnly>> MonthsAsync(IReadOnlyCollection<Guid> ids, CancellationToken ct);

    /// <summary>The money the company pays in, as three letters.</summary>
    Task<string> CurrencyAsync(CancellationToken ct);
}

/// <summary>Something the assistant may look up. It must only read, and must check the caller's rights itself.</summary>
public sealed record AssistantTool(string Name, string Description, Delegate Method);

/// <summary>Provided by each module that lets the assistant read from it.</summary>
public interface IAssistantTools
{
    IEnumerable<AssistantTool> Tools { get; }

    /// <summary>The passages that the tools of this request have shown so far, for the answer to point at.</summary>
    IReadOnlyList<AssistantSource> Sources => [];

    /// <summary>Forms that the tools of this request have filled in. The person opens one, checks it and sends it, or does not.</summary>
    IReadOnlyList<AssistantForm> Forms => [];
}

/// <param name="Kind">What the form is for. The screen has a text for each kind.</param>
/// <param name="Link">The page with the form, and in it what the tool filled in.</param>
public sealed record AssistantForm(string Kind, string Link);

/// <param name="Number">What the answer writes in square brackets.</param>
public sealed record AssistantSource(int Number, Guid DocumentId, string Title, int Version, int Page);

/// <summary>Provided by the assistant: turns text into numbers, so that texts with a like meaning can be found.</summary>
public interface ITextEmbedding
{
    /// <summary>The model in use, or null when none is set up.</summary>
    string? Model { get; }

    Task<IReadOnlyList<float[]>> EmbedAsync(IReadOnlyList<string> texts, CancellationToken ct);
}

/// <summary>Provided by the policies: the separate database that finds texts by meaning. Without it SQL Server's own copy is compared.</summary>
public interface IVectorDatabase
{
    bool IsOn { get; }
    Task<bool> AnswersAsync(CancellationToken ct);
}

/// <summary>A photo for the assistant to read. It is not kept with the draft.</summary>
public sealed record Picture(string ContentType, byte[] Content);

/// <summary>Provided by the assistant. The answer is a proposal: a person must check it before it is saved anywhere.</summary>
public interface IDrafting
{
    bool IsAvailable { get; }

    /// <param name="version">Names the instructions, so that a draft can be explained later.</param>
    Task<T> DraftAsync<T>(string kind, Guid subjectId, string version, string instructions, string input, CancellationToken ct, Picture? picture = null);

    /// <summary>Removes the drafts about these records. The caller saves.</summary>
    Task ForgetAsync(IReadOnlyCollection<Guid> subjectIds, CancellationToken ct);
}
