using System.Text.Json.Serialization;
using Hrms.Platform;

namespace Hrms.Performance;

/// <summary>One step of a scale, such as 4 = "Above expectations".</summary>
public sealed record ScaleStep(int Value, string Name, string? NameBn);

/// <param name="Ratings">What a mark in a review means. 1 is the lowest.</param>
/// <param name="Levels">What a level of a skill means. 1 is the lowest.</param>
/// <param name="MinAnswers">From how many answers on the employee sees what colleagues wrote, so that nobody can be recognised.</param>
public sealed record PerformanceSettingsData(List<ScaleStep> Ratings, List<ScaleStep> Levels, int MinAnswers = 3, int MaxGoals = 10);

public sealed class PerformanceSettings(PerformanceSettingsData data) : TenantEntity
{
    private PerformanceSettings() : this(new([], [])) { }

    public PerformanceSettingsData Data { get; private set; } = data;

    public void Set(PerformanceSettingsData d)
    {
        // The marks that were given keep their meaning only while the scale keeps its length.
        if (d.Ratings.Count != Data.Ratings.Count || d.Levels.Count != Data.Levels.Count || Broken(d.Ratings) || Broken(d.Levels) || d.MinAnswers is < 2 or > 10 || d.MaxGoals is < 1 or > 20)
            throw new DomainException("performance.settings", "Name every step of both scales, and give 2 to 10 answers and 1 to 20 goals.");
        Data = d;
    }

    private static bool Broken(List<ScaleStep> steps) => steps.Where((s, i) => s.Value != i + 1 || string.IsNullOrWhiteSpace(s.Name) || s.Name.Length > 100 || s.NameBn?.Length > 100).Any();
}

/// <summary>A measure that goals can be made from.</summary>
/// <param name="Unit">What is counted, such as "%" or "BDT".</param>
public sealed record KpiRules(string Name, string? NameBn, string Unit, bool LowerIsBetter = false, string? About = null, bool IsActive = true);

public sealed class Kpi(string code, KpiRules rules) : TenantEntity
{
    private Kpi() : this("", null!) { }

    public string Code { get; private set; } = code;
    public KpiRules Rules { get; private set; } = rules;
    public void Set(KpiRules rules) => Rules = rules;
}

/// <param name="Group">A heading, such as "Leadership".</param>
/// <param name="InReviews">Whether everybody is marked on it in a review. What is not is only kept as a skill.</param>
public sealed record CompetencyRules(string Name, string? NameBn, string Group, string? GroupBn, string? About = null, string? AboutBn = null, bool InReviews = false, bool IsActive = true);

public sealed class Competency(string code, CompetencyRules rules) : TenantEntity
{
    private Competency() : this("", null!) { }

    public string Code { get; private set; } = code;
    public CompetencyRules Rules { get; private set; } = rules;
    public void Set(CompetencyRules rules) => Rules = rules;
}

/// <summary>The level that a job needs. Without a department or a grade it is for all of them; the more exact one wins.</summary>
public sealed class SkillNeed(Guid competencyId, Guid? departmentId, Guid? gradeId, int level) : TenantEntity
{
    public Guid CompetencyId { get; private set; } = competencyId;
    public Guid? DepartmentId { get; private set; } = departmentId;
    public Guid? GradeId { get; private set; } = gradeId;
    public int Level { get; private set; } = level;

    public static Dictionary<Guid, int> For(IEnumerable<SkillNeed> needs, Guid departmentId, Guid gradeId) => needs
        .Where(n => (n.DepartmentId ?? departmentId) == departmentId && (n.GradeId ?? gradeId) == gradeId).GroupBy(n => n.CompetencyId)
        .ToDictionary(g => g.Key, g => g.OrderByDescending(n => (n.DepartmentId is null ? 0 : 2) + (n.GradeId is null ? 0 : 1)).First().Level);
}

public enum SkillSource { Self, Manager }

