using Hrms.Contracts;

namespace Hrms.Analytics;

/// <summary>One part of a whole. Id for what has a name in another module, otherwise the key of a text.</summary>
public sealed record Part(Guid? Id, string? Key, decimal Value);

/// <param name="Paid">How many people the cost is of.</param>
public sealed record MonthRow(DateOnly Month, int Headcount, int Joined, int Left, decimal? AbsentPercent, decimal? OvertimeHours, decimal LeaveDays, decimal? Cost, int Paid);

/// <param name="Seats">Approved by the organisation, whether taken or not.</param>
public sealed record UnitRow(Guid UnitId, int Headcount, int Seats, int Joined, int Left, decimal? Turnover, decimal? AbsentPercent, decimal? OvertimeHours, decimal? Cost, int Paid, decimal? TrainedPercent);

/// <param name="Turnover">Those who left for every hundred employed, as if the period were a year.</param>
/// <param name="LeftEarly">Of those who left, how many had been there for less than a year.</param>
/// <param name="CostPerHead">In one month.</param>
public sealed record Totals(int Headcount, int Seats, int Joined, int Left, int LeftEarly, decimal? Turnover, decimal? AbsentPercent, decimal? LateDays, decimal? OvertimeHours, decimal LeaveDays, decimal? Cost, decimal? CostPerHead, int Paid);

public sealed record Hiring(IReadOnlyList<Part> Funnel, IReadOnlyList<Part> Channels, IReadOnlyList<Part> HiredBy, decimal? DaysToHire, decimal? DaysToFill, int OpenJobs, int OpenSeats, int LateJobs);
public sealed record Training(int Given, int Done, int Late, decimal? Percent);

/// <param name="AttendanceMonths">Of how many months the attendance is closed.</param>
/// <param name="CostMonths">Of how many months the payroll is approved.</param>
public sealed record Result(DateOnly From, DateOnly To, Guid? UnitId, Totals Now, Totals Before, IReadOnlyList<MonthRow> Months, IReadOnlyList<UnitRow> Units, IReadOnlyList<Part> Grades, IReadOnlyList<Part> Contracts,
    IReadOnlyList<Part> Service, IReadOnlyList<Part> Reasons, IReadOnlyList<Part> LeaveTypes, IReadOnlyList<Part> Genders, IReadOnlyList<Part> Ages, Hiring? Hiring, Training Training, int AttendanceMonths, int CostMonths);

public sealed record Sources(IReadOnlyList<PersonFigure> People, IReadOnlyDictionary<Guid, PositionInfo> Positions, IReadOnlyList<AttendanceFigure> Attendance, IReadOnlyList<LeaveFigure> Leave,
    IReadOnlyList<CostFigure> Costs, IReadOnlyList<ApplicationFigure>? Applications, IReadOnlyList<OpenJobFigure>? OpenJobs, IReadOnlyList<TrainingFigure> Trainings);

/// <summary>Turns figures about single people into figures about groups. It knows no database and no caller.</summary>
/// <param name="units">Only these departments, or all.</param>
/// <param name="members">Only these people, or all.</param>
public sealed class Calculator(Sources sources, IReadOnlySet<Guid>? units, IReadOnlySet<Guid>? members, DateOnly today)
{
    private readonly Dictionary<Guid, PersonFigure> _people = sources.People.Where(p => members?.Contains(p.Id) != false).ToDictionary(p => p.Id);
    private readonly Dictionary<DateOnly, Dictionary<Guid, JobFigure>> _days = [];

    /// <param name="from">The first day of a month.</param>
    /// <param name="to">The last day of a month. Of the running month only what has happened counts.</param>
    public Result Work(DateOnly from, DateOnly to, Guid? unitId)
    {
        var months = Months(from, to).Select(Month).ToList();
        var span = months.Count;
        var here = On(Min(to, today));
        var left = Left(from, to);
        var training = sources.Trainings.Where(t => t.IsMandatory && here.ContainsKey(t.EmploymentId)).ToList();
        return new(from, to, unitId, Total(from, to), Total(from.AddMonths(-span), from.AddDays(-1)), months, Units(from, to, here, training),
            here.Values.GroupBy(j => Position(j).GradeId).OrderBy(g => Position(g.First()).GradeRank).Select(g => new Part(g.Key, null, g.Count())).ToList(),
            By(here.Keys, p => p.ContractType ?? "None"), Ordered(["UnderOne", "OneToThree", "ThreeToFive", "FiveToTen", "OverTen"], here.Keys, p => ServiceBand(p.HireDate, Min(to, today))),
            By(left.Select(l => l.Id), p => p.LeavingCode ?? "None"),
            sources.Leave.Where(l => In(l.Month, from, to) && Belongs(l.EmploymentId, l.Month)).GroupBy(l => l.TypeId).Select(g => new Part(g.Key, null, g.Sum(l => l.Days))).OrderByDescending(p => p.Value).ToList(),
            By(here.Keys, p => p.Gender ?? "NotGiven"), Ordered(["Under25", "To34", "To44", "To54", "From55", "NotGiven"], here.Keys, p => AgeBand(p.BornOn, Min(to, today))),
            Hire(from, to), Trained(training), months.Count(m => m.AbsentPercent is not null), months.Count(m => m.Cost is not null));
    }

