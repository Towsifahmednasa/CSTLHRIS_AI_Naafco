using Hrms.Analytics;
using Hrms.Contracts;

namespace Hrms.UnitTests;

/// <summary>Today is 27 December 2026. Sales has two seats taken at the end, the store one.</summary>
public class AnalyticsTests
{
    private static readonly DateOnly Today = new(2026, 12, 27);
    private static readonly Guid Sales = Guid.NewGuid(), Store = Guid.NewGuid(), Seller = Guid.NewGuid(), Keeper = Guid.NewGuid(), Grade = Guid.NewGuid();
    private static readonly Guid Old = Guid.NewGuid(), Moved = Guid.NewGuid(), New = Guid.NewGuid(), Gone = Guid.NewGuid();

    private static DateOnly Day(string text) => DateOnly.Parse(text);
    private static PositionInfo Seat(Guid id, Guid unit, int seats) => new(id, "x", "x", "x", "x", 1, seats, true, unit, "x", Grade);
    private static PersonFigure Person(Guid id, string hired, string? last, string? why, params JobFigure[] jobs) => new(id, Day(hired), last is null ? null : Day(last), why, "Permanent", null, Day("1990-06-01"), jobs);

    private static readonly Sources All = new(
        [
            Person(Old, "2020-01-01", null, null, new JobFigure(Day("2020-01-01"), null, Seller, null)),
            Person(Moved, "2023-05-01", null, null, new(Day("2023-05-01"), Day("2026-06-30"), Keeper, Old), new(Day("2026-07-01"), null, Seller, Old)),
            Person(New, "2026-08-15", null, null, new JobFigure(Day("2026-08-15"), null, Keeper, Moved)),
            Person(Gone, "2025-11-01", "2026-03-31", "RESIGNED", new JobFigure(Day("2025-11-01"), Day("2026-03-31"), Seller, Old)),
        ],
        new Dictionary<Guid, PositionInfo> { [Seller] = Seat(Seller, Sales, 3), [Keeper] = Seat(Keeper, Store, 2) },
        [new(Old, Day("2026-02-01"), 20, 1, 2, 90), new(Moved, Day("2026-02-01"), 20, 3, 0, 30)],
        [new(Old, Day("2026-02-01"), Guid.Empty, 2.5m)],
        [new(Old, Day("2026-02-01"), 50_000, 5_000), new(Moved, Day("2026-02-01"), 30_000, 0), new(Old, Day("2025-12-01"), 40_000, 0)],
        [new(Seller, "Referral", Day("2026-05-01"), Day("2026-05-31"), Day("2026-04-01"), ["Applied", "Interview", "Hired"]), new(Seller, "JobBoard", Day("2026-05-10"), null, null, ["Applied", "Rejected"])],
        [new(Keeper, 1, Day("2026-12-01"))],
        [new(Old, true, true, false), new(Moved, true, false, true), new(Gone, true, false, true), new(New, false, false, false)]);

    private static Result Year(IReadOnlySet<Guid>? units = null, IReadOnlySet<Guid>? members = null) => new Calculator(All, units, members, Today).Work(Day("2026-01-01"), Day("2026-12-31"), null);

    [Fact]
    public void A_year_of_the_whole_company()
    {
        var r = Year();
        Assert.Equal((3, 5, 1, 1, 1), (r.Now.Headcount, r.Now.Seats, r.Now.Joined, r.Now.Left, r.Now.LeftEarly));
        Assert.Equal([3, 3, 3, 2, 2, 2, 2, 3, 3, 3, 3, 3], r.Months.Select(m => m.Headcount)); // on the last day of each month; who leaves on that day still counts
        Assert.Equal(10m, r.Now.AbsentPercent); // 4 of 40 days
        Assert.Equal((2m, 85_000m, 42_500m), (r.Now.OvertimeHours, r.Now.Cost, r.Now.CostPerHead));
        Assert.Equal((40_000m, 1), (r.Before.Cost, r.Before.Joined));
        Assert.Equal((1, 1), (r.AttendanceMonths, r.CostMonths));
        Assert.Equal((2, 1, 1, 50m), (r.Training.Given, r.Training.Done, r.Training.Late, r.Training.Percent)); // the one who left does not count
        Assert.Equal((30m, 60m, 1), (r.Hiring!.DaysToHire, r.Hiring.DaysToFill, r.Hiring.LateJobs));
        Assert.Equal([2m, 0m, 1m, 0m, 1m], r.Hiring.Funnel.Select(p => p.Value));
        Assert.Equal([1m, 0m, 1m, 1m, 0m], r.Service.Select(p => p.Value));
    }

