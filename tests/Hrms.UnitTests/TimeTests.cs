using Hrms.Time;

namespace Hrms.UnitTests;

public class TimeTests
{
    [Fact]
    public void A_plan_is_checked_for_rest_and_for_days_in_a_row()
    {
        var (day, night) = (new Shift("D", new("Day", null, new(9, 0), new(18, 0), 60, 10, 30)), new Shift("N", new("Night", null, new(22, 0), new(6, 0), 0, 10, 30)));
        var shifts = new Dictionary<Guid, Shift> { [day.Id] = day, [night.Id] = night };
        var first = new DateOnly(2026, 11, 1);
        var plan = Enumerable.Range(0, 9).ToDictionary(first.AddDays, i => i == 7 ? null : i == 1 ? night.Id : (Guid?)day.Id);
        var found = RosterService.Check(plan, shifts, new(), first.AddDays(1), first.AddDays(8)).ToList();
        Assert.Equal([(RosterProblem.Rest, first.AddDays(2), 3), (RosterProblem.InRow, first.AddDays(6), 7)], found);
        Assert.Empty(RosterService.Check(plan, shifts, new(0, 0), first, first.AddDays(8)));
        Assert.Equal((0m, 0.5m, 1m), (new RosterRules().CompFor(170), new RosterRules().CompFor(180), new RosterRules().CompFor(400)));
    }

    private static readonly DateOnly Monday = new(2026, 12, 21);
    private static readonly Shift Office = new("GENERAL", new("General", null, new(9, 0), new(18, 0), 60, 10, 30));

    private static DateTime At(int hour, int minute = 0, int day = 0) => Monday.AddDays(day).ToDateTime(new(hour, minute));

    private static DayFacts Facts(DateTime? @in = null, DateTime? @out = null, bool off = false, bool holiday = false, decimal leave = 0, bool everyDay = false, DateTime? now = null) =>
        new(Monday, Office, off, holiday, leave, everyDay, @in, @out, now ?? At(12, 0, 3));

    [Theory]
    [InlineData("09:10", "18:00", 0, 0, 0)] // within the grace time
    [InlineData("09:11", "18:29", 11, 0, 0)] // late, and too little extra to count
    [InlineData("08:30", "18:30", 0, 0, 30)] // coming early is not overtime
    [InlineData("09:00", "17:00", 0, 60, 0)]
    public void Late_early_and_overtime(string @in, string @out, int late, int early, int overtime)
    {
        var day = DayRules.Evaluate(Facts(Monday.ToDateTime(TimeOnly.Parse(@in)), Monday.ToDateTime(TimeOnly.Parse(@out))));
        Assert.Equal((DayStatus.Present, late, early, overtime), (day.Status, day.LateMinutes, day.EarlyMinutes, day.OvertimeMinutes));
    }

    [Fact]
    public void What_a_day_without_two_punches_is()
    {
        Assert.Equal(DayStatus.Absent, DayRules.Evaluate(Facts()).Status);
        Assert.Equal(DayStatus.Upcoming, DayRules.Evaluate(Facts(now: At(17))).Status);
        Assert.Equal(DayStatus.Working, DayRules.Evaluate(Facts(At(9), now: At(17))).Status);
        Assert.Equal(DayStatus.MissingPunch, DayRules.Evaluate(Facts(At(9))).Status);
        Assert.Equal(DayStatus.OnLeave, DayRules.Evaluate(Facts(leave: 1)).Status);
        Assert.Equal(DayStatus.Holiday, DayRules.Evaluate(Facts(holiday: true, off: true)).Status);
        Assert.Equal(DayStatus.WeeklyOff, DayRules.Evaluate(Facts(off: true, leave: 1)).Status);
        Assert.Equal(DayStatus.OnLeave, DayRules.Evaluate(Facts(off: true, leave: 1, everyDay: true)).Status);
        Assert.Equal(DayStatus.Absent, DayRules.Evaluate(Facts(leave: 0.5m)).Status);
        Assert.Equal((At(9), null), DayRules.Span([At(9), At(9, 3)]));
    }

    [Fact]
    public void Work_on_a_free_day_is_overtime() =>
        Assert.Equal((180, 0), (DayRules.Evaluate(Facts(At(10), At(13), off: true)).OvertimeMinutes, DayRules.Evaluate(Facts(At(10), At(13), off: true)).LateMinutes));

    [Fact]
    public void Going_home_after_a_night_belongs_to_the_night()
    {
        Assert.Equal(At(5, 0, 1), DayRules.Opens(At(9, 0, 1), At(18)));
        Assert.Equal(At(7, 30, 1), DayRules.Opens(At(9, 0, 1), At(6, 0, 1)));
        Assert.Equal(At(18, 0, 1), DayRules.Opens(At(22, 0, 1), At(6, 0, 1)));
    }

    [Theory]
    [InlineData(Accrual.Yearly, 10, "2020-05-05", "2026-01-01", 10)]
    [InlineData(Accrual.Yearly, 10, "2026-07-01", "2026-08-01", 5)]
    [InlineData(Accrual.Yearly, 10, "2027-01-01", "2026-08-01", 0)]
    [InlineData(Accrual.Monthly, 15, "2020-05-05", "2026-02-25", 2.5)]
    [InlineData(Accrual.Monthly, 15, "2026-02-16", "2026-03-31", 1.25)]
    [InlineData(Accrual.Monthly, 15, "2020-05-05", "2027-03-31", 15)]
    public void What_somebody_has_earned(Accrual accrual, decimal perYear, string hired, string today, decimal earned)
    {
        var type = new LeaveType("X", new("X", null, perYear, 0, true, false, true, accrual));
        Assert.Equal(earned, type.EarnedBy(DateOnly.Parse(today), 2026, DateOnly.Parse(hired)));
    }

    [Fact]
    public void Distance_is_in_metres() =>
        Assert.InRange(new WorkSite(new("Office", 23.7806, 90.4070, 200)).DistanceTo(23.7906, 90.4070), 1105, 1118);
}
