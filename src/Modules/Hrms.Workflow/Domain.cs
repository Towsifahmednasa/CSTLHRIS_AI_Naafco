using System.Globalization;
using Hrms.Platform;

namespace Hrms.Workflow;

public enum ApproverKind { CurrentManager, NewManager, Role, DepartmentHead, Position, Person }

public enum Comparison { AtLeast, Below, Is, IsNot }

/// <summary>The step is needed only when this is true of the request.</summary>
public sealed record StepCondition(string Fact, Comparison Comparison, string Value)
{
    public bool IsTrue(IReadOnlyDictionary<string, string>? facts)
    {
        // A fact that is not known never lets a step disappear.
        if (facts?.GetValueOrDefault(Fact) is not { } actual)
            return true;
        return Comparison switch
        {
            Comparison.Is => actual == Value,
            Comparison.IsNot => actual != Value,
            Comparison.AtLeast => Number(actual) >= Number(Value),
            _ => Number(actual) < Number(Value),
        };
    }

    internal static bool IsNumber(string? text) => decimal.TryParse(text, NumberStyles.Number, CultureInfo.InvariantCulture, out _);

    private static decimal Number(string text) => decimal.Parse(text, NumberStyles.Number, CultureInfo.InvariantCulture);
}

/// <param name="TargetId">The position or the employee, when the step names one.</param>
/// <param name="WithPrevious">Decided at the same time as the step before. All of them must approve.</param>
/// <param name="RemindAfterDays">Calendar days until the approver is reminded.</param>
/// <param name="EscalateAfterDays">Calendar days until the step goes on to the role in EscalateTo.</param>
public sealed record StepRule(
    ApproverKind Kind, string? Role = null, Guid? TargetId = null, bool WithPrevious = false, StepCondition? Condition = null,
    int? RemindAfterDays = null, int? EscalateAfterDays = null, string? EscalateTo = null);

/// <summary>
/// The approval steps of one kind of transaction. A definition never changes after it is saved:
/// a change makes the next version, and requests already running keep the version they started with.
/// </summary>
public sealed class WorkflowDefinition : TenantEntity
{
    private WorkflowDefinition() { }

    public WorkflowDefinition(string transactionType, int version, IReadOnlyList<StepRule> steps)
    {
        if (steps.Count is 0 or > 10)
            throw new DomainException("workflow.steps", "A workflow needs 1 to 10 steps.");
        if (steps.Any(s => (s.Kind == ApproverKind.Role) != (s.Role is not null) || (s.Role is { } role && !Roles.All.Contains(role))))
            throw new DomainException("workflow.role", "A role step needs a known role, and only a role step has one.");
        if (steps.Any(s => (s.Kind is ApproverKind.Position or ApproverKind.Person) != (s.TargetId is not null)))
            throw new DomainException("workflow.target", "Choose the position or the employee of the step.");
        if (steps[0].WithPrevious)
            throw new DomainException("workflow.first", "The first step has no step before it.");
        if (steps.Any(s => s.RemindAfterDays is < 1 or > 90 || s.EscalateAfterDays is < 1 or > 90 || (s.EscalateAfterDays is null) != (s.EscalateTo is null)
                || (s.EscalateTo is { } next && !Roles.All.Contains(next)) || s.RemindAfterDays >= s.EscalateAfterDays))
            throw new DomainException("workflow.days", "Give 1 to 90 days, and a reminder before the step goes on to somebody else.");
        (TransactionType, Version, Steps) = (transactionType, version, steps.ToList());
    }

    public string TransactionType { get; private set; } = "";
    public int Version { get; private set; }
    public bool IsActive { get; private set; } = true;
    public List<StepRule> Steps { get; private set; } = [];

    public void Retire() => IsActive = false;
}

public enum TaskState { Waiting, Active, Approved, Returned, Rejected, Skipped }

public enum Decision { Approve, Return, Reject }

