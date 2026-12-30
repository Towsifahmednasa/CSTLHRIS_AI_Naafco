using System.Globalization;
using System.Text.Json;
using Hrms.Contracts;
using Hrms.Platform;
using Microsoft.EntityFrameworkCore;

namespace Hrms.Performance;

public sealed record GoalBody(Guid? Id, string? Title, string? Measure, Guid? KpiId, Guid? ParentId, string? Unit, bool LowerIsBetter, decimal Start, decimal Target, int Weight, DateOnly Due,
    GoalCategory? Category = null, GoalPriority Priority = GoalPriority.Normal, DateOnly? StartOn = null, List<GoalStep>? Steps = null);

/// <param name="DoneSteps">All steps that are finished now. Null leaves them as they are.</param>
public sealed record ProgressBody(decimal Value, string? Note, GoalHealth? Health = null, List<string>? DoneSteps = null);
public sealed record TeamGoalBody(GoalBody Goal, List<Guid> EmploymentIds);

/// <summary>What the manager sees and approves.</summary>
public sealed record GoalsPayload(Guid CycleId, Guid EmploymentId, string Cycle, bool IsChange, List<GoalLine> Goals);
public sealed record GoalLine(string Title, string? Measure, string? Serves, string Unit, bool LowerIsBetter, decimal Start, decimal Target, int Weight, DateOnly Due, decimal? OldTarget, int? OldWeight, bool IsNew,
    string? Category = null, string? Priority = null, DateOnly? StartOn = null, List<GoalStep>? Steps = null);

/// <summary>Who the caller is to one employee. Payroll can find everybody in the directory, but has no business here.</summary>
public sealed record Standing(EmployeeInfo Employee, bool IsSelf, bool IsManager, bool IsHr);

public sealed class GoalService(HrmsDbContext db, ICurrentUser user, BusinessCalendar calendar, IEmployeeDirectory employees, IPositionDirectory positions, IWorkflowService workflow, INotifications notifications) : IApprovedChangeHandler
{
    public const string PlanType = "performance.goals";

    public bool Handles(string transactionType) => transactionType == PlanType;
    public IReadOnlyList<WorkflowFact> Facts(string transactionType) => [new("goals", true)];

    public async Task<Standing> StandingAsync(Guid employmentId, CancellationToken ct)
    {
        var employee = await employees.GetVisibleAsync(employmentId, calendar.Today, ct);
        var standing = new Standing(employee, employmentId == user.EmploymentId, employee.ManagerId is { } m && m == user.EmploymentId, user.IsHr());
        return standing.IsSelf || standing.IsManager || standing.IsHr ? standing : throw new NotFoundException("Employee");
    }

    public async Task<Cycle> CycleAsync(Guid id, CancellationToken ct) => await db.Set<Cycle>().SingleOrDefaultAsync(c => c.Id == id, ct) ?? throw new NotFoundException("Cycle");

    public async Task<PerformanceSettingsData> SettingsAsync(CancellationToken ct) => (await db.Set<PerformanceSettings>().AsNoTracking().SingleAsync(ct)).Data;

    /// <summary>The goals somebody can point at: those of the company and those of their manager.</summary>
    public async Task<List<Goal>> AboveAsync(Guid cycleId, Guid? managerId, CancellationToken ct) => await db.Set<Goal>().AsNoTracking()
        .Where(g => g.CycleId == cycleId && !g.IsDropped && (g.EmploymentId == null || (managerId != null && g.EmploymentId == managerId))).OrderBy(g => g.EmploymentId).ThenBy(g => g.Id).ToListAsync(ct);

    public Task<List<Goal>> HeldAsync(Guid cycleId, Guid employmentId, CancellationToken ct) =>
        db.Set<Goal>().Where(g => g.CycleId == cycleId && g.EmploymentId == employmentId && !g.IsDropped).OrderBy(g => g.Id).ToListAsync(ct);

    public async Task SaveAsync(Guid cycleId, Guid employmentId, List<GoalBody> wishes, CancellationToken ct)
    {
        var standing = await StandingAsync(employmentId, ct);
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await PrepareAsync(cycleId, standing.Employee, wishes, ct);
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
    }

