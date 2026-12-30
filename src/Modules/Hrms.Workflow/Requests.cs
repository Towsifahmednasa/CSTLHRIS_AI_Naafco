using System.Security.Cryptography;
using System.Text;
using Hrms.Contracts;
using Hrms.Platform;

namespace Hrms.Workflow;

/// <summary>Somebody whose steps the caller may decide: the caller, or a person who handed their work over for some days.</summary>
public sealed record Seat(string UserId, string Name, Guid? EmploymentId, IReadOnlyCollection<string> Roles);

public sealed class WorkflowTask : TenantEntity
{
    public Guid RequestId { get; internal set; }
    public int Revision { get; internal set; }

    /// <summary>Tasks with the same number are decided at the same time.</summary>
    public int Order { get; internal set; }
    public Guid? ApproverEmploymentId { get; internal set; }
    public string? ApproverRole { get; internal set; }
    public TaskState State { get; internal set; }
    public DateTimeOffset? ActiveSince { get; internal set; }

    /// <summary>The approver has been told that the task waits.</summary>
    public bool IsAnnounced { get; internal set; }
    public int? RemindAfterDays { get; internal set; }
    public DateTimeOffset? RemindedAt { get; internal set; }
    public int? EscalateAfterDays { get; internal set; }
    public string? EscalateTo { get; internal set; }
    public string? DecidedBy { get; internal set; }
    public string? DecidedByName { get; internal set; }

    /// <summary>Whose step it was, when somebody decided for another person.</summary>
    public string? DecidedForName { get; internal set; }
    public DateTimeOffset? DecidedAt { get; internal set; }
    public string? Comment { get; internal set; }

    /// <summary>The exact content that was approved.</summary>
    public string? DecidedPayloadHash { get; internal set; }

    public DateTimeOffset? DueAt => (EscalateAfterDays ?? RemindAfterDays) is { } days ? ActiveSince?.AddDays(days) : null;

    public bool BelongsTo(Seat seat) =>
        ApproverRole is { } role ? seat.Roles.Contains(role) : ApproverEmploymentId is { } id && id == seat.EmploymentId;

    internal void GiveTo(Guid? employmentId, string? role, DateTimeOffset now) =>
        (ApproverEmploymentId, ApproverRole, ActiveSince, IsAnnounced, RemindedAt) = (employmentId, role, now, false, null);
}

public enum WorkflowEventKind { Reminded, Escalated, Reassigned, ApproverLeft, Withdrawn }

/// <summary>What happened to a request besides the decisions.</summary>
public sealed class WorkflowEvent : TenantEntity
{
    public Guid RequestId { get; internal set; }
    public WorkflowEventKind Kind { get; internal set; }
    public DateTimeOffset At { get; internal set; }
    public string ByName { get; internal set; } = "";

    /// <summary>A name, or the code of a role.</summary>
    public string? From { get; internal set; }
    public string? To { get; internal set; }
    public string? Comment { get; internal set; }
}

public sealed class WorkflowRequest : TenantEntity
{
    private readonly List<WorkflowTask> _tasks = [];
    private readonly List<WorkflowEvent> _events = [];

    private WorkflowRequest() { }

    public WorkflowRequest(WorkflowDefinition definition, IReadOnlyList<WorkflowTask> route, WorkflowSubmission submission, ICurrentUser requester, DateTimeOffset now)
    {
        TransactionType = submission.TransactionType;
        SubjectId = submission.SubjectId;
        SubjectEmploymentId = submission.SubjectEmploymentId;
        RequestedBy = requester.UserId;
        RequestedByName = requester.DisplayName;
        RequestedByEmploymentId = requester.EmploymentId;
        RequestedAt = now;
        IdempotencyKey = submission.IdempotencyKey;
        Start(definition, route, submission, now);
    }

    public string TransactionType { get; private set; } = "";
    public Guid DefinitionId { get; private set; }
    [Sensitive] public string SubjectName { get; private set; } = "";

