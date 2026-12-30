using Hrms.Contracts;

namespace Hrms.Helpdesk;

/// <summary>Counts only the hours in which somebody is there to help. Times are those on the wall at the customer.</summary>
public sealed record WorkClock(TimeOnly Opens, TimeOnly Closes, DaysOff Off)
{
    /// <summary>The moment that many working hours later.</summary>
    public DateTime Add(DateTime from, TimeSpan work)
    {
        for (var (day, tries) = (DateOnly.FromDateTime(from), 0); tries < 3000; day = day.AddDays(1), tries++)
        {
            if (Off.Includes(day))
                continue;
            var (start, end) = (Later(day.ToDateTime(Opens), from), day.ToDateTime(Closes));
            if (start >= end)
                continue;
            if (start + work <= end)
                return start + work;
            work -= end - start;
        }
        return from.AddYears(10); // the company never opens
    }

    public TimeSpan Between(DateTime from, DateTime to)
    {
        var total = TimeSpan.Zero;
        for (var day = DateOnly.FromDateTime(from); day <= DateOnly.FromDateTime(to); day = day.AddDays(1))
        {
            var (start, end) = (Later(day.ToDateTime(Opens), from), day.ToDateTime(Closes) is var close && close < to ? close : to);
            if (end > start && !Off.Includes(day))
                total += end - start;
        }
        return total;
    }

    private static DateTime Later(DateTime a, DateTime b) => a > b ? a : b;
}