    /// <summary>Saves the goals and asks for them to be agreed. Until then the goals agreed before go on holding.</summary>
    public async Task<Guid> SubmitAsync(Guid cycleId, Guid employmentId, List<GoalBody> wishes, CancellationToken ct)
    {
        var (employee, settings) = ((await StandingAsync(employmentId, ct)).Employee, await SettingsAsync(ct));
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        var plan = await PrepareAsync(cycleId, employee, wishes, ct);
        if (plan.Goals.Count == 0 || plan.Goals.Count > settings.MaxGoals || plan.Goals.Sum(g => g.Weight) != 100)
            throw new DomainException("performance.goals", "The goals need weights that make 100 percent together, and there may not be too many.");
        var (held, above) = (await HeldAsync(cycleId, employmentId, ct), await AboveAsync(cycleId, employee.ManagerId, ct));
        var payload = new GoalsPayload(cycleId, employmentId, (await CycleAsync(cycleId, ct)).Name, held.Count > 0, plan.Goals.Select(g =>
        {
            var old = held.Find(h => h.Key == g.Id)?.Data;
            return new GoalLine(g.Title, g.Measure, above.Find(a => a.Key == g.ParentId)?.Data.Title, g.Unit, g.LowerIsBetter, g.Start, g.Target, g.Weight, g.Due, old?.Target, old?.Weight, old is null && held.Count > 0, g.Category?.ToString(), g.Priority.ToString(), g.StartOn, g.Steps);
        }).ToList());
        var submission = new WorkflowSubmission(PlanType, employee.FullName, plan.Id, employee.Id, JsonSerializer.Serialize(payload, JsonSerializerOptions.Web), employee.ManagerId, null,
            DepartmentId: employee.DepartmentId, Facts: new Dictionary<string, string> { ["goals"] = plan.Goals.Count.ToString(CultureInfo.InvariantCulture) });
        plan.RequestId = await SendAsync(workflow, plan.RequestId, submission, ct);
        plan.State = PlanState.Submitted;
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return plan.RequestId.Value;
    }

    /// <summary>A request that was sent back goes on; one that ended is followed by a new one.</summary>
    internal static async Task<Guid> SendAsync(IWorkflowService workflow, Guid? last, WorkflowSubmission submission, CancellationToken ct)
    {
        if (last is { } id && (await workflow.StatusesAsync([id], ct)).GetValueOrDefault(id) == RequestStatus.Returned)
        {
            await workflow.ResubmitAsync(id, submission, ct);
            return id;
        }
        return await workflow.SubmitAsync(submission, ct);
    }

    public async Task ReportAsync(Guid goalId, ProgressBody body, CancellationToken ct)
    {
        var goal = await db.Set<Goal>().SingleOrDefaultAsync(g => g.Id == goalId && !g.IsDropped, ct) ?? throw new NotFoundException("Goal");
        if (goal.EmploymentId is { } owner)
            await StandingAsync(owner, ct);
        else
            RequireHr();
        if ((await CycleAsync(goal.CycleId, ct)).State is not (CycleState.Goals or CycleState.Reviews))
            throw new ConflictException("This cycle is over.");
        if (Math.Abs(body.Value) > 1_000_000_000_000 || body.Value != Math.Round(body.Value, 2))
            throw new DomainException("performance.value", "Check the number.");
        (goal.Actual, goal.UpdatedOn, goal.Health) = (body.Value, calendar.Today, body.Health);
        if (body.DoneSteps is { } done)
            goal.DoneSteps = (goal.Data.Steps ?? []).Select(s => s.Id).Where(done.Contains).ToList();
        db.Add(new GoalUpdate(goal.Id, body.Value, PerformanceModule.Long(body.Note), calendar.Today, user.DisplayName));
        await db.SaveChangesAsync(ct);
    }