/// <summary>A level somebody saw on a day. The newest one of the manager counts; the own one is shown beside it.</summary>
public sealed class SkillLevel(Guid employmentId, Guid competencyId, int level, SkillSource source, string? note, DateOnly on, string byName) : TenantEntity
{
    public Guid EmploymentId { get; private set; } = employmentId;
    public Guid CompetencyId { get; private set; } = competencyId;
    public int Level { get; private set; } = level;
    public SkillSource Source { get; private set; } = source;
    [Sensitive] public string? Note { get; private set; } = note;
    public DateOnly On { get; private set; } = on;
    public string ByName { get; private set; } = byName;
}

public enum LearningWay { Training, OnTheJob, Mentor, Reading, Other }

public sealed record DevelopmentBody(Guid? CompetencyId, string? What, LearningWay Way, DateOnly Due, string? Note);

public sealed class DevelopmentStep(Guid employmentId) : TenantEntity
{
    public Guid EmploymentId { get; private set; } = employmentId;
    public Guid? CompetencyId { get; private set; }
    public string What { get; private set; } = "";
    public LearningWay Way { get; private set; }
    public DateOnly Due { get; private set; }
    public string? Note { get; private set; }
    public DateOnly? DoneOn { get; internal set; }

    public void Set(DevelopmentBody b) => (CompetencyId, What, Way, Due, Note) = (b.CompetencyId, PerformanceModule.Text(b.What), b.Way, b.Due, PerformanceModule.Long(b.Note));
}

/// <summary>A usual next job.</summary>
public sealed class CareerStep(Guid fromId, Guid toId) : TenantEntity
{
    public Guid FromId { get; private set; } = fromId;
    public Guid ToId { get; private set; } = toId;
}

[JsonConverter(typeof(JsonStringEnumConverter<Readiness>))]
public enum Readiness { Now, InAYear, Later }

public enum LossRisk { Low, Medium, High }

public sealed record Successor(Guid EmploymentId, Readiness Readiness, string? Note);

/// <summary>Who could follow in a key job. Only HR reads this.</summary>
public sealed class SuccessionPlan(Guid positionId) : TenantEntity
{
    public Guid PositionId { get; private set; } = positionId;
    public LossRisk Risk { get; private set; }
    [Sensitive] public List<Successor> Successors { get; private set; } = [];

    public void Set(LossRisk risk, List<Successor> successors) => (Risk, Successors) = (risk, successors);
}

/// <summary>Goals are agreed and followed; then reviews are written; then HR compares them; then the results are approved and everybody reads theirs.</summary>
public enum CycleState { Goals, Reviews, Calibration, Submitted, Closed }

/// <param name="GoalWeight">How many percent of the result come from the goals. The rest comes from the competencies.</param>
public sealed record CycleBody(string? Name, DateOnly From, DateOnly To, DateOnly SelfDue, DateOnly ManagerDue, int GoalWeight);

public sealed class Cycle : TenantEntity
{
    public string Name { get; private set; } = "";
    public DateOnly From { get; private set; }
    public DateOnly To { get; private set; }
    public DateOnly SelfDue { get; private set; }
    public DateOnly ManagerDue { get; private set; }
    public int GoalWeight { get; private set; }
    public CycleState State { get; internal set; }
    public Guid? RequestId { get; internal set; }
    public DateOnly? RemindedOn { get; internal set; }
    public byte[] RowVersion { get; private set; } = [];

    public void Set(CycleBody b)
    {
        if (b.To <= b.From || b.To.DayNumber - b.From.DayNumber > 800 || b.SelfDue < b.From || b.ManagerDue < b.SelfDue || b.GoalWeight is < 0 or > 100)
            throw new DomainException("performance.cycle", "Give a name, a first and a last day, a day for the own review and one not before it for the manager, and a weight of 0 to 100.");
        if (State != CycleState.Goals && b.GoalWeight != GoalWeight)
            throw new DomainException("performance.weight", "The weight cannot change once the reviews have begun.");
        (Name, From, To, SelfDue, ManagerDue, GoalWeight) = (PerformanceModule.Text(b.Name), b.From, b.To, b.SelfDue, b.ManagerDue, b.GoalWeight);
    }
}

public enum GoalCategory { Business, Quality, People, Development, Other }
public enum GoalPriority { Normal, High, Low }
public enum GoalHealth { OnTrack, AtRisk, Behind }

/// <summary>Something to finish on the way to the goal.</summary>
public sealed record GoalStep(string Id, string Text, DateOnly Due);