    /// <summary>The person behind it must be forgotten. What was decided stays.</summary>
    internal void ForgetSubject() => SubjectName = "–";
    public Guid SubjectId { get; private set; }
    public Guid? SubjectEmploymentId { get; private set; }
    public string RequestedBy { get; private set; } = "";
    public string RequestedByName { get; private set; } = "";
    public Guid? RequestedByEmploymentId { get; private set; }
    public DateTimeOffset RequestedAt { get; private set; }
    public RequestStatus Status { get; private set; }
    public int Revision { get; private set; }

    [Sensitive]
    public string PayloadJson { get; private set; } = "";
    public string PayloadHash { get; private set; } = "";
    public string? IdempotencyKey { get; private set; }

    /// <summary>Counts decisions and changes of approver, so that two at the same moment collide.</summary>
    public int DecisionCount { get; private set; }
    public byte[] RowVersion { get; private set; } = [];
    public IReadOnlyList<WorkflowTask> Tasks => _tasks;
    public IReadOnlyList<WorkflowEvent> Events => _events;

    public IEnumerable<WorkflowTask> ActiveTasks => _tasks.Where(t => t.State == TaskState.Active);

    public static string Hash(string payload) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(payload)));

    public bool IsRequester(ICurrentUser user) => IsRequester(user.UserId, user.EmploymentId);

    private bool IsRequester(string userId, Guid? employmentId) =>
        userId == RequestedBy || (employmentId is { } id && id == RequestedByEmploymentId);

    private bool IsSubject(Guid? employmentId) => SubjectEmploymentId is { } id && id == employmentId;

    /// <summary>The person asked for this, or it is about them. They have no say in it, and nor has anybody in their place.</summary>
    public bool Concerns(string userId, Guid? employmentId) => IsRequester(userId, employmentId) || IsSubject(employmentId);

    /// <param name="seats">The caller first, then the people the caller stands in for.</param>
    public (WorkflowTask Task, Seat Seat)? Turn(IReadOnlyList<Seat> seats)
    {
        if (Status != RequestStatus.Pending || Concerns(seats[0].UserId, seats[0].EmploymentId))
            return null;
        foreach (var seat in seats.Where(s => !Concerns(s.UserId, s.EmploymentId)))
        {
            if (ActiveTasks.OrderBy(t => t.Id).FirstOrDefault(t => t.BelongsTo(seat)) is { } task)
                return (task, seat);
        }
        return null;
    }

    public void Resubmit(WorkflowDefinition definition, IReadOnlyList<WorkflowTask> route, WorkflowSubmission submission, ICurrentUser user, DateTimeOffset now)
    {
        if (!IsRequester(user))
            throw new ForbiddenException("Only the person who made the request can send it again.");
        if (Status != RequestStatus.Returned)
            throw new DomainException("workflow.not_returned", "Only a returned request can be sent again.");
        if (submission.TransactionType != TransactionType || submission.SubjectId != SubjectId)
            throw new DomainException("workflow.different", "The record and the kind of change must stay the same.");
        Start(definition, route, submission, now);
    }

    public void Withdraw(string? comment, ICurrentUser user, DateTimeOffset now)
    {
        if (!IsRequester(user) && !user.IsHr())
            throw new ForbiddenException("Only the person who made the request, or HR, can withdraw it.");
        if (Status is not (RequestStatus.Pending or RequestStatus.Returned))
            throw new ConflictException("This request has already been decided.");
        SkipOpenTasks();
        DecisionCount++;
        Status = RequestStatus.Withdrawn;
        Note(WorkflowEventKind.Withdrawn, user.DisplayName, now, comment: Checked(comment));
    }

    /// <param name="payloadHash">The hash of the content the approver was looking at.</param>
    public void Decide(Decision decision, string payloadHash, string? comment, IReadOnlyList<Seat> seats, DateTimeOffset now)
    {
        var user = seats[0];
        if (Status != RequestStatus.Pending)
            throw new ConflictException("This request has already been decided.");
        // Read in the very moment in which somebody else decided: the step is over, the request does not say so yet.
        if (Tasks.All(t => t.State != TaskState.Active))
            throw new ConflictException("This request has already been decided.");
        if (IsRequester(user.UserId, user.EmploymentId))
            throw new ForbiddenException("You cannot decide your own request.");
        if (IsSubject(user.EmploymentId))
            throw new ForbiddenException("You cannot decide a change to your own record.");
        if (Turn(seats) is not var (task, seat))
            throw new ForbiddenException("This request is not waiting for you.");
        if (payloadHash != PayloadHash || Hash(PayloadJson) != PayloadHash)
            throw new ConflictException("The request changed after you opened it. Read it again before deciding.");
        if (decision != Decision.Approve && string.IsNullOrWhiteSpace(comment))
            throw new DomainException("workflow.comment", "Give a reason when you return or reject a request.");

        DecisionCount++;
        task.Comment = Checked(comment);
        task.DecidedBy = user.UserId;
        task.DecidedByName = user.Name;
        task.DecidedForName = seat == user ? null : seat.Name;
        task.DecidedAt = now;
        task.DecidedPayloadHash = PayloadHash;
        switch (decision)
        {
            case Decision.Return:
                (task.State, Status) = (TaskState.Returned, RequestStatus.Returned);
                SkipOpenTasks();
                break;
            case Decision.Reject:
                (task.State, Status) = (TaskState.Rejected, RequestStatus.Rejected);
                SkipOpenTasks();
                break;
            default:
                task.State = TaskState.Approved;
                Advance(now);
                break;
        }
    }

    /// <summary>Gives a waiting step to somebody else, for example when the approver is ill.</summary>
    public void Reassign(Guid taskId, AccountInfo to, string fromName, string? comment, ICurrentUser user, DateTimeOffset now)
    {
        if (Concerns(user.UserId, user.EmploymentId))
            throw new ForbiddenException("You cannot choose who decides your own request.");
        if (Status != RequestStatus.Pending || ActiveTasks.SingleOrDefault(t => t.Id == taskId) is not { } task)
            throw new ConflictException("This request has already been decided.");
        if (Concerns(to.UserId, to.EmploymentId))
            throw new DomainException("workflow.own", "This person asked for the change or it is about them, so they cannot decide it.");
        if (string.IsNullOrWhiteSpace(comment))
            throw new DomainException("workflow.comment", "Give a reason when you return or reject a request.");
        task.GiveTo(to.EmploymentId, null, now);
        DecisionCount++;
        Note(WorkflowEventKind.Reassigned, user.DisplayName, now, fromName, to.Name, Checked(comment));
    }

    /// <summary>What the days of the running steps ask for. Returns the steps whose approver must be reminded.</summary>
    public IReadOnlyList<WorkflowTask> RunLate(IReadOnlyDictionary<Guid, string> names, IReadOnlySet<Guid> left, string byName, DateTimeOffset now)
    {
        var reminded = new List<WorkflowTask>();
        foreach (var task in Status == RequestStatus.Pending ? ActiveTasks.ToList() : [])
        {
            var from = task.ApproverRole ?? (task.ApproverEmploymentId is { } id ? names.GetValueOrDefault(id) : null);
            if (task.ApproverEmploymentId is { } approver && left.Contains(approver))
            {
                task.GiveTo(null, Roles.HrAdmin, now);
                DecisionCount++;
                Note(WorkflowEventKind.ApproverLeft, byName, now, from, Roles.HrAdmin);
            }
            else if (task.EscalateTo is { } next && next != task.ApproverRole && now >= task.ActiveSince?.AddDays(task.EscalateAfterDays!.Value))
            {
                task.GiveTo(null, next, now);
                task.EscalateTo = null;
                task.EscalateAfterDays = null;
                DecisionCount++;
                Note(WorkflowEventKind.Escalated, byName, now, from, next);
            }
            else if (task.RemindedAt is null && now >= task.ActiveSince?.AddDays(task.RemindAfterDays ?? int.MaxValue / 1000))
            {
                task.RemindedAt = now;
                Note(WorkflowEventKind.Reminded, byName, now, to: from);
                reminded.Add(task);
            }
        }
        return reminded;
    }

    private static string? Checked(string? comment) => comment?.Length > 1000
        ? throw new DomainException("workflow.comment_length", "The comment may hold 1000 characters.") : string.IsNullOrWhiteSpace(comment) ? null : comment.Trim();

    private void Note(WorkflowEventKind kind, string byName, DateTimeOffset now, string? from = null, string? to = null, string? comment = null) =>
        _events.Add(new WorkflowEvent { RequestId = Id, Kind = kind, ByName = byName, At = now, From = from, To = to, Comment = comment });

    private void SkipOpenTasks()
    {
        foreach (var task in _tasks.Where(t => t.State is TaskState.Waiting or TaskState.Active))
            task.State = TaskState.Skipped;
    }

    private void Start(WorkflowDefinition definition, IReadOnlyList<WorkflowTask> route, WorkflowSubmission submission, DateTimeOffset now)
    {
        Revision++;
        SubjectName = submission.SubjectName;
        DefinitionId = definition.Id;
        PayloadJson = submission.PayloadJson;
        PayloadHash = Hash(submission.PayloadJson);
        Status = RequestStatus.Pending;
        foreach (var task in route)
            (task.RequestId, task.Revision) = (Id, Revision);
        _tasks.AddRange(route);
        Advance(now);
    }

    private void Advance(DateTimeOffset now)
    {
        if (ActiveTasks.Any())
            return; // somebody else decides at the same time
        var waiting = _tasks.Where(t => t.Revision == Revision && t.State == TaskState.Waiting).ToList();
        if (waiting.Count == 0)
            Status = RequestStatus.Approved;
        foreach (var task in waiting.Where(t => t.Order == waiting.Min(w => w.Order)))
            (task.State, task.ActiveSince) = (TaskState.Active, now);
    }
}

