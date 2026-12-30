using Hrms.Contracts;
using Hrms.Platform;
using Hrms.Workflow;

namespace Hrms.UnitTests;

public class RouteTests
{
    private static readonly Guid Subject = Guid.NewGuid(), Boss = Guid.NewGuid(), NewBoss = Guid.NewGuid();

    private static readonly StepRule[] Transfer =
        [new(ApproverKind.CurrentManager), new(ApproverKind.NewManager), new(ApproverKind.Role, Roles.HrAdmin)];

    private static WorkflowSubmission Submission(Guid? current, Guid? next) => new("employee.transfer", "x", Subject, Subject, "{}", current, next);

    private static List<WorkflowTask> Build(IReadOnlyList<StepRule> steps, Guid? requester, WorkflowSubmission submission) => Route.Build(steps,
        steps.Select(s => s.Kind switch
        {
            ApproverKind.CurrentManager => submission.CurrentManagerId, ApproverKind.NewManager => submission.NewManagerId, _ => s.TargetId,
        }).ToList(), requester, submission);

    [Fact]
    public void Each_step_gets_its_own_approver()
    {
        var tasks = Build(Transfer, null, Submission(Boss, NewBoss));
        Assert.Equal([Boss, NewBoss, null], tasks.Select(t => t.ApproverEmploymentId));
        Assert.All(tasks, t => Assert.Equal(TaskState.Waiting, t.State));
    }

    [Fact]
    public void The_same_approver_twice_in_a_row_decides_once()
    {
        var tasks = Build(Transfer, null, Submission(Boss, Boss));
        Assert.Equal([TaskState.Skipped, TaskState.Waiting, TaskState.Waiting], tasks.Select(t => t.State));
    }

    [Fact]
    public void A_missing_manager_is_replaced_by_HR()
    {
        var tasks = Build([new(ApproverKind.CurrentManager)], null, Submission(null, null));
        Assert.Equal(Roles.HrAdmin, Assert.Single(tasks).ApproverRole);
    }

    [Fact]
    public void The_employee_never_approves_their_own_change()
    {
        var tasks = Build([new(ApproverKind.NewManager)], null, Submission(null, Subject));
        Assert.Equal(Roles.HrAdmin, Assert.Single(tasks).ApproverRole);
    }

    [Fact]
    public void Somebody_other_than_the_requester_always_decides()
    {
        var tasks = Build([new(ApproverKind.CurrentManager)], Boss, Submission(Boss, null));
        Assert.Equal(Roles.HrAdmin, Assert.Single(tasks, t => t.State == TaskState.Waiting).ApproverRole);
    }

    [Fact]
    public void A_role_nobody_else_holds_is_passed_over_only_when_another_step_decides()
    {
        var two = Build([new(ApproverKind.Role, Roles.HrHead), new(ApproverKind.Role, Roles.Management)], null, Submission(null, null));
        Route.PassOver(two, new HashSet<string> { Roles.HrHead });
        Assert.Equal([TaskState.Skipped, TaskState.Waiting], two.Select(t => t.State));
        var one = Build([new(ApproverKind.Role, Roles.HrHead)], null, Submission(null, null));
        Route.PassOver(one, new HashSet<string> { Roles.HrHead });
        Assert.Equal(TaskState.Waiting, Assert.Single(one).State);
    }

    [Fact]
    public void A_role_step_needs_a_known_role() =>
        Assert.Throws<DomainException>(() => new WorkflowDefinition("x", 1, [new(ApproverKind.Role, "Nobody")]));

    [Fact]
    public void Steps_at_the_same_time_share_their_place_and_a_person_decides_only_once()
    {
        var tasks = Build([new(ApproverKind.CurrentManager), new(ApproverKind.NewManager, WithPrevious: true), new(ApproverKind.Role, Roles.HrHead)], null, Submission(Boss, NewBoss));
        Assert.Equal([1, 1, 2], tasks.Select(t => t.Order));
        tasks = Build([new(ApproverKind.CurrentManager), new(ApproverKind.NewManager, WithPrevious: true)], null, Submission(Boss, Boss));
        Assert.Equal([TaskState.Skipped, TaskState.Waiting], tasks.Select(t => t.State));
    }

    [Theory]
    [InlineData("49999.99", 1)]
    [InlineData("50000", 2)]
    [InlineData(null, 2)] // not known, so nobody is left out
    public void A_condition_adds_a_step_only_when_it_is_true(string? salary, int count)
    {
        var submission = Submission(Boss, null) with { Facts = salary is null ? null : new Dictionary<string, string> { ["salary"] = salary } };
        var tasks = Build([new(ApproverKind.CurrentManager), new(ApproverKind.Role, Roles.Management, Condition: new("salary", Comparison.AtLeast, "50000"))], null, submission);
        Assert.Equal(count, tasks.Count);
    }

    [Fact]
    public void HR_decides_when_no_step_applies() => Assert.Equal(Roles.HrAdmin, Assert.Single(Build(
        [new(ApproverKind.Role, Roles.Management, Condition: new("seats", Comparison.AtLeast, "5"))], null,
        Submission(null, null) with { Facts = new Dictionary<string, string> { ["seats"] = "1" } })).ApproverRole);

    [Fact]
    public void A_reminder_comes_before_the_step_goes_on() => Assert.Throws<DomainException>(() =>
        new WorkflowDefinition("x", 1, [new(ApproverKind.CurrentManager, RemindAfterDays: 5, EscalateAfterDays: 5, EscalateTo: Roles.HrHead)]));
}