    public async Task<Guid> SaveCompanyGoalAsync(Guid cycleId, Guid? goalId, GoalBody? body, CancellationToken ct)
    {
        RequireHr();
        if ((await CycleAsync(cycleId, ct)).State is not (CycleState.Goals or CycleState.Reviews))
            throw new ConflictException("This cycle is over.");
        var goal = goalId is { } id ? await db.Set<Goal>().SingleOrDefaultAsync(g => g.Id == id && g.CycleId == cycleId && g.EmploymentId == null, ct) ?? throw new NotFoundException("Goal") : null;
        if (body is null)
            goal!.IsDropped = true;
        else
        {
            var data = await CheckAsync(body, goal?.Key ?? SortableId.Next(), null, ct);
            if (goal is null)
                db.Add(goal = new Goal(cycleId, null, data));
            goal.Data = data;
        }
        await db.SaveChangesAsync(ct);
        return goal!.Id;
    }

    /// <summary>The approved goals now hold. Progress stays with a goal that was there before.</summary>
    public async Task ApplyAsync(WorkflowRequestInfo request, CancellationToken ct)
    {
        var plan = await db.Set<GoalPlan>().SingleAsync(p => p.Id == request.SubjectId, ct);
        if ((await CycleAsync(plan.CycleId, ct)).State != CycleState.Goals)
            throw new DomainException("performance.goals_closed", "The goals of this cycle can no longer change.");
        var known = await db.Set<Goal>().Where(g => g.CycleId == plan.CycleId && g.EmploymentId == plan.EmploymentId).ToListAsync(ct);
        foreach (var data in plan.Goals)
        {
            if (known.Find(g => g.Key == data.Id) is not { } goal)
                db.Add(goal = new Goal(plan.CycleId, plan.EmploymentId, data));
            (goal.Data, goal.IsDropped) = (data, false);
        }
        foreach (var goal in known.Where(g => plan.Goals.All(d => d.Id != g.Key)))
            goal.IsDropped = true;
        plan.State = PlanState.Agreed;
    }

    public async Task WithdrawnAsync(WorkflowRequestInfo request, CancellationToken ct) =>
        (await db.Set<GoalPlan>().SingleAsync(p => p.Id == request.SubjectId, ct)).State = PlanState.Draft;

    /// <summary>
    /// Puts the same goal into the plans of several people. Each of them gives it a weight beside their other goals and sends the plan for approval as always.
    /// Whose goals wait for approval, or who has too many, is passed over and named.
    /// </summary>
    public async Task<List<string>> GiveAsync(Guid cycleId, TeamGoalBody body, CancellationToken ct)
    {
        var ids = body.EmploymentIds.Distinct().ToList();
        if (ids.Count is 0 or > 200)
            throw new DomainException("performance.nobody", "Choose at least one person.");
        var cycle = await CycleAsync(cycleId, ct);
        var passed = new List<string>();
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        var given = new List<Guid>();
        foreach (var id in ids.Order())
        {
            var standing = await StandingAsync(id, ct);
            if (standing is not { IsManager: true } and not { IsHr: true, IsSelf: false })
                throw new NotFoundException("Employee");
            if (await PlanAsync(cycleId, id, ct) is not { Goals.Count: < 20 } plan)
            {
                passed.Add(standing.Employee.FullName);
                continue;
            }
            // Whoever is asked for the first change starts from what holds today.
            if (plan.Goals.Count == 0)
                plan.Goals = (await HeldAsync(cycleId, id, ct)).Select(g => g.Data).ToList();
            var above = (await AboveAsync(cycleId, standing.Employee.ManagerId, ct)).Select(g => g.Key).ToHashSet();
            (plan.Goals, plan.State) = ([.. plan.Goals, await CheckAsync(body.Goal, SortableId.Next(), above, ct)], PlanState.Draft);
            given.Add(id);
        }
        await notifications.SendAsync(new("GoalGiven", PerformanceModule.Text(body.Goal.Title), cycle.Name, $"/performance?tab=mine&cycle={cycleId}"), given, ct);
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return passed;
    }