    public static IEnumerable<DateOnly> Months(DateOnly from, DateOnly to)
    {
        for (var month = new DateOnly(from.Year, from.Month, 1); month <= to; month = month.AddMonths(1))
            yield return month;
    }

    /// <summary>Everybody whose manager, or the manager of whose manager, is this person. For those who left, the last manager counts.</summary>
    public static HashSet<Guid> Below(Guid manager, IReadOnlyList<PersonFigure> people)
    {
        var reports = people.Where(p => p.Jobs.Count > 0 && p.Jobs[^1].ManagerId is not null).ToLookup(p => p.Jobs[^1].ManagerId!.Value, p => p.Id);
        var found = new HashSet<Guid>();
        var waiting = new Queue<Guid>([manager]);
        while (waiting.TryDequeue(out var next))
        {
            foreach (var id in reports[next].Where(id => id != manager && found.Add(id)))
                waiting.Enqueue(id);
        }
        return found;
    }

    /// <summary>Who is employed on that day, and in which job.</summary>
    private Dictionary<Guid, JobFigure> On(DateOnly day) => _days.TryGetValue(day, out var found) ? found : _days[day] =
        _people.Values.Select(p => (p.Id, Job: p.Jobs.LastOrDefault(j => j.From <= day && !(j.To < day)))).Where(x => x.Job is not null && InUnits(x.Job)).ToDictionary(x => x.Id, x => x.Job!);

    private List<PersonFigure> Left(DateOnly from, DateOnly to) =>
        _people.Values.Where(p => p.LastDay is { } day && In(day, from, Min(to, today)) && p.Jobs.Count > 0 && InUnits(JobAt(p, day))).ToList();

    private List<PersonFigure> Joined(DateOnly from, DateOnly to) =>
        _people.Values.Where(p => In(p.HireDate, from, Min(to, today)) && p.Jobs.Count > 0 && InUnits(JobAt(p, p.HireDate))).ToList();

    private static JobFigure JobAt(PersonFigure p, DateOnly day) => p.Jobs.LastOrDefault(j => j.From <= day) ?? p.Jobs[0];

    /// <summary>Whether what somebody did or earned in a month counts here: by the job they had at its end.</summary>
    private bool Belongs(Guid id, DateOnly month) => _people.TryGetValue(id, out var p) && p.Jobs.Count > 0 && InUnits(JobAt(p, month.AddMonths(1).AddDays(-1)));

    private PositionInfo Position(JobFigure job) => sources.Positions[job.PositionId];
    private bool InUnits(JobFigure job) => units is null || units.Contains(Position(job).DepartmentId);

    private MonthRow Month(DateOnly month)
    {
        var end = month.AddMonths(1).AddDays(-1);
        var (attendance, costs) = (Attendance(month, month), Costs(month, month));
        return new(month, month > today ? 0 : On(Min(end, today)).Count, Joined(month, end).Count, Left(month, end).Count, Absent(attendance), Overtime(attendance),
            sources.Leave.Where(l => l.Month == month && Belongs(l.EmploymentId, month)).Sum(l => l.Days), Cost(costs), costs.Count);
    }

    private Totals Total(DateOnly from, DateOnly to)
    {
        var (left, attendance, costs, here) = (Left(from, to), Attendance(from, to), Costs(from, to), On(Min(to, today)));
        return new(here.Count, Seats().Values.Sum(), Joined(from, to).Count, left.Count, left.Count(p => p.LastDay < p.HireDate.AddYears(1)), Turnover(left.Count, from, to, null), Absent(attendance),
            attendance.Count == 0 ? null : attendance.Sum(a => a.LateDays), Overtime(attendance), sources.Leave.Where(l => In(l.Month, from, to) && Belongs(l.EmploymentId, l.Month)).Sum(l => l.Days),
            Cost(costs), costs.Count == 0 ? null : Math.Round(costs.Sum(c => c.Gross + c.Employer) / costs.Count, 0), costs.Select(c => c.EmploymentId).Distinct().Count());
    }

