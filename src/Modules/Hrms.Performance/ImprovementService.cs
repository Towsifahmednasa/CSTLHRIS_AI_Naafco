using System.Globalization;
using System.Text.Json;
using Hrms.Contracts;
using Hrms.Platform;
using Microsoft.EntityFrameworkCore;

namespace Hrms.Performance;

public sealed record ImprovementPayload(string Reason, string? Support, DateOnly From, DateOnly To, List<PlanStep> Steps);
public sealed record CloseBody(bool IsReached, string? Outcome);

public sealed class ImprovementService(HrmsDbContext db, ICurrentUser user, BusinessCalendar calendar, IWorkflowService workflow, INotifications notifications, IEmployeeDirectory employees, GoalService goals) : IApprovedChangeHandler
{
    public const string PlanType = "performance.improvement";
    private const string Page = "/performance?tab=improvement";

    public bool Handles(string transactionType) => transactionType == PlanType;
    public IReadOnlyList<WorkflowFact> Facts(string transactionType) => [new("days", true)];

    public async Task<(Guid Id, Guid RequestId)> AskAsync(ImprovementBody body, CancellationToken ct)
    {
        var employee = await LeadAsync(body.EmploymentId, ct);
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await db.HoldAsync($"improvement:{body.EmploymentId}", ct);
        var open = await db.Set<ImprovementPlan>().Where(p => p.EmploymentId == body.EmploymentId && (p.State == ImprovementState.Requested || p.State == ImprovementState.Running)).ToListAsync(ct);
        var statuses = await workflow.StatusesAsync(open.Select(p => p.RequestId).ToList(), ct);
        if (open.Any(p => p.State == ImprovementState.Running || statuses[p.RequestId] is RequestStatus.Pending or RequestStatus.Returned))
            throw new ConflictException("There is a plan for this person already.");
        var plan = new ImprovementPlan(body.EmploymentId);
        var submission = Prepare(plan, body, employee);
        db.Add(plan);
        plan.RequestId = await workflow.SubmitAsync(submission, ct);
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return (plan.Id, plan.RequestId);
    }

    public async Task AskAgainAsync(Guid id, ImprovementBody body, CancellationToken ct)
    {
        var plan = await FindAsync(id, ct);
        var employee = await LeadAsync(plan.EmploymentId, ct);
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await workflow.ResubmitAsync(plan.RequestId, Prepare(plan, body, employee), ct);
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
    }

    public Task TalkAsync(Guid id, string? text, CancellationToken ct) => ChangeAsync(id, plan =>
    {
        if (plan.Talks.Count >= 100)
            throw new DomainException("performance.plan", "Enter the reason, the days, and 1 to 20 steps that are due within them.");
        plan.Talks = [.. plan.Talks, new(calendar.Today, PerformanceModule.Text(text, 2000), user.DisplayName)];
    }, ct);

    public Task MarkStepAsync(Guid id, int step, bool isDone, CancellationToken ct) => ChangeAsync(id, plan =>
    {
        if (step < 0 || step >= plan.Steps.Count)
            throw new NotFoundException("Step");
        plan.Steps = plan.Steps.Select((s, i) => i == step ? s with { DoneOn = isDone ? calendar.Today : null } : s).ToList();
    }, ct);

    /// <summary>Records how it went. Nothing follows from it by itself.</summary>
    public Task CloseAsync(Guid id, CloseBody body, CancellationToken ct) => ChangeAsync(id, plan =>
        (plan.State, plan.Outcome) = (body.IsReached ? ImprovementState.Reached : ImprovementState.NotReached, PerformanceModule.Text(body.Outcome, 2000)), ct, "ImprovementClosed");

    public async Task ApplyAsync(WorkflowRequestInfo request, CancellationToken ct)
    {
        var plan = await db.Set<ImprovementPlan>().SingleAsync(p => p.Id == request.SubjectId, ct);
        plan.State = ImprovementState.Running;
        await notifications.SendAsync(new("ImprovementBegan", PlanType, (await employees.NamesAsync([plan.EmploymentId], ct))[plan.EmploymentId], Page), [plan.EmploymentId], ct);
    }

    public async Task WithdrawnAsync(WorkflowRequestInfo request, CancellationToken ct) =>
        (await db.Set<ImprovementPlan>().SingleAsync(p => p.Id == request.SubjectId, ct)).State = ImprovementState.Cancelled;

    private async Task ChangeAsync(Guid id, Action<ImprovementPlan> change, CancellationToken ct, string? news = null)
    {
        var plan = await FindAsync(id, ct);
        var employee = await LeadAsync(plan.EmploymentId, ct);
        if (plan.State != ImprovementState.Running)
            throw new ConflictException("This plan is not running.");
        change(plan);
        if (news is not null)
            await notifications.SendAsync(new(news, PlanType, employee.FullName, Page), [plan.EmploymentId], ct);
        await db.SaveChangesAsync(ct);
    }

    private async Task<ImprovementPlan> FindAsync(Guid id, CancellationToken ct) => await db.Set<ImprovementPlan>().SingleOrDefaultAsync(p => p.Id == id, ct) ?? throw new NotFoundException("Plan");

    private async Task<EmployeeInfo> LeadAsync(Guid employmentId, CancellationToken ct)
    {
        var standing = await goals.StandingAsync(employmentId, ct);
        return standing.IsSelf ? throw new ForbiddenException("Only the manager and HR can do this.") : standing.Employee;
    }

    private static WorkflowSubmission Prepare(ImprovementPlan plan, ImprovementBody body, EmployeeInfo employee)
    {
        plan.Set(body);
        var payload = new ImprovementPayload(plan.Reason, plan.Support, plan.From, plan.To, plan.Steps);
        return new(PlanType, employee.FullName, plan.Id, employee.Id, JsonSerializer.Serialize(payload, JsonSerializerOptions.Web), employee.ManagerId, null, DepartmentId: employee.DepartmentId,
            Facts: new Dictionary<string, string> { ["days"] = (plan.To.DayNumber - plan.From.DayNumber + 1).ToString(CultureInfo.InvariantCulture) });
    }
}