/// <param name="Id">Stays the same when the plan is agreed on anew, so that the progress stays with the goal.</param>
/// <param name="ParentId">The goal of the company or of the manager that this one serves.</param>
/// <param name="Weight">In percent of all goals of the person.</param>
public sealed record GoalData(
    Guid Id, string Title, string? Measure, Guid? KpiId, Guid? ParentId, string Unit, bool LowerIsBetter, decimal Start, decimal Target, int Weight, DateOnly Due,
    GoalCategory? Category = null, GoalPriority Priority = GoalPriority.Normal, DateOnly? StartOn = null, List<GoalStep>? Steps = null);

public enum PlanState { Draft, Submitted, Agreed }

/// <summary>What one person means to reach in one cycle: the goals as they are being written or wait for approval.</summary>
public sealed class GoalPlan(Guid cycleId, Guid employmentId) : TenantEntity
{
    public Guid CycleId { get; private set; } = cycleId;
    public Guid EmploymentId { get; private set; } = employmentId;
    public List<GoalData> Goals { get; internal set; } = [];
    public PlanState State { get; internal set; }
    public Guid? RequestId { get; internal set; }
    public byte[] RowVersion { get; private set; } = [];
}

/// <summary>A goal that holds. Without an employee it is one of the company.</summary>
public sealed class Goal : TenantEntity
{
    private Goal() { }
    public Goal(Guid cycleId, Guid? employmentId, GoalData data) => (CycleId, EmploymentId, Key, Actual) = (cycleId, employmentId, data.Id, data.Start);

    public Guid CycleId { get; private set; }
    public Guid? EmploymentId { get; private set; }
    /// <summary>The id of the goal in its plan. Others point at this one.</summary>
    public Guid Key { get; private set; }
    public GoalData Data { get; internal set; } = null!;
    public decimal Actual { get; internal set; }
    public DateOnly? UpdatedOn { get; internal set; }
    /// <summary>How the person who reported last sees it. Null until somebody said so.</summary>
    public GoalHealth? Health { get; internal set; }
    public List<string> DoneSteps { get; internal set; } = [];
    public bool IsDropped { get; internal set; }

    /// <summary>How much of the way from the start to the target is done, in percent. More than all of it is possible.</summary>
    public int Progress => ProgressOf(Data, Actual);

    public static int ProgressOf(GoalData d, decimal actual) => d.Target == d.Start
        ? (d.LowerIsBetter ? actual <= d.Target : actual >= d.Target) ? 100 : 0
        : (int)Math.Clamp(Math.Round((actual - d.Start) / (d.Target - d.Start) * 100, MidpointRounding.AwayFromZero), 0, 999);
}

public sealed class GoalUpdate(Guid goalId, decimal value, string? note, DateOnly on, string byName) : TenantEntity
{
    public Guid GoalId { get; private set; } = goalId;
    public decimal Value { get; private set; } = value;
    public string? Note { get; private set; } = note;
    public DateOnly On { get; private set; } = on;
    public string ByName { get; private set; } = byName;
}

/// <param name="Of">The key of a goal, or a competency.</param>
public sealed record Mark(Guid Of, int Value, string? Note);

public sealed record ReviewText(List<Mark> Goals, List<Mark> Competencies, string? Strengths, string? Improve, string? Comment);

public enum ReviewState { Open, Written, Shared, Read }

public sealed class Review(Guid cycleId, Guid employmentId, Guid? reviewerId) : TenantEntity
{
    public Guid CycleId { get; private set; } = cycleId;
    public Guid EmploymentId { get; private set; } = employmentId;
    /// <summary>The manager when the reviews began. HR can name another one.</summary>
    public Guid? ReviewerId { get; internal set; } = reviewerId;
    public ReviewState State { get; internal set; }
    [Sensitive] public ReviewText Self { get; internal set; } = Empty;
    public DateTimeOffset? SelfAt { get; internal set; }
    [Sensitive] public ReviewText Manager { get; internal set; } = Empty;
    public DateTimeOffset? ManagerAt { get; internal set; }
    /// <summary>Worked out from the marks of the manager and the weights.</summary>
    [Sensitive] public decimal? Score { get; internal set; }
    /// <summary>The rating that counts. HR may change it when the reviews are compared, and must say why.</summary>
    [Sensitive] public int? Final { get; internal set; }
    [Sensitive] public string? FinalNote { get; internal set; }
    [Sensitive] public string? Answer { get; internal set; }
    public DateTimeOffset? ReadAt { get; internal set; }
    public byte[] RowVersion { get; private set; } = [];