    private List<UnitRow> Units(DateOnly from, DateOnly to, Dictionary<Guid, JobFigure> here, List<TrainingFigure> training)
    {
        Guid UnitAt(Guid id, DateOnly day) => Position(JobAt(_people[id], day)).DepartmentId;
        var people = here.ToLookup(p => Position(p.Value).DepartmentId, p => p.Key);
        var left = Left(from, to).ToLookup(p => UnitAt(p.Id, p.LastDay!.Value));
        var joined = Joined(from, to).ToLookup(p => UnitAt(p.Id, p.HireDate));
        var attendance = Attendance(from, to).ToLookup(a => UnitAt(a.EmploymentId, a.Month.AddMonths(1).AddDays(-1)));
        var costs = Costs(from, to).ToLookup(c => UnitAt(c.EmploymentId, c.Month.AddMonths(1).AddDays(-1)));
        var trained = training.ToLookup(t => Position(here[t.EmploymentId]).DepartmentId);
        var seats = Seats();
        return people.Select(g => g.Key).Union(left.Select(g => g.Key)).Union(costs.Select(g => g.Key)).Union(seats.Where(s => s.Value > 0).Select(s => s.Key)).Select(unit => new UnitRow(unit, people[unit].Count(), seats.GetValueOrDefault(unit), joined[unit].Count(), left[unit].Count(),
            Turnover(left[unit].Count(), from, to, unit), Absent(attendance[unit].ToList()), Overtime(attendance[unit].ToList()), Cost(costs[unit].ToList()), costs[unit].Select(c => c.EmploymentId).Distinct().Count(), Trained(trained[unit].ToList()).Percent))
            .OrderByDescending(u => u.Headcount).ToList();
    }

    /// <summary>Approved seats by department. Somebody who sees only their own people sees no seats.</summary>
    private Dictionary<Guid, int> Seats() => members is not null ? [] : sources.Positions.Values.Where(p => p.IsActive && units?.Contains(p.DepartmentId) != false).GroupBy(p => p.DepartmentId).ToDictionary(g => g.Key, g => g.Sum(p => p.ApprovedHeadcount));

    private decimal? Turnover(int left, DateOnly from, DateOnly to, Guid? unit)
    {
        var last = Min(to, today);
        var days = last.DayNumber - from.DayNumber + 1;
        if (days <= 0)
            return null;
        // The average of the first day and the end of every month.
        var counts = Months(from, last).Select(m => Min(m.AddMonths(1).AddDays(-1), last)).Prepend(from.AddDays(-1)).Select(day => unit is null ? On(day).Count : On(day).Values.Count(j => Position(j).DepartmentId == unit)).ToList();
        var average = (decimal)counts.Average();
        return average < 1 ? null : Math.Round(100m * left / average * 365 / days, 1);
    }

    private List<AttendanceFigure> Attendance(DateOnly from, DateOnly to) => sources.Attendance.Where(a => In(a.Month, from, to) && Belongs(a.EmploymentId, a.Month)).ToList();
    private List<CostFigure> Costs(DateOnly from, DateOnly to) => sources.Costs.Where(c => In(c.Month, from, to) && Belongs(c.EmploymentId, c.Month)).ToList();

    private static decimal? Absent(List<AttendanceFigure> all) => all.Sum(a => a.WorkDays) is > 0 and var days ? Math.Round(100 * all.Sum(a => a.Absent) / days, 1) : null;
    private static decimal? Overtime(List<AttendanceFigure> all) => all.Count == 0 ? null : Math.Round(all.Sum(a => a.OvertimeMinutes) / 60m, 1);
    private static decimal? Cost(List<CostFigure> all) => all.Count == 0 ? null : all.Sum(c => c.Gross + c.Employer);
    private static Training Trained(List<TrainingFigure> all) => new(all.Count, all.Count(t => t.IsDone), all.Count(t => t.IsLate), all.Count == 0 ? null : Math.Round(100m * all.Count(t => t.IsDone) / all.Count, 0));

