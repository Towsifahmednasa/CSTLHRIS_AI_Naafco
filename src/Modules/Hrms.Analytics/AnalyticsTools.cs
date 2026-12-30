using System.ComponentModel;
using Hrms.Contracts;
using Hrms.Platform;

namespace Hrms.Analytics;

/// <summary>Figures of groups only. What the caller may not see on the page is missing here too.</summary>
internal sealed class AnalyticsTools(AnalyticsService service, BusinessCalendar calendar, IPositionDirectory positions) : IAssistantTools
{
    public IEnumerable<AssistantTool> Tools =>
    [
        new("get_workforce_figures", "Headcount, who joined and left as numbers, turnover, absence, overtime, cost, hiring and training of a period of whole months, with the same length of time before it, by month and department. HR, payroll and management see the company, a manager their own people.", Figures),
        new("forecast_workforce", "Works out headcount and cost of the coming months from assumptions. Without assumptions it uses what the last 12 months suggest. Only for HR, payroll and management.", Try),
    ];

    private async Task<object> Figures([Description("How many months back, with the running one, 1 to 36.")] int months = 12, [Description("Part of the name of a department. Empty for all.")] string? department = null, CancellationToken ct = default)
    {
        var today = calendar.Today;
        return await service.ViewAsync(today.AddMonths(1 - Math.Clamp(months, 1, 36)), today, await UnitAsync(department, ct), ct);
    }

    private async Task<object> Try(
        [Description("How many months ahead, 3 to 36.")] int months = 12, [Description("People who join in a month.")] decimal? joinersPerMonth = null, [Description("How many of a hundred leave in a year.")] decimal? leaversPercentPerYear = null,
        [Description("By how much salaries rise once, in percent.")] decimal raisePercent = 0, [Description("In which of the coming months they rise, from 1.")] int raiseInMonth = 1, [Description("Part of the name of a department. Empty for all.")] string? department = null, CancellationToken ct = default)
    {
        var unit = await UnitAsync(department, ct);
        var suggested = (await service.StartAsync(unit, ct)).Suggested;
        var input = new ScenarioInput(unit, Math.Clamp(months, 3, 36), joinersPerMonth ?? suggested.JoinersPerMonth, leaversPercentPerYear ?? suggested.LeaversPercent, raisePercent, raiseInMonth);
        return new { Assumptions = input, Result = await service.ForecastAsync(input, unit, ct) };
    }

    private async Task<Guid?> UnitAsync(string? name, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(name))
            return null;
        var found = (await positions.ChoicesAsync(ct)).Units.Where(u => u.Name.Contains(name.Trim(), StringComparison.OrdinalIgnoreCase)).ToList();
        return found.Count == 1 || found.Any(u => u.Name.Equals(name.Trim(), StringComparison.OrdinalIgnoreCase)) ? (found.FirstOrDefault(u => u.Name.Equals(name.Trim(), StringComparison.OrdinalIgnoreCase)) ?? found[0]).Id
            : throw new NotFoundException(found.Count == 0 ? "Department" : "One department with this name (" + string.Join(", ", found.Take(10).Select(u => u.Name)) + ")");
    }
}
