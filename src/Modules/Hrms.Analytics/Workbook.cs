using Hrms.Platform;
using Microsoft.AspNetCore.Http;

namespace Hrms.Analytics;

internal static class Workbook
{
    public static IResult Of(AnalyticsView v)
    {
        var sheets = new List<(string, string[], IEnumerable<object?[]>)>
        {
            ("summary", ["Figure", "In the period", "Before"], Summary(v)),
            ("months", ["Month", "Headcount", "Joined", "Left", .. v.HasTime ? ["Absent %", "Overtime hours", "Leave days"] : Array.Empty<string>(), .. v.HasCost ? ["Cost"] : Array.Empty<string>()],
                v.Months.Select(m => (object?[])[m.Month, m.Headcount, m.Joined, m.Left, .. v.HasTime ? [m.AbsentPercent, m.OvertimeHours, m.LeaveDays] : Array.Empty<object?>(), .. v.HasCost ? [m.Cost] : Array.Empty<object?>()])),
            ("departments", ["Department", "Headcount", "Approved seats", "Joined", "Left", "Turnover % a year", .. v.HasTime ? ["Absent %", "Overtime hours"] : Array.Empty<string>(), .. v.HasCost ? ["Cost"] : Array.Empty<string>(), .. v.Training is null ? Array.Empty<string>() : ["Mandatory training done %"]],
                v.Units.Select(u => (object?[])[u.Name, u.Headcount, u.Seats, u.Joined, u.Left, u.Turnover, .. v.HasTime ? [u.AbsentPercent, u.OvertimeHours] : Array.Empty<object?>(), .. v.HasCost ? [u.Cost] : Array.Empty<object?>(), .. v.Training is null ? Array.Empty<object?>() : [u.TrainedPercent]])),
            ("groups", ["Group", "Name", "Number"], Groups(v)),
        };
        return Excel.Book("analytics", sheets);
    }

    private static IEnumerable<object?[]> Summary(AnalyticsView v)
    {
        yield return ["From", v.From, null];
        yield return ["To", v.To, null];
        yield return ["Department", v.Unit ?? (v.IsMyPeople ? "My people" : "All"), null];
        yield return ["Headcount at the end", v.Now.Headcount, v.Before.Headcount];
        if (!v.IsMyPeople)
            yield return ["Approved seats today", v.Now.Seats, null];
        yield return ["Joined", v.Now.Joined, v.Before.Joined];
        yield return ["Left", v.Now.Left, v.Before.Left];
        yield return ["Left within the first year", v.Now.LeftEarly, v.Before.LeftEarly];
        yield return ["Turnover % a year", v.Now.Turnover, v.Before.Turnover];
        if (v.HasTime)
        {
            yield return ["Absent %", v.Now.AbsentPercent, v.Before.AbsentPercent];
            yield return ["Late days", v.Now.LateDays, v.Before.LateDays];
            yield return ["Overtime hours", v.Now.OvertimeHours, v.Before.OvertimeHours];
            yield return ["Leave days", v.Now.LeaveDays, v.Before.LeaveDays];
            yield return ["Months with closed attendance", v.AttendanceMonths, null];
        }
        if (v.HasCost)
        {
            yield return ["Cost, " + v.Currency, v.Now.Cost, v.Before.Cost];
            yield return ["Cost of one person in a month", v.Now.CostPerHead, v.Before.CostPerHead];
            yield return ["Months with approved payroll", v.CostMonths, null];
        }
        if (v.Hiring is { } h)
        {
            yield return ["Days from application to hire", h.DaysToHire, null];
            yield return ["Days from opening to hire", h.DaysToFill, null];
            yield return ["Open seats", h.OpenSeats, null];
        }
        if (v.Training is { } t)
            yield return ["Mandatory training done %", t.Percent, null];
        if (v.HidesSmall)
            yield return [$"Empty: fewer than {v.SmallestGroup} people", null, null];
    }

    private static IEnumerable<object?[]> Groups(AnalyticsView v) => new (string Group, IReadOnlyList<Named>? Rows)[]
    {
        ("Grade", v.Grades), ("Contract", v.Contracts), ("Years of service", v.Service), ("Reason for leaving", v.Reasons), ("Days of leave", v.LeaveTypes),
        ("Applications by step", v.Hiring?.Funnel), ("Applications by source", v.Hiring?.Channels), ("Hired by source", v.Hiring?.HiredBy), ("Gender", v.Genders), ("Age", v.Ages),
    }.SelectMany(g => (g.Rows ?? []).Select(r => new object?[] { g.Group, r.Name, r.Value }));
}
