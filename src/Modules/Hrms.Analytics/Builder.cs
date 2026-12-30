using System.Globalization;
using Hrms.Contracts;
using Hrms.Platform;
using Microsoft.EntityFrameworkCore;

namespace Hrms.Analytics;

public enum ReportData { People, Movements, Leave, Attendance, Cost, Training, Hiring }
public enum ColumnType { Text, Number, Money, Date, YesNo }
public enum FilterOp { Is, IsNot, Contains, AtLeast, AtMost }
public enum MeasureHow { Count, Sum, Average }

public sealed record ReportFilter(string Column, FilterOp Op, string Value);

/// <param name="Column">Empty for a count.</param>
public sealed record ReportMeasure(MeasureHow How, string? Column);

/// <summary>What somebody wants to see. Without groups each row is one record, with groups each row is one group.</summary>
/// <param name="Months">The running month and those before it, so that a kept report moves on with time. Lists of today do not look at it.</param>
public sealed record ReportSpec(ReportData Data, int Months, List<string> Columns, List<ReportFilter>? Filters, List<string>? GroupBy, List<ReportMeasure>? Measures, string? SortBy = null, bool IsDescending = false)
{
    public ReportSpec Checked()
    {
        if (!Enum.IsDefined(Data) || Months is < 1 or > 36)
            throw new DomainException("analytics.period", "Choose 1 to 36 months that have begun.");
        var (filters, groups, measures) = (Filters ?? [], GroupBy?.Distinct().ToList() ?? [], Measures?.Distinct().ToList() ?? []);
        var known = ReportBuilder.ColumnsOf(Data).ToDictionary(c => c.Key);
        var isList = groups.Count == 0;
        var named = (isList ? Columns ?? [] : groups).Concat(filters.Select(f => f.Column)).Concat(isList ? [] : measures.Where(m => m.How != MeasureHow.Count).Select(m => m.Column ?? ""));
        if (isList && Columns is not { Count: > 0 and <= 20 } || groups.Count > 2 || filters.Count > 10 || (!isList && measures.Count is 0 or > 6) || !named.All(known.ContainsKey)
            || !filters.All(f => Enum.IsDefined(f.Op)) || !measures.All(m => Enum.IsDefined(m.How) && (m.How == MeasureHow.Count || known[m.Column!].Type is ColumnType.Number or ColumnType.Money)))
            throw new DomainException("analytics.report", "Choose what the report shows.");
        return this with
        {
            Columns = isList ? Columns!.Distinct().ToList() : [], GroupBy = groups, Measures = isList ? [] : measures.Select(m => m.How == MeasureHow.Count ? m with { Column = null } : m).ToList(),
            Filters = filters.Select(f => f with { Value = Words.Text(f.Value, 200) }).ToList(), SortBy = Words.Optional(SortBy, 50),
        };
    }
}

/// <summary>A report that somebody put together and kept. Only what it asks for is kept, never what it showed.</summary>
public sealed class SavedReport(string name, ReportSpec spec, bool isShared, string byUserId, string byName) : TenantEntity
{
    private SavedReport() : this("", null!, false, "", "") { }

    public string Name { get; private set; } = name;
    public ReportSpec Spec { get; private set; } = spec;

    /// <summary>Colleagues who may build reports find it too. Each sees only what they may see.</summary>
    public bool IsShared { get; private set; } = isShared;
    public string ByUserId { get; private set; } = byUserId;
    public string ByName { get; private set; } = byName;

    public void Set(string name, ReportSpec spec, bool isShared) => (Name, Spec, IsShared) = (name, spec, isShared);
}

public sealed record ReportColumn(string Key, ColumnType Type);

/// <summary>What came out. A column of a measure is named by how and of what, such as "Sum:days".</summary>
/// <param name="Total">Of all rows, also of those that are not sent to the screen.</param>
public sealed record BuiltReport(DateOnly From, DateOnly To, string Currency, List<ReportColumn> Columns, List<object?[]> Rows, int Total, int Records);