public static class Route
{
    /// <summary>Turns the steps of a definition into tasks for real approvers.</summary>
    /// <param name="named">For each step the employee it leads to. Nobody means that HR decides instead.</param>
    public static List<WorkflowTask> Build(IReadOnlyList<StepRule> steps, IReadOnlyList<Guid?> named, Guid? requesterId, WorkflowSubmission submission)
    {
        var tasks = new List<WorkflowTask>();
        var order = 0;
        for (var i = 0; i < steps.Count; i++)
        {
            var step = steps[i];
            if (!step.WithPrevious)
                order++;
            if (step.Condition?.IsTrue(submission.Facts) == false)
                continue;
            // Nobody there, or the employee would approve their own change: HR decides instead.
            var role = step.Kind == ApproverKind.Role ? step.Role : named[i] is null || named[i] == submission.SubjectEmploymentId ? Roles.HrAdmin : null;
            var person = role is null ? named[i] : null;
            tasks.Add(new WorkflowTask
            {
                Order = order, ApproverRole = role, ApproverEmploymentId = person,
                State = person is not null && person == requesterId ? TaskState.Skipped : TaskState.Waiting,
                RemindAfterDays = step.RemindAfterDays, EscalateAfterDays = step.EscalateAfterDays, EscalateTo = step.EscalateTo,
            });
        }

        // The same approver twice in a row decides once, at the later step.
        var orders = tasks.Select(t => t.Order).Distinct().Order().ToList();
        for (var i = 0; i < tasks.Count; i++)
        {
            var next = orders.IndexOf(tasks[i].Order) + 1;
            if (tasks.Skip(i + 1).Any(t => (t.Order == tasks[i].Order || (next < orders.Count && t.Order == orders[next]))
                && t.ApproverEmploymentId == tasks[i].ApproverEmploymentId && t.ApproverRole == tasks[i].ApproverRole))
                tasks[i].State = TaskState.Skipped;
        }

        // Somebody other than the requester must always decide.
        if (tasks.All(t => t.State == TaskState.Skipped))
            tasks.Add(new WorkflowTask { Order = order + 1, ApproverRole = Roles.HrAdmin, State = TaskState.Waiting });
        return tasks;
    }

    /// <summary>A role that only the requester or the subject holds could never decide. The other steps then do, and at least one of them has to.</summary>
    public static void PassOver(List<WorkflowTask> tasks, IReadOnlySet<string> stuckRoles)
    {
        var stuck = tasks.Where(t => t.State == TaskState.Waiting && t.ApproverRole is { } role && stuckRoles.Contains(role)).ToList();
        if (tasks.Any(t => t.State == TaskState.Waiting && !stuck.Contains(t)))
            stuck.ForEach(t => t.State = TaskState.Skipped);
    }
}
