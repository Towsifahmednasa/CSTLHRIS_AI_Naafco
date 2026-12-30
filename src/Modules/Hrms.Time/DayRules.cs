namespace Hrms.Time;

public enum DayStatus { Upcoming, Working, Present, Absent, MissingPunch, OnLeave, Holiday, WeeklyOff }

/// <param name="Leave">0, 0.5 or 1 day of approved leave.</param>
/// <param name="LeaveCountsEveryDay">Whether that leave also covers weekends and holidays.</param>
public sealed record DayFacts(
    DateOnly Date, Shift Shift, bool IsWeeklyOff, bool IsHoliday, decimal Leave, bool LeaveCountsEveryDay, DateTime? In, DateTime? Out, DateTime Now);

public sealed record DayResult(DayStatus Status, int WorkedMinutes, int LateMinutes, int EarlyMinutes, int OvertimeMinutes);

/// <summary>What one day counts for. Only arithmetic: the same facts always give the same answer.</summary>
public static class DayRules
{
    /// <summary>Punches this close together are one visit to the clock.</summary>
    public static readonly TimeSpan SameVisit = TimeSpan.FromMinutes(5);

    /// <summary>How long before a shift a punch already belongs to it.</summary>
    public static readonly TimeSpan BeforeShift = TimeSpan.FromHours(4);

    /// <summary>When a day starts to take punches. After a night shift that is later, so that going home still belongs to the night.</summary>
    public static DateTime Opens(DateTime start, DateTime endBefore)
    {
        var usual = start - BeforeShift;
        var half = (start - endBefore) / 2;
        var afterNight = endBefore + (half < BeforeShift ? half : BeforeShift);
        return afterNight > usual ? afterNight : usual;
    }

    /// <summary>The first and the last punch of a day. The second is null when there was only one visit.</summary>
    public static (DateTime? In, DateTime? Out) Span(IReadOnlyCollection<DateTime> punches) =>
        punches.Count == 0 ? (null, null)
        : punches.Max() - punches.Min() < SameVisit ? (punches.Min(), null)
        : (punches.Min(), punches.Max());

    public static DayResult Evaluate(DayFacts f)
    {
        var (start, end) = f.Shift.On(f.Date);
        var free = f.IsHoliday || f.IsWeeklyOff;
        var freeStatus = f.Leave == 1 && f.LeaveCountsEveryDay ? DayStatus.OnLeave : f.IsHoliday ? DayStatus.Holiday : DayStatus.WeeklyOff;

        if (f.In is not { } arrived)
            return Only(free ? freeStatus : f.Leave == 1 ? DayStatus.OnLeave : f.Now < end ? DayStatus.Upcoming : DayStatus.Absent);
        var late = free || f.Leave > 0 || arrived - start <= TimeSpan.FromMinutes(f.Shift.GraceMinutes) ? 0 : (int)(arrived - start).TotalMinutes;
        if (f.Out is not { } left)
            return Only(f.Now < end ? DayStatus.Working : DayStatus.MissingPunch) with { LateMinutes = late };

        var present = (int)(left - arrived).TotalMinutes;
        var worked = present - (present > (end - start).TotalMinutes / 2 ? f.Shift.BreakMinutes : 0);
        if (free)
            return new(freeStatus, worked, 0, 0, worked);
        if (f.Leave == 1)
            return new(DayStatus.OnLeave, worked, 0, 0, 0);

        var early = (int)(end - left).TotalMinutes;
        var extra = -early;
        // Which half of a half day is off is not recorded, so the times of such a day are not judged.
        return new(DayStatus.Present, worked, late, early > 0 && f.Leave == 0 ? early : 0,
            extra > 0 && extra >= f.Shift.OvertimeAfterMinutes ? extra : 0);

        static DayResult Only(DayStatus status) => new(status, 0, 0, 0, 0);
    }
}