    /// <summary>The plan, ready to be changed, or null while it waits for approval.</summary>
    private async Task<GoalPlan?> PlanAsync(Guid cycleId, Guid employmentId, CancellationToken ct)
    {
        await db.HoldAsync($"goals:{cycleId}:{employmentId}", ct);
        if ((await CycleAsync(cycleId, ct)).State != CycleState.Goals)
            throw new DomainException("performance.goals_closed", "The goals of this cycle can no longer change.");
        var plan = await db.Set<GoalPlan>().SingleOrDefaultAsync(p => p.CycleId == cycleId && p.EmploymentId == employmentId, ct);
        if (plan is null)
            db.Add(plan = new GoalPlan(cycleId, employmentId));
        else if (plan.State == PlanState.Submitted && (await workflow.StatusesAsync([plan.RequestId!.Value], ct))[plan.RequestId.Value] == RequestStatus.Pending)
            return null;
        return plan;
    }

    private async Task<GoalPlan> PrepareAsync(Guid cycleId, EmployeeInfo employee, List<GoalBody> wishes, CancellationToken ct)
    {
        var plan = await PlanAsync(cycleId, employee.Id, ct) ?? throw new ConflictException("The goals are waiting for approval. Withdraw the request to change them.");
        if (wishes.Count > 20)
            throw new DomainException("performance.goals", "The goals need weights that make 100 percent together, and there may not be too many.");
        var above = (await AboveAsync(cycleId, employee.ManagerId, ct)).Select(g => g.Key).ToHashSet();
        // Only an id that this plan gave out itself is kept.
        var own = plan.Goals.Select(g => g.Id).Concat((await HeldAsync(cycleId, employee.Id, ct)).Select(g => g.Key)).ToHashSet();
        var goals = new List<GoalData>();
        foreach (var wish in wishes)
            goals.Add(await CheckAsync(wish, wish.Id is { } id && own.Remove(id) ? id : SortableId.Next(), above, ct));
        (plan.Goals, plan.State) = (goals, PlanState.Draft);
        return plan;
    }

    private async Task<GoalData> CheckAsync(GoalBody b, Guid id, HashSet<Guid>? above, CancellationToken ct)
    {
        if (b.Weight is < 0 or > 100 || Math.Abs(b.Target) > 1_000_000_000_000 || Math.Abs(b.Start) > 1_000_000_000_000 || b.Target != Math.Round(b.Target, 2) || b.Start != Math.Round(b.Start, 2)
            || (b.Target != b.Start && b.LowerIsBetter != b.Target < b.Start))
            throw new DomainException("performance.goal", "Check the numbers: the target must lie in the direction that is better.");
        if (b.KpiId is { } kpi && !await db.Set<Kpi>().AnyAsync(k => k.Id == kpi, ct))
            throw new NotFoundException("Measure");
        if (b.ParentId is { } parent && above?.Contains(parent) != true)
            throw new NotFoundException("Goal");
        if (b.StartOn > b.Due || b.Steps?.Count > 20 || (b.Category is { } category && !Enum.IsDefined(category)) || !Enum.IsDefined(b.Priority))
            throw new DomainException("performance.goal_more", "Check the first day and the steps: at most 20 steps, and the goal cannot begin after it is due.");
        var steps = b.Steps?.Select(s => new GoalStep(PerformanceModule.Text(s.Id, 40), PerformanceModule.Text(s.Text), s.Due)).DistinctBy(s => s.Id).OrderBy(s => s.Due).ToList();
        return new(id, PerformanceModule.Text(b.Title), PerformanceModule.Long(b.Measure), b.KpiId, b.ParentId, PerformanceModule.Text(b.Unit, 30), b.LowerIsBetter, b.Start, b.Target, b.Weight, b.Due, b.Category, b.Priority, b.StartOn, steps is { Count: > 0 } ? steps : null);
    }

    /// <summary>The positions that usually follow on this one.</summary>
    public async Task<List<PositionInfo>> NextJobsAsync(Guid positionId, CancellationToken ct)
    {
        var next = await db.Set<CareerStep>().Where(s => s.FromId == positionId).Select(s => s.ToId).ToListAsync(ct);
        return (await positions.GetAsync(next, ct)).Values.Where(p => p.IsActive).OrderBy(p => p.GradeRank).ThenBy(p => p.Title).ToList();
    }

    internal void RequireHr() => user.RequireRole(Roles.HrAdmin, Roles.HrHead);
}