    [Fact]
    public void Turnover_is_scaled_to_a_year()
    {
        var quarter = new Calculator(All, null, null, Today).Work(Day("2026-01-01"), Day("2026-03-31"), null);
        Assert.Equal(135.2m, quarter.Now.Turnover); // 1 of 3 in 90 days
        Assert.Null(new Calculator(All with { People = [] }, null, null, Today).Work(Day("2026-01-01"), Day("2026-03-31"), null).Now.Turnover);
    }

    [Fact]
    public void What_somebody_did_counts_where_they_worked_then()
    {
        var store = Year(new HashSet<Guid> { Store });
        Assert.Equal([1, 1, 1, 1, 1, 1, 0, 1, 1, 1, 1, 1], store.Months.Select(m => m.Headcount));
        Assert.Equal((30_000m, 15m), (store.Now.Cost, store.Now.AbsentPercent));
        Assert.Equal(0m, store.Hiring!.Funnel[0].Value);
        var units = Year().Units.ToDictionary(u => u.UnitId);
        Assert.Equal((2, 3, 0, 1, 55_000m), (units[Sales].Headcount, units[Sales].Seats, units[Sales].Joined, units[Sales].Left, units[Sales].Cost));
        Assert.Equal((1, 1, 0), (units[Store].Headcount, units[Store].Joined, units[Store].Left));
    }

    [Fact]
    public void A_manager_counts_everybody_below_and_nobody_else()
    {
        Assert.Equal([New], Calculator.Below(Moved, All.People));
        Assert.Equal(new HashSet<Guid> { Moved, New, Gone }, Calculator.Below(Old, All.People));
        var mine = Year(members: Calculator.Below(Old, All.People));
        Assert.Equal((2, 1, 0), (mine.Now.Headcount, mine.Now.Left, mine.Now.Seats));
        Assert.Null(mine.Hiring);
    }

    [Fact]
    public void A_group_that_is_too_small_is_never_hidden_alone()
    {
        Assert.Equal(new HashSet<int> { 1, 2 }, AnalyticsService.Hidden([40, 2, 9], 5));
        Assert.Equal(new HashSet<int> { 0, 1 }, AnalyticsService.Hidden([4, 2, 9], 5));
        Assert.Empty(AnalyticsService.Hidden([40, 0, 9], 5));
        Assert.Equal(new HashSet<int> { 0 }, AnalyticsService.Hidden([3], 5));
    }

    [Fact]
    public void A_forecast_is_arithmetic_that_can_be_followed()
    {
        var start = new ForecastStart(100, 1_000, new Dictionary<DateOnly, (int, int)> { [Day("2027-02-01")] = (0, 5) });
        var months = Forecast.Run(start, new(null, 3, 2, 0, 10, 3), Day("2027-01-01"));
        Assert.Equal([102m, 99m, 101m], months.Select(m => m.Headcount));
        Assert.Equal([102_000m, 99_000m, 111_100m], months.Select(m => m.Cost));
        var year = Forecast.Run(new(100, null, new Dictionary<DateOnly, (int, int)>()), new(null, 12, 0, 20, 0, 1), Day("2027-01-01"));
        Assert.Equal(80m, year[^1].Headcount); // a fifth left after a year, not more
        Assert.Null(year[^1].Cost);
    }
}