    private Hiring? Hire(DateOnly from, DateOnly to)
    {
        if (sources.Applications is null || sources.OpenJobs is null || members is not null)
            return null;
        bool Mine(Guid position) => units is null || (sources.Positions.TryGetValue(position, out var p) && units.Contains(p.DepartmentId));
        var came = sources.Applications.Where(a => In(a.AppliedOn, from, to) && Mine(a.PositionId)).ToList();
        var hired = sources.Applications.Where(a => a.HiredOn is { } day && In(day, from, to) && Mine(a.PositionId)).ToList();
        var open = sources.OpenJobs.Where(j => Mine(j.PositionId)).ToList();
        static decimal? Average(IEnumerable<int> days) => days.Any() ? Math.Round((decimal)days.Average(), 0) : null;
        return new(new[] { "Applied", "Screening", "Interview", "Offer", "Hired" }.Select(s => new Part(null, s, came.Count(a => a.Reached.Contains(s)))).ToList(),
            came.GroupBy(a => a.Channel).Select(g => new Part(null, g.Key, g.Count())).OrderByDescending(p => p.Value).ToList(), hired.GroupBy(a => a.Channel).Select(g => new Part(null, g.Key, g.Count())).OrderByDescending(p => p.Value).ToList(),
            Average(hired.Select(a => a.HiredOn!.Value.DayNumber - a.AppliedOn.DayNumber)), Average(hired.Where(a => a.OpenedOn is not null).Select(a => a.HiredOn!.Value.DayNumber - a.OpenedOn!.Value.DayNumber)),
            open.Count, open.Sum(j => j.Seats), open.Count(j => j.NeededBy < today));
    }

    private List<Part> By(IEnumerable<Guid> ids, Func<PersonFigure, string> key) => ids.GroupBy(id => key(_people[id])).Select(g => new Part(null, g.Key, g.Count())).OrderByDescending(p => p.Value).ThenBy(p => p.Key).ToList();

    private List<Part> Ordered(string[] bands, IEnumerable<Guid> ids, Func<PersonFigure, string> key)
    {
        var counts = ids.GroupBy(id => key(_people[id])).ToDictionary(g => g.Key, g => g.Count());
        return bands.Where(b => b != "NotGiven" || counts.ContainsKey(b)).Select(b => new Part(null, b, counts.GetValueOrDefault(b))).ToList();
    }

    private static string ServiceBand(DateOnly hired, DateOnly day) => Years(hired, day) switch { < 1 => "UnderOne", < 3 => "OneToThree", < 5 => "ThreeToFive", < 10 => "FiveToTen", _ => "OverTen" };
    private static string AgeBand(DateOnly? born, DateOnly day) => born is not { } b ? "NotGiven" : Years(b, day) switch { < 25 => "Under25", < 35 => "To34", < 45 => "To44", < 55 => "To54", _ => "From55" };
    private static int Years(DateOnly from, DateOnly to) => to.Year - from.Year - (to < from.AddYears(to.Year - from.Year) ? 1 : 0);
    private static bool In(DateOnly day, DateOnly from, DateOnly to) => day >= from && day <= to;
    private static DateOnly Min(DateOnly a, DateOnly b) => a < b ? a : b;
}

public sealed record ForecastMonth(DateOnly Month, decimal Headcount, decimal Joined, decimal Left, decimal? Cost);

/// <param name="Known">People who, as approved already, join or leave in a coming month.</param>
public sealed record ForecastStart(int Headcount, decimal? CostPerHead, IReadOnlyDictionary<DateOnly, (int Joined, int Left)> Known);

public static class Forecast
{
    /// <summary>
    /// Plain arithmetic, so that anybody can follow it. In each month the assumed number joins and the assumed share leaves;
    /// where more is known already, what is known counts. Everybody costs what the average person costs today.
    /// </summary>
    public static List<ForecastMonth> Run(ForecastStart start, ScenarioInput input, DateOnly firstMonth)
    {
        var (people, result) = ((decimal)start.Headcount, new List<ForecastMonth>());
        var share = 1 - (decimal)Math.Pow(1 - (double)input.LeaversPercent / 100, 1 / 12.0);
        for (var i = 1; i <= input.Months; i++)
        {
            var month = firstMonth.AddMonths(i - 1);
            var known = start.Known.GetValueOrDefault(month);
            var leaving = Math.Min(people, Math.Max(known.Left, people * share));
            var joining = Math.Max(known.Joined, input.JoinersPerMonth);
            people += joining - leaving;
            var raise = i >= input.RaiseInMonth ? 1 + input.RaisePercent / 100 : 1;
            result.Add(new(month, Math.Round(people, 1), Math.Round(joining, 1), Math.Round(leaving, 1), start.CostPerHead is { } cost ? Math.Round(people * cost * raise, 0) : null));
        }
        return result;
    }
}