    public static ReviewText Empty => new([], [], null, null, null);

    /// <summary>The goals by their weight, the competencies evenly, and both by the weight of the cycle. When one of them has no marks the other counts alone.</summary>
    public static decimal? Work(ReviewText text, IReadOnlyDictionary<Guid, int> weights, int goalWeight)
    {
        var goals = text.Goals.Where(m => weights.GetValueOrDefault(m.Of) > 0).ToList();
        decimal? byGoals = goals.Count == 0 ? null : goals.Sum(m => (decimal)m.Value * weights[m.Of]) / goals.Sum(m => weights[m.Of]);
        decimal? bySkills = text.Competencies.Count == 0 ? null : text.Competencies.Average(m => (decimal)m.Value);
        var score = (byGoals, bySkills) switch
        {
            (null, _) => bySkills,
            (_, null) => byGoals,
            _ => (byGoals * goalWeight + bySkills * (100 - goalWeight)) / 100,
        };
        return score is { } s ? Math.Round(s, 2, MidpointRounding.AwayFromZero) : null;
    }
}

public enum GiverRelation { Colleague, Report }
public enum FeedbackState { Proposed, Asked, Given, Declined }

/// <summary>What a colleague is asked to say. HR and the reviewer see the names, the employee never does.</summary>
public sealed class Feedback(Guid reviewId, Guid giverId, GiverRelation relation, FeedbackState state) : TenantEntity
{
    public Guid ReviewId { get; private set; } = reviewId;
    public Guid GiverId { get; private set; } = giverId;
    public GiverRelation Relation { get; private set; } = relation;
    public FeedbackState State { get; internal set; } = state;
    [Sensitive] public ReviewText Text { get; internal set; } = Review.Empty;
}

public sealed record PlanStep(string What, string Measure, DateOnly Due, DateOnly? DoneOn = null);
public sealed record PlanTalk(DateOnly On, string Text, string ByName);

public enum ImprovementState { Requested, Running, Reached, NotReached, Cancelled }

/// <summary>Help for somebody whose work is not good enough: what must change, by when, and the talks about it. What follows from the outcome is decided by people, elsewhere.</summary>
public sealed class ImprovementPlan(Guid employmentId) : TenantEntity
{
    public Guid EmploymentId { get; private set; } = employmentId;
    [Sensitive] public string Reason { get; private set; } = "";
    [Sensitive] public string? Support { get; private set; }
    public DateOnly From { get; private set; }
    public DateOnly To { get; private set; }
    [Sensitive] public List<PlanStep> Steps { get; internal set; } = [];
    [Sensitive] public List<PlanTalk> Talks { get; internal set; } = [];
    public ImprovementState State { get; internal set; }
    [Sensitive] public string? Outcome { get; internal set; }
    public Guid RequestId { get; internal set; }
    public byte[] RowVersion { get; private set; } = [];

    public void Set(ImprovementBody b)
    {
        var steps = b.Steps ?? [];
        if (b.To <= b.From || b.To.DayNumber - b.From.DayNumber > 366 || PerformanceModule.Long(b.Reason) is not { } reason || steps.Count is 0 or > 20 || steps.Any(s => s.Due < b.From || s.Due > b.To))
            throw new DomainException("performance.plan", "Enter the reason, the days, and 1 to 20 steps that are due within them.");
        (Reason, Support, From, To, Steps) = (reason, PerformanceModule.Long(b.Support), b.From, b.To,
            steps.Select(s => new PlanStep(PerformanceModule.Text(s.What, 500), PerformanceModule.Text(s.Measure, 500), s.Due)).ToList());
    }
}

public sealed record ImprovementBody(Guid EmploymentId, string? Reason, string? Support, DateOnly From, DateOnly To, List<PlanStep>? Steps);