/// <summary>
/// Lists and sums that the user puts together. It names people, so it is only for HR and payroll:
/// managers and the management have the figures of groups, where small groups are hidden.
/// </summary>
public sealed class ReportBuilder(
    HrmsDbContext db, ICurrentUser user, AnalyticsService analytics, BusinessCalendar calendar, IWorkforceFigures workforce, ITimeFigures time, ICostFigures costs, IHiringFigures hiring, ITrainingFigures trainings,
    IPositionDirectory positions, IEmployeeDirectory employees, IPaidItems pay)
{
    private static readonly ReportColumn[] Person =
    [
        new("employeeNo", ColumnType.Text), new("name", ColumnType.Text), new("department", ColumnType.Text), new("position", ColumnType.Text), new("grade", ColumnType.Text), new("manager", ColumnType.Text),
    ];

    /// <summary>Shown only where the company has decided to look at them.</summary>
    private static readonly string[] Diversity = ["gender", "age"];

    public static IReadOnlyList<ReportColumn> ColumnsOf(ReportData data) => data switch
    {
        ReportData.People => [.. Person, new("hireDate", ColumnType.Date), new("serviceYears", ColumnType.Number), new("contract", ColumnType.Text), new("lastDay", ColumnType.Date), new("gender", ColumnType.Text), new("age", ColumnType.Number)],
        ReportData.Movements => [.. Person, new("movement", ColumnType.Text), new("month", ColumnType.Text), new("date", ColumnType.Date), new("reason", ColumnType.Text), new("serviceYears", ColumnType.Number)],
        ReportData.Leave => [.. Person, new("month", ColumnType.Text), new("leaveType", ColumnType.Text), new("days", ColumnType.Number)],
        ReportData.Attendance => [.. Person, new("month", ColumnType.Text), new("workDays", ColumnType.Number), new("absentDays", ColumnType.Number), new("lateDays", ColumnType.Number), new("overtimeHours", ColumnType.Number)],
        ReportData.Cost => [.. Person, new("month", ColumnType.Text), new("gross", ColumnType.Money), new("employer", ColumnType.Money), new("cost", ColumnType.Money)],
        ReportData.Training => [.. Person, new("isMandatory", ColumnType.YesNo), new("isDone", ColumnType.YesNo), new("isLate", ColumnType.YesNo)],
        _ => [new("department", ColumnType.Text), new("position", ColumnType.Text), new("grade", ColumnType.Text), new("channel", ColumnType.Text), new("month", ColumnType.Text), new("appliedOn", ColumnType.Date), new("step", ColumnType.Text), new("hiredOn", ColumnType.Date), new("daysToHire", ColumnType.Number)],
    };

    public bool MayBuild => user.IsHr() || user.IsInRole(Roles.Payroll);

    public bool MaySee(ReportData data) => data switch
    {
        ReportData.Cost => user.SeesSalaries(),
        ReportData.People or ReportData.Movements or ReportData.Leave or ReportData.Attendance => MayBuild,
        _ => user.IsHr(),
    };

    public void Require()
    {
        if (!MayBuild)
            throw new ForbiddenException("You do not have permission for this action.");
    }

    public async Task<IReadOnlyList<ReportColumn>> AllowedAsync(ReportData data, CancellationToken ct) =>
        (await analytics.RightsAsync(ct)).Diversity ? ColumnsOf(data) : ColumnsOf(data).Where(c => !Diversity.Contains(c.Key)).ToList();

    public async Task<BuiltReport> RunAsync(ReportSpec given, int most, CancellationToken ct)
    {
        Require();
        var spec = given.Checked();
        if (!MaySee(spec.Data))
            throw new ForbiddenException("You do not have permission for this action.");
        var columns = await AllowedAsync(spec.Data, ct);
        var types = columns.ToDictionary(c => c.Key, c => c.Type);
        // A colleague may share a report with columns that this reader does not see.
        if (spec.Columns.Concat(spec.GroupBy!).Concat(spec.Filters!.Select(f => f.Column)).Concat(spec.Measures!.Select(m => m.Column).OfType<string>()).Any(c => !types.ContainsKey(c)))
            throw new ForbiddenException("You do not have permission for this action.");
        var (from, to) = analytics.Period(calendar.Today.AddMonths(1 - spec.Months), calendar.Today);
        var records = (await RecordsAsync(spec.Data, from, to, ct)).Where(r => spec.Filters!.All(f => Fits(r.GetValueOrDefault(f.Column), types[f.Column], f))).ToList();
        var (shown, rows) = spec.GroupBy!.Count == 0
            ? (spec.Columns.Select(c => new ReportColumn(c, types[c])).ToList(), records.Select(r => spec.Columns.Select(c => r.GetValueOrDefault(c)).ToArray()).ToList())
            : Grouped(spec, types, records);
        var by = shown.FindIndex(c => c.Key == spec.SortBy);
        var order = Comparer<object?>.Create(Compare);
        rows = by >= 0 ? (spec.IsDescending ? rows.OrderByDescending(r => r[by], order) : rows.OrderBy(r => r[by], order)).ToList() : [.. rows.OrderBy(r => r[0], order).ThenBy(r => r.Length > 1 ? r[1] : null, order)];
        return new(from, to, await pay.CurrencyAsync(ct), shown, rows.Take(most).ToList(), rows.Count, records.Count);
    }

    private static (List<ReportColumn>, List<object?[]>) Grouped(ReportSpec spec, Dictionary<string, ColumnType> types, List<Dictionary<string, object?>> records)
    {
        var columns = spec.GroupBy!.Select(c => new ReportColumn(c, types[c])).Concat(spec.Measures!.Select(m => new ReportColumn(m.How == MeasureHow.Count ? "Count" : $"{m.How}:{m.Column}", m.Column is null ? ColumnType.Number : types[m.Column]))).ToList();
        var rows = records.GroupBy(r => (A: r.GetValueOrDefault(spec.GroupBy![0]), B: spec.GroupBy!.Count > 1 ? r.GetValueOrDefault(spec.GroupBy[1]) : null)).Select(g =>
        {
            object? Measure(ReportMeasure m)
            {
                if (m.How == MeasureHow.Count)
                    return g.Count();
                var values = g.Select(r => r.GetValueOrDefault(m.Column!)).OfType<decimal>().ToList();
                return values.Count == 0 ? null : Math.Round(m.How == MeasureHow.Sum ? values.Sum() : values.Average(), 2);
            }
            return (object?[])[g.Key.A, .. spec.GroupBy!.Count > 1 ? [g.Key.B] : Array.Empty<object?>(), .. spec.Measures!.Select(Measure)];
        }).ToList();
        return (columns, rows);
    }

    private static int Compare(object? a, object? b) => (a, b) switch
    {
        (null, null) => 0,
        (null, _) => 1,
        (_, null) => -1,
        (IComparable x, _) when a.GetType() == b.GetType() => a is string s ? string.Compare(s, (string)b, StringComparison.CurrentCultureIgnoreCase) : x.CompareTo(b),
        _ => 0,
    };

    private static bool Fits(object? value, ColumnType type, ReportFilter filter)
    {
        if (type == ColumnType.Text)
        {
            var text = value as string ?? "";
            return filter.Op switch
            {
                FilterOp.Is => text.Equals(filter.Value, StringComparison.OrdinalIgnoreCase),
                FilterOp.IsNot => !text.Equals(filter.Value, StringComparison.OrdinalIgnoreCase),
                FilterOp.Contains => text.Contains(filter.Value, StringComparison.OrdinalIgnoreCase),
                FilterOp.AtLeast => string.CompareOrdinal(text, filter.Value) >= 0,
                _ => string.CompareOrdinal(text, filter.Value) <= 0,
            };
        }
        object? wanted = type switch
        {
            ColumnType.Date => DateOnly.TryParseExact(filter.Value, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day) ? day : null,
            ColumnType.YesNo => bool.TryParse(filter.Value, out var yes) ? yes : null,
            _ => decimal.TryParse(filter.Value, NumberStyles.Number, CultureInfo.InvariantCulture, out var number) ? number : null,
        };
        if (wanted is null || filter.Op == FilterOp.Contains)
            throw new DomainException("analytics.filter", "One of the filters does not fit its column.");
        if (value is null)
            return filter.Op == FilterOp.IsNot;
        var side = ((IComparable)value).CompareTo(wanted);
        return filter.Op switch { FilterOp.Is => side == 0, FilterOp.IsNot => side != 0, FilterOp.AtLeast => side >= 0, _ => side <= 0 };
    }

    private async Task<List<Dictionary<string, object?>>> RecordsAsync(ReportData data, DateOnly from, DateOnly to, CancellationToken ct)
    {
        var today = calendar.Today;
        if (data == ReportData.Hiring)
        {
            var applications = await hiring.ApplicationsAsync(from, to, ct);
            var places = await positions.GetAsync(applications.Select(a => a.PositionId).Distinct().ToList(), ct);
            string[] steps = ["Hired", "Offer", "Interview", "Screening", "Applied"];
            return applications.Select(a => new Dictionary<string, object?>
            {
                ["department"] = places[a.PositionId].Department, ["position"] = places[a.PositionId].Title, ["grade"] = places[a.PositionId].Grade, ["channel"] = a.Channel, ["month"] = $"{a.AppliedOn:yyyy-MM}", ["appliedOn"] = a.AppliedOn,
                ["step"] = steps.FirstOrDefault(a.Reached.Contains), ["hiredOn"] = a.HiredOn, ["daysToHire"] = a.HiredOn is { } hired ? (decimal)(hired.DayNumber - a.AppliedOn.DayNumber) : null,
            }).ToList();
        }
        var people = (await workforce.SinceAsync(data is ReportData.People or ReportData.Training ? today : from, ct)).Where(p => p.Jobs.Count > 0).ToDictionary(p => p.Id);
        var found = await positions.GetAsync(people.Values.SelectMany(p => p.Jobs).Select(j => j.PositionId).Distinct().ToList(), ct);
        var numbers = (await employees.EveryoneAsync(ct)).ToDictionary(p => p.Id, p => p.EmployeeNo);
        var names = await employees.NamesAsync(people.Keys.Concat(people.Values.SelectMany(p => p.Jobs).Select(j => j.ManagerId).OfType<Guid>()).Distinct().ToList(), ct);
        Dictionary<string, object?>? Row(Guid id, DateOnly on, params (string Key, object? Value)[] more)
        {
            if (!people.TryGetValue(id, out var p))
                return null;
            var job = p.Jobs.LastOrDefault(j => j.From <= on) ?? p.Jobs[0];
            var place = found[job.PositionId];
            var row = new Dictionary<string, object?>
            {
                ["employeeNo"] = numbers.GetValueOrDefault(id), ["name"] = names.GetValueOrDefault(id), ["department"] = place.Department, ["position"] = place.Title, ["grade"] = place.Grade,
                ["manager"] = job.ManagerId is { } manager ? names.GetValueOrDefault(manager) : null,
            };
            foreach (var (key, value) in more)
                row[key] = value;
            return row;
        }
        static decimal Years(DateOnly start, DateOnly end) => Math.Round(Math.Max(0, end.DayNumber - start.DayNumber) / 365.25m, 1);
        switch (data)
        {
            case ReportData.People:
                return people.Values.Where(p => p.HireDate <= today && (p.LastDay is null || p.LastDay >= today)).Select(p => Row(p.Id, today, ("hireDate", p.HireDate), ("serviceYears", Years(p.HireDate, today)), ("contract", p.ContractType),
                    ("lastDay", p.LastDay), ("gender", p.Gender), ("age", p.BornOn is { } born ? Math.Floor(Years(born, today)) : null))!).ToList();
            case ReportData.Movements:
                var reasons = await workforce.LeavingReasonsAsync(ct);
                var end = to < today ? to : today;
                return people.Values.Where(p => p.HireDate >= from && p.HireDate <= end).Select(p => Row(p.Id, p.HireDate, ("movement", "Joined"), ("month", $"{p.HireDate:yyyy-MM}"), ("date", p.HireDate), ("serviceYears", null))!)
                    .Concat(people.Values.Where(p => p.LastDay >= from && p.LastDay <= end).Select(p => Row(p.Id, p.LastDay!.Value, ("movement", "Left"), ("month", $"{p.LastDay:yyyy-MM}"), ("date", p.LastDay),
                        ("reason", p.LeavingCode is null ? null : reasons.GetValueOrDefault(p.LeavingCode)), ("serviceYears", Years(p.HireDate, p.LastDay!.Value)))!)).ToList();
            case ReportData.Leave:
                var types = (await time.LeaveTypesAsync(ct)).ToDictionary(t => t.Id, t => t.Name);
                return (await time.LeaveAsync(from, to, ct)).Select(l => Row(l.EmploymentId, l.Month.AddMonths(1).AddDays(-1), ("month", $"{l.Month:yyyy-MM}"), ("leaveType", types.GetValueOrDefault(l.TypeId)), ("days", l.Days))).OfType<Dictionary<string, object?>>().ToList();
            case ReportData.Attendance:
                return (await time.AttendanceAsync(from, to, ct)).Select(a => Row(a.EmploymentId, a.Month.AddMonths(1).AddDays(-1), ("month", $"{a.Month:yyyy-MM}"), ("workDays", a.WorkDays), ("absentDays", a.Absent), ("lateDays", (decimal)a.LateDays),
                    ("overtimeHours", Math.Round(a.OvertimeMinutes / 60m, 2)))).OfType<Dictionary<string, object?>>().ToList();
            case ReportData.Cost:
                return (await costs.CostsAsync(from, to, ct)).Select(c => Row(c.EmploymentId, c.Month.AddMonths(1).AddDays(-1), ("month", $"{c.Month:yyyy-MM}"), ("gross", c.Gross), ("employer", c.Employer), ("cost", c.Gross + c.Employer))).OfType<Dictionary<string, object?>>().ToList();
            default:
                return (await trainings.StateAsync(ct)).Where(t => numbers.ContainsKey(t.EmploymentId)).Select(t => Row(t.EmploymentId, today, ("isMandatory", t.IsMandatory), ("isDone", t.IsDone), ("isLate", t.IsLate))).OfType<Dictionary<string, object?>>().ToList();
        }
    }

    public async Task<IEnumerable<object>> SavedAsync(CancellationToken ct)
    {
        Require();
        return (await db.Set<SavedReport>().AsNoTracking().Where(r => r.ByUserId == user.UserId || r.IsShared).OrderBy(r => r.Name).ToListAsync(ct)).Where(r => MaySee(r.Spec.Data))
            .Select(r => new { r.Id, r.Name, r.Spec, r.IsShared, r.ByName, IsMine = r.ByUserId == user.UserId });
    }

    public async Task<Guid> SaveAsync(Guid? id, SavedReportBody body, CancellationToken ct)
    {
        Require();
        var (name, spec) = (Words.Text(body.Name, 100), body.Spec.Checked());
        if (!MaySee(spec.Data))
            throw new ForbiddenException("You do not have permission for this action.");
        var report = id is null ? new SavedReport(name, spec, body.IsShared, user.UserId, user.DisplayName) : await MineAsync(id.Value, ct);
        report.Set(name, spec, body.IsShared);
        if (id is null)
            db.Add(report);
        await db.SaveChangesAsync(ct);
        return report.Id;
    }

    public async Task RemoveAsync(Guid id, CancellationToken ct)
    {
        Require();
        db.Remove(await MineAsync(id, ct));
        await db.SaveChangesAsync(ct);
    }

    private async Task<SavedReport> MineAsync(Guid id, CancellationToken ct) =>
        await db.Set<SavedReport>().SingleOrDefaultAsync(r => r.Id == id && r.ByUserId == user.UserId, ct) ?? throw new NotFoundException("Report");
}

public sealed record SavedReportBody(string Name, ReportSpec Spec, bool IsShared = false);
