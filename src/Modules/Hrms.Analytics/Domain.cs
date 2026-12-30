using Hrms.Platform;

namespace Hrms.Analytics;

/// <param name="SmallestGroup">What one person earns, or who they are, must not show through a number. Groups with fewer people are hidden.</param>
/// <param name="ShowsDiversity">Women and men, and age. Off until the customer has decided that they may and want to look at it.</param>
public sealed record AnalyticsSettingsData(int SmallestGroup = 5, bool ShowsDiversity = false);

/// <summary>One row for each customer.</summary>
public sealed class AnalyticsSettings : TenantEntity
{
    public AnalyticsSettingsData Data { get; private set; } = new();

    public void Set(AnalyticsSettingsData d) => Data = d.SmallestGroup is >= 3 and <= 50 ? d : throw new DomainException("analytics.settings", "The smallest group has 3 to 50 people.");
}

/// <summary>What somebody assumes about the coming months.</summary>
/// <param name="JoinersPerMonth">People who join in a month.</param>
/// <param name="LeaversPercent">How many of a hundred leave in a year.</param>
/// <param name="RaisePercent">By how much salaries rise, once.</param>
/// <param name="RaiseInMonth">In which of the coming months, counted from 1.</param>
public sealed record ScenarioInput(Guid? UnitId, int Months, decimal JoinersPerMonth, decimal LeaversPercent, decimal RaisePercent, int RaiseInMonth)
{
    public ScenarioInput Checked() => Months is >= 3 and <= 36 && JoinersPerMonth is >= 0 and <= 10_000 && LeaversPercent is >= 0 and <= 95 && RaisePercent is >= -50 and <= 100 && RaiseInMonth is >= 1 and <= 36
        ? this : throw new DomainException("analytics.scenario", "One of the numbers is outside what is possible.");
}

/// <summary>Assumptions that somebody kept, to look at them again. The figures are worked out anew each time.</summary>
public sealed class Scenario(string name, ScenarioInput input, string byUserId, string byName, DateTimeOffset at) : TenantEntity
{
    public string Name { get; private set; } = name;
    public ScenarioInput Input { get; private set; } = input;
    public string ByUserId { get; private set; } = byUserId;
    public string ByName { get; private set; } = byName;
    public DateTimeOffset At { get; private set; } = at;
}

public enum Section { Workforce, Time, Cost, Hiring, Training, Diversity }

public enum Every { Month, Quarter, Year }

/// <param name="Span">How many whole months before the day it is made the report looks at.</param>
/// <param name="UserIds">Accounts that get it.</param>
/// <param name="EmploymentIds">Employees that get it. Pay and diversity are cut for those who may not see them.</param>
public sealed record PlanData(string Name, Guid? UnitId, List<Section> Sections, Every Every, int Span, List<string> UserIds, List<Guid> EmploymentIds, bool IsActive = true)
{
    public PlanData Checked()
    {
        if (Sections is not { Count: > 0 } || !Sections.All(Enum.IsDefined) || !Enum.IsDefined(Every) || Span is not (1 or 3 or 6 or 12))
            throw new DomainException("analytics.plan", "Choose what the report shows and how often it is made.");
        if ((UserIds?.Count ?? 0) + (EmploymentIds?.Count ?? 0) is 0 or > 100)
            throw new DomainException("analytics.readers", "Choose 1 to 100 people who get the report.");
        return this with { Name = Words.Text(Name, 100), Sections = Sections.Distinct().Order().ToList(), UserIds = UserIds?.Distinct().ToList() ?? [], EmploymentIds = EmploymentIds?.Distinct().ToList() ?? [] };
    }
}

/// <summary>A report that is made by the clock.</summary>
public sealed class ReportPlan(PlanData data, DateOnly nextOn, string byName) : TenantEntity
{
    private ReportPlan() : this(null!, default, "") { }

    public PlanData Data { get; private set; } = data;
    public DateOnly NextOn { get; private set; } = Checked(nextOn);
    public string ByName { get; private set; } = byName;

    public void Set(PlanData data, DateOnly nextOn) => (Data, NextOn) = (data, Checked(nextOn));

    /// <summary>To the first turn after today, however many were missed.</summary>
    public void MoveOn(DateOnly today)
    {
        var step = Data.Every switch { Every.Month => 1, Every.Quarter => 3, _ => 12 };
        while (NextOn <= today)
            NextOn = NextOn.AddMonths(step);
    }

    private static DateOnly Checked(DateOnly day) => day.Day <= 28 ? day : throw new DomainException("analytics.day", "Choose a day up to the 28th, which every month has.");
}

/// <summary>A report as it stood on the day it was made. What a reader may not see is cut each time it is opened.</summary>
public sealed class ReportRun(Guid planId, string name, List<Section> sections, List<string> userIds, List<Guid> employmentIds, Result data, DateTimeOffset at) : TenantEntity, INotAudited
{
    private ReportRun() : this(default, "", null!, null!, null!, null!, default) { }

    public Guid PlanId { get; private set; } = planId;
    public string Name { get; private set; } = name;
    public List<Section> Sections { get; private set; } = sections;

    /// <summary>Who got it. A later change of the plan does not open old reports to new readers.</summary>
    public List<string> UserIds { get; private set; } = userIds;
    public List<Guid> EmploymentIds { get; private set; } = employmentIds;
    [Sensitive] public Result Data { get; private set; } = data;
    public DateTimeOffset At { get; private set; } = at;
}
