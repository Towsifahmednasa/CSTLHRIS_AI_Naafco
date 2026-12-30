using Hrms.Contracts;
using Hrms.Platform;
using Microsoft.EntityFrameworkCore;

namespace Hrms.Workflow;

/// <param name="Step">The place of the step in the definition. Null for HR, who decides when nobody else is left.</param>
/// <param name="Holders">Up to five people who have the role.</param>
/// <param name="IsHrInstead">The step names somebody who is not there or would decide about themselves.</param>
public sealed record TriedStep(int? Step, string Result, string? Role, string? Name, IReadOnlyList<string> Holders, bool IsHrInstead);

public sealed class WorkflowService(
    HrmsDbContext db, ICurrentUser user, TimeProvider clock, BusinessCalendar calendar, IEnumerable<IApprovedChangeHandler> handlers,
    IPositionDirectory positions, IEmployeeDirectory employees, IAccountDirectory accounts, INotifications notifications, IEvents events) : IWorkflowService
{
    private IReadOnlyList<Seat>? _seats;

    public async Task<Guid> SubmitAsync(WorkflowSubmission submission, CancellationToken ct)
    {
        if (submission.IdempotencyKey is { } key)
        {
            var earlier = await db.Set<WorkflowRequest>()
                .SingleOrDefaultAsync(r => r.RequestedBy == user.UserId && r.IdempotencyKey == key, ct);
            if (earlier is not null)
                return earlier.PayloadHash == WorkflowRequest.Hash(submission.PayloadJson)
                    ? earlier.Id
                    : throw new ConflictException("This Idempotency-Key was already used for a different request.");
        }
        var definition = await ActiveDefinition(submission.TransactionType, ct);
        var request = new WorkflowRequest(definition, await Plan(definition, user.UserId, user.EmploymentId, submission, ct), submission, user, clock.GetUtcNow());
        db.Add(request);
        await Announce(request, ct);
        await db.SaveChangesAsync(ct);
        return request.Id;
    }

    public async Task ResubmitAsync(Guid requestId, WorkflowSubmission submission, CancellationToken ct)
    {
        var request = await Load(requestId, ct);
        var definition = await ActiveDefinition(submission.TransactionType, ct);
        request.Resubmit(definition, await Plan(definition, request.RequestedBy, request.RequestedByEmploymentId, submission, ct), submission, user, clock.GetUtcNow());
        await Announce(request, ct);
        await db.SaveChangesAsync(ct);
    }

    public async Task WithdrawAsync(Guid requestId, string? comment, CancellationToken ct)
    {
        var request = await Load(requestId, ct);
        if (!CanOpen(request, await SeatsAsync(ct)))
            throw new NotFoundException("Request");
        if (!request.IsRequester(user) && !Oversees(request))
            throw new ForbiddenException("Only whoever asked, or HR, can withdraw this request.");
        request.Withdraw(comment, user, clock.GetUtcNow());
        await Handler(request).WithdrawnAsync(Info(request), ct);
        TellRequester(request, "Withdrawn");
        await db.SaveChangesAsync(ct);
    }

    public async Task ForgetAsync(IReadOnlyCollection<Guid> subjectIds, CancellationToken ct)
    {
        var requests = await db.Set<WorkflowRequest>().Where(r => subjectIds.Contains(r.SubjectId)).ToListAsync(ct);
        foreach (var request in requests)
            request.ForgetSubject();
        var links = requests.Select(r => $"/approvals/{r.Id}").ToList();
        db.RemoveRange(await db.Set<Notification>().Where(n => links.Contains(n.Link)).ToListAsync(ct));
    }

    public async Task<RequestStatus> DecideAsync(Guid requestId, Decision decision, string payloadHash, string? comment, CancellationToken ct)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        var request = await Load(requestId, ct);
        request.Decide(decision, payloadHash, comment, await SeatsAsync(ct), clock.GetUtcNow());
        await db.SaveChangesAsync(ct); // a second approver at the same moment stops here
        if (request.Status == RequestStatus.Approved)
            await Handler(request).ApplyAsync(Info(request), ct);
        if (request.Status == RequestStatus.Pending)
            await Announce(request, ct);
        else
        {
            TellRequester(request, request.Status.ToString());
            await events.RaiseAsync(EventKinds.Decided, request.Id, new { request.TransactionType, Status = request.Status.ToString(), request.SubjectId, EmploymentId = request.SubjectEmploymentId }, ct);
        }
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return request.Status;
    }

    public async Task ReassignAsync(Guid requestId, Guid taskId, Guid employmentId, string? comment, CancellationToken ct)
    {
        user.RequireRole(Roles.HrAdmin, Roles.HrHead);
        var request = await Load(requestId, ct);
        var task = request.Tasks.SingleOrDefault(t => t.Id == taskId) ?? throw new NotFoundException("Step");
        var to = await Account(employmentId, ct);
        var from = task.ApproverRole ?? (await employees.NamesAsync([task.ApproverEmploymentId!.Value], ct)).GetValueOrDefault(task.ApproverEmploymentId.Value, "");
        request.Reassign(taskId, to, from, comment, user, clock.GetUtcNow());
        await Announce(request, ct);
        await db.SaveChangesAsync(ct);
    }

    /// <summary>What waits for this person now, oldest first.</summary>
    public async Task<IReadOnlyList<WorkflowRequest>> InboxAsync(CancellationToken ct)
    {
        var seats = await SeatsAsync(ct);
        var roles = seats.SelectMany(s => s.Roles).Distinct().ToList();
        var people = seats.Select(s => s.EmploymentId).OfType<Guid>().ToList();
        var open = await db.Set<WorkflowRequest>().AsNoTracking().Include(r => r.Tasks)
            .Where(r => r.Status == RequestStatus.Pending && r.Tasks.Any(t => t.State == TaskState.Active
                && ((t.ApproverEmploymentId != null && people.Contains(t.ApproverEmploymentId.Value))
                    || (t.ApproverRole != null && roles.Contains(t.ApproverRole)))))
            .OrderBy(r => r.RequestedAt).Take(200).ToListAsync(ct);
        return open.Where(r => r.Turn(seats) is not null).ToList();
    }

    public async Task<bool> CanOpenAsync(Guid requestId, CancellationToken ct) => CanOpen(await Load(requestId, ct), await SeatsAsync(ct));

    public bool CanOpen(WorkflowRequest request, IReadOnlyList<Seat> seats) => Oversees(request) || request.IsRequester(user)
        || request.Tasks.Any(t => t.DecidedBy == user.UserId || (t.State is not (TaskState.Waiting or TaskState.Skipped) && seats.Any(t.BelongsTo)));

    public Task<Guid?> SubjectAsync(Guid requestId, CancellationToken ct) =>
        db.Set<WorkflowRequest>().Where(r => r.Id == requestId).Select(r => (Guid?)r.SubjectId).SingleOrDefaultAsync(ct);

    public async Task<IReadOnlyDictionary<Guid, RequestStatus>> StatusesAsync(IReadOnlyCollection<Guid> requestIds, CancellationToken ct) =>
        await db.Set<WorkflowRequest>().Where(r => requestIds.Contains(r.Id)).Select(r => new { r.Id, r.Status })
            .ToDictionaryAsync(r => r.Id, r => r.Status, ct);

    public async Task<WorkflowRequest> Load(Guid id, CancellationToken ct) =>
        await db.Set<WorkflowRequest>().Include(r => r.Tasks).Include(r => r.Events).AsSplitQuery().SingleOrDefaultAsync(r => r.Id == id, ct)
        ?? throw new NotFoundException("Request");

    /// <summary>The caller, and everybody the caller stands in for today.</summary>
    public async Task<IReadOnlyList<Seat>> SeatsAsync(CancellationToken ct)
    {
        if (_seats is not null)
            return _seats;
        var seats = new List<Seat> { new(user.UserId, user.DisplayName, user.EmploymentId, Roles.All.Where(user.IsInRole).ToList()) };
        var today = calendar.Today;
        foreach (var delegation in await Running(today).Where(d => d.ToUserId == user.UserId).ToListAsync(ct))
        {
            // The rights of the other person as they are now, not as they were on the first day.
            if (await accounts.GetAsync(delegation.FromUserId, ct) is { } from)
                seats.Add(new(from.UserId, from.Name, from.EmploymentId, delegation.WithRoles ? Shareable(from) : []));
        }
        return _seats = seats;
    }

    /// <summary>The caller hands their own work over, or HR does it for somebody who is away.</summary>
    public async Task<Guid> DelegateAsync(Guid? fromEmploymentId, Guid toEmploymentId, DateOnly start, DateOnly end, string? note, CancellationToken ct)
    {
        var isOwn = fromEmploymentId is null || fromEmploymentId == user.EmploymentId;
        if (!isOwn)
            user.RequireRole(Roles.HrAdmin);
        var from = isOwn ? new AccountInfo(user.UserId, user.DisplayName, user.EmploymentId, []) : await Account(fromEmploymentId!.Value, ct);
        var delegation = new Delegation(from, await Account(toEmploymentId, ct), start, end, note, withRoles: isOwn, calendar.Today, user);
        db.Add(delegation);
        notifications.Send(new("Delegated", "", from.Name, "/approvals"), [delegation.ToUserId]);
        await db.SaveChangesAsync(ct);
        return delegation.Id;
    }

    public async Task StopDelegationAsync(Guid id, CancellationToken ct)
    {
        var delegation = await db.Set<Delegation>().SingleOrDefaultAsync(d => d.Id == id, ct);
        if (delegation is null || (delegation.FromUserId != user.UserId && !user.IsInRole(Roles.HrAdmin)))
            throw new NotFoundException("Delegation");
        delegation.Stop(clock.GetUtcNow());
        await db.SaveChangesAsync(ct);
    }

    /// <summary>HR may look at every request, except that salaries are only for those who may see them, and what is confidential only for the head.</summary>
    public bool Oversees(WorkflowRequest request)
    {
        var handler = handlers.SingleOrDefault(h => h.Handles(request.TransactionType));
        return user.IsHr() && (user.SeesSalaries() || handler?.ShowsSalaries(request.TransactionType) != true) && (user.IsInRole(Roles.HrHead) || handler?.IsConfidential(request.TransactionType) != true);
    }

    public bool IsShort(WorkflowRequest request) => handlers.SingleOrDefault(h => h.Handles(request.TransactionType))?.IsShort(request.TransactionType) == true;

    public IReadOnlyList<WorkflowFact> Facts(string transactionType) =>
        handlers.SingleOrDefault(h => h.Handles(transactionType))?.Facts(transactionType) ?? [];

    public async Task<WorkflowDefinition> ChangeDefinitionAsync(string transactionType, IReadOnlyList<StepRule> steps, CancellationToken ct)
    {
        user.RequireRole(Roles.HrAdmin);
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        var current = await db.Set<WorkflowDefinition>().SingleOrDefaultAsync(d => d.TransactionType == transactionType && d.IsActive, ct)
            ?? throw new NotFoundException("Workflow");
        var next = new WorkflowDefinition(transactionType, current.Version + 1, steps);
        await CheckAsync(transactionType, steps, ct);
        current.Retire();
        await db.SaveChangesAsync(ct);
        db.Add(next);
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return next;
    }

    /// <summary>Reminds, and moves steps on that have waited too long or whose approver has left.</summary>
    public async Task RunLateAsync(CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        var ids = await db.Set<WorkflowRequest>().Where(r => r.Status == RequestStatus.Pending).Select(r => r.Id).ToListAsync(ct);
        foreach (var some in ids.Chunk(100))
        {
            var open = await db.Set<WorkflowRequest>().Include(r => r.Tasks).Where(r => some.Contains(r.Id)).ToListAsync(ct);
            var approvers = open.SelectMany(r => r.ActiveTasks).Select(t => t.ApproverEmploymentId).OfType<Guid>().Distinct().ToList();
            var names = await employees.NamesAsync(approvers, ct);
            var left = (await employees.LeftAsync(approvers, ct)).ToHashSet();
            foreach (var request in open)
            {
                foreach (var task in request.RunLate(names, left, user.DisplayName, now))
                    notifications.Send(Notice(request, "Reminder"), await Audience(request, task, ct));
                await Announce(request, ct);
            }
            try
            {
                await db.SaveChangesAsync(ct);
            }
            catch (DbUpdateConcurrencyException)
            {
                // Somebody decided at this moment. The next run looks again.
            }
            db.ChangeTracker.Clear();
        }
    }

    private async Task<List<WorkflowTask>> Plan(WorkflowDefinition definition, string requestedBy, Guid? requesterId, WorkflowSubmission submission, CancellationToken ct)
    {
        var named = new List<Guid?>();
        foreach (var step in definition.Steps)
        {
            named.Add(step.Kind switch
            {
                ApproverKind.CurrentManager => submission.CurrentManagerId,
                ApproverKind.NewManager => submission.NewManagerId,
                ApproverKind.Person => (await employees.LeftAsync([step.TargetId!.Value], ct)).Count == 0 ? step.TargetId : null,
                ApproverKind.Position => await Holder([step.TargetId!.Value], submission.SubjectEmploymentId, ct),
                ApproverKind.DepartmentHead when submission.DepartmentId is { } unit =>
                    await Holder(await positions.HeadsAsync(unit, ct), submission.SubjectEmploymentId, ct),
                _ => null,
            });
        }
        var tasks = Route.Build(definition.Steps, named, requesterId, submission);
        var stuck = new HashSet<string>();
        foreach (var role in tasks.Where(t => t.State == TaskState.Waiting && t.ApproverRole is not null).Select(t => t.ApproverRole!).Distinct())
        {
            var holders = await accounts.FindAsync([], [role], ct);
            if (holders.Count > 0 && holders.All(a => a.UserId == requestedBy || (a.EmploymentId is { } e && (e == requesterId || e == submission.SubjectEmploymentId))))
                stuck.Add(role);
        }
        Route.PassOver(tasks, stuck);
        return tasks;
    }

    private async Task CheckAsync(string transactionType, IReadOnlyList<StepRule> steps, CancellationToken ct)
    {
        var facts = Facts(transactionType);
        foreach (var condition in steps.Select(s => s.Condition).OfType<StepCondition>())
        {
            var fact = facts.SingleOrDefault(f => f.Name == condition.Fact);
            if (fact is null || string.IsNullOrWhiteSpace(condition.Value) || condition.Value.Length > 200
                || fact.IsNumber != condition.Comparison is Comparison.AtLeast or Comparison.Below || (fact.IsNumber && !StepCondition.IsNumber(condition.Value)))
                throw new DomainException("workflow.condition", "This condition does not fit the kind of request.");
        }
        foreach (var step in steps.Where(s => s.TargetId is not null))
        {
            if (step.Kind == ApproverKind.Person)
                await Account(step.TargetId!.Value, ct);
            else if (!(await positions.GetAsync([step.TargetId!.Value], ct)).ContainsKey(step.TargetId.Value))
                throw new NotFoundException("Position");
        }
    }

    /// <summary>Who would decide on a request about this person, without asking anybody. The person asks for it themselves, or HR does.</summary>
    /// <param name="facts">What is said about the request, such as the number of days. What is left out counts as "needed", as in a real request.</param>
    public async Task<List<TriedStep>> TryAsync(string transactionType, IReadOnlyList<StepRule> steps, Guid employmentId, bool byThemselves, IReadOnlyDictionary<string, string>? facts, CancellationToken ct)
    {
        user.RequireRole(Roles.HrAdmin, Roles.HrHead);
        var definition = new WorkflowDefinition(transactionType, 1, steps);
        await CheckAsync(transactionType, steps, ct);
        var subject = await employees.GetLastKnownAsync(employmentId, ct);
        var known = Facts(transactionType);
        facts = facts?.Where(f => !string.IsNullOrWhiteSpace(f.Value)).ToDictionary();
        if (facts?.Any(f => known.SingleOrDefault(k => k.Name == f.Key) is not { } fact || (fact.IsNumber && !StepCondition.IsNumber(f.Value))) == true)
            throw new DomainException("workflow.condition", "This condition does not fit the kind of request.");
        var submission = new WorkflowSubmission(transactionType, subject.FullName, employmentId, employmentId, "{}", subject.ManagerId, null, DepartmentId: subject.DepartmentId, Facts: facts);
        var requester = byThemselves ? (await accounts.FindAsync([employmentId], [], ct)).FirstOrDefault()?.UserId ?? "" : user.UserId;
        var tasks = new Queue<WorkflowTask>(await Plan(definition, requester, byThemselves ? employmentId : user.EmploymentId, submission, ct));
        var names = await employees.NamesAsync(tasks.Select(t => t.ApproverEmploymentId).OfType<Guid>().Distinct().ToList(), ct);
        var tried = new List<TriedStep>();
        for (var i = 0; i < steps.Count; i++)
            tried.Add(steps[i].Condition?.IsTrue(facts) == false ? new(i, "NotNeeded", null, null, [], false) : await Show(i, tasks.Dequeue(), steps[i].Kind != ApproverKind.Role));
        if (tasks.TryDequeue(out var last))
            tried.Add(await Show(null, last, true));
        return tried;

        async Task<TriedStep> Show(int? step, WorkflowTask task, bool isNamed)
        {
            var holders = task.ApproverRole is { } role ? (await accounts.FindAsync([], [role], ct)).Select(a => a.Name).Order().ToList() : [];
            return new(step, task.State == TaskState.Skipped ? "PassedOver" : "Decides", task.ApproverRole, task.ApproverEmploymentId is { } id ? names.GetValueOrDefault(id) : null, holders.Take(5).ToList(), isNamed && task.ApproverRole is not null);
        }
    }

    /// <summary>The first of these positions that somebody else than the subject holds.</summary>
    private async Task<Guid?> Holder(IReadOnlyList<Guid> positionIds, Guid? subject, CancellationToken ct)
    {
        foreach (var id in positionIds)
        {
            if ((await employees.HoldersAsync(id, ct)).Where(h => h != subject).Select(h => (Guid?)h).FirstOrDefault() is { } holder)
                return holder;
        }
        return null;
    }

    /// <summary>Tells everybody whose turn it has become. The caller saves.</summary>
    private async Task Announce(WorkflowRequest request, CancellationToken ct)
    {
        foreach (var task in request.ActiveTasks.Where(t => !t.IsAnnounced))
        {
            task.IsAnnounced = true;
            notifications.Send(Notice(request, "Waiting"), await Audience(request, task, ct));
        }
    }

    private async Task<IReadOnlyCollection<string>> Audience(WorkflowRequest request, WorkflowTask task, CancellationToken ct)
    {
        var approvers = (await accounts.FindAsync(task.ApproverEmploymentId is { } id ? [id] : [], task.ApproverRole is { } role ? [role] : [], ct))
            .Where(a => !request.Concerns(a.UserId, a.EmploymentId)).Select(a => a.UserId).ToList();
        var standIns = await Running(calendar.Today)
            .Where(d => approvers.Contains(d.FromUserId) && (task.ApproverRole == null || d.WithRoles)).Select(d => d.ToUserId).ToListAsync(ct);
        return approvers.Union(standIns).Where(a => a != request.RequestedBy).ToList();
    }

    private void TellRequester(WorkflowRequest request, string kind)
    {
        if (request.RequestedBy != user.UserId)
            notifications.Send(Notice(request, kind), [request.RequestedBy]);
    }

    private static Notice Notice(WorkflowRequest request, string kind) => new(kind, request.TransactionType, request.SubjectName, $"/approvals/{request.Id}");

    private IQueryable<Delegation> Running(DateOnly day) => db.Set<Delegation>().Where(d => d.EndedAt == null && d.Start <= day && d.End >= day);

    /// <summary>Giving accounts to people is nobody's to hand over.</summary>
    private static IReadOnlyCollection<string> Shareable(AccountInfo account) => account.Roles.Where(r => r != Roles.Administrator).ToList();

    private async Task<AccountInfo> Account(Guid employmentId, CancellationToken ct) => (await accounts.FindAsync([employmentId], [], ct)).SingleOrDefault()
        ?? throw new DomainException("workflow.no_account", "This employee cannot sign in, so they cannot decide anything.");

    private IApprovedChangeHandler Handler(WorkflowRequest request) => handlers.Single(h => h.Handles(request.TransactionType));

    private static WorkflowRequestInfo Info(WorkflowRequest request) =>
        new(request.Id, request.TransactionType, request.SubjectId, request.RequestedBy, request.PayloadJson);

    private async Task<WorkflowDefinition> ActiveDefinition(string transactionType, CancellationToken ct) =>
        await db.Set<WorkflowDefinition>().SingleOrDefaultAsync(d => d.TransactionType == transactionType && d.IsActive, ct)
        ?? throw new DomainException("workflow.missing", $"No approval workflow is set up for '{transactionType}'.");
}

internal sealed class LateSteps(WorkflowService service) : IBackgroundWork
{
    public Task RunAsync(CancellationToken ct) => service.RunLateAsync(ct);
}
