namespace Hrms.Contracts;

// What analytics asks of the other modules: plain figures about everybody. Analytics itself decides who may see what.

/// <summary>The job somebody held from one day to another. A change of job, or of manager, begins a new row.</summary>
public sealed record JobFigure(DateOnly From, DateOnly? To, Guid PositionId, Guid? ManagerId);

/// <param name="ContractType">The kind of contract in force today, or the last one.</param>
/// <param name="LeavingCode">Why they left or will leave, or null while no last day is known.</param>
public sealed record PersonFigure(Guid Id, DateOnly HireDate, DateOnly? LastDay, string? LeavingCode, string? ContractType, string? Gender, DateOnly? BornOn, IReadOnlyList<JobFigure> Jobs);

/// <summary>Provided by Employees.</summary>
public interface IWorkforceFigures
{
    /// <summary>Everybody who was, is or will be employed on some day from then on, whatever the caller may see.</summary>
    Task<IReadOnlyList<PersonFigure>> SinceAsync(DateOnly from, CancellationToken ct);

    /// <summary>The names of the reasons for leaving, by code, in the language of the caller.</summary>
    Task<IReadOnlyDictionary<string, string>> LeavingReasonsAsync(CancellationToken ct);
}

/// <param name="WorkDays">Days on which the person had to work.</param>
public sealed record AttendanceFigure(Guid EmploymentId, DateOnly Month, decimal WorkDays, decimal Absent, int LateDays, int OvertimeMinutes);

/// <summary>Leave that began in the month.</summary>
public sealed record LeaveFigure(Guid EmploymentId, DateOnly Month, Guid TypeId, decimal Days);

/// <summary>Provided by Time.</summary>
public interface ITimeFigures
{
    /// <summary>Of closed months only, because the others still change.</summary>
    Task<IReadOnlyList<AttendanceFigure>> AttendanceAsync(DateOnly from, DateOnly to, CancellationToken ct);

    Task<IReadOnlyList<LeaveFigure>> LeaveAsync(DateOnly from, DateOnly to, CancellationToken ct);
    Task<IReadOnlyList<Choice>> LeaveTypesAsync(CancellationToken ct);
}

/// <param name="Gross">What the person earned in the month.</param>
/// <param name="Employer">What the company pays on top.</param>
public sealed record CostFigure(Guid EmploymentId, DateOnly Month, decimal Gross, decimal Employer);

/// <summary>Provided by Payroll.</summary>
public interface ICostFigures
{
    /// <summary>Of approved and paid months only.</summary>
    Task<IReadOnlyList<CostFigure>> CostsAsync(DateOnly from, DateOnly to, CancellationToken ct);
}

/// <param name="Reached">Every step that the application has reached.</param>
public sealed record ApplicationFigure(Guid PositionId, string Channel, DateOnly AppliedOn, DateOnly? HiredOn, DateOnly? OpenedOn, IReadOnlyList<string> Reached);

public sealed record OpenJobFigure(Guid PositionId, int Seats, DateOnly NeededBy);

/// <summary>Provided by Recruitment.</summary>
public interface IHiringFigures
{
    /// <summary>Applications that came in, or ended with a hire, between the two days.</summary>
    Task<IReadOnlyList<ApplicationFigure>> ApplicationsAsync(DateOnly from, DateOnly to, CancellationToken ct);

    Task<IReadOnlyList<OpenJobFigure>> OpenJobsAsync(CancellationToken ct);
}

public sealed record TrainingFigure(Guid EmploymentId, bool IsMandatory, bool IsDone, bool IsLate);

/// <summary>Provided by Learning.</summary>
public interface ITrainingFigures
{
    /// <summary>What people have been given and stands today. A training whose proof has run out is not done.</summary>
    Task<IReadOnlyList<TrainingFigure>> StateAsync(CancellationToken ct);
}

/// <param name="Score">Percent of the answers that agree. Nothing where too few people answered.</param>
public sealed record SurveyFigure(Guid Id, string Title, string Kind, DateOnly ClosedOn, int Invited, int Answered, int? Score);

/// <summary>Provided by Engagement.</summary>
public interface ISurveyFigures
{
    /// <summary>Surveys of the company that closed between the two days, oldest first.</summary>
    Task<IReadOnlyList<SurveyFigure>> ClosedAsync(DateOnly from, DateOnly to, CancellationToken ct);
}
