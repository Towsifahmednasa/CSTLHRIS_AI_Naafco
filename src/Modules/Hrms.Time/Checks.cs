using Hrms.Contracts;
using Hrms.Platform;
using Microsoft.EntityFrameworkCore;

namespace Hrms.Time;

internal sealed class TimeChecks(HrmsDbContext db, BusinessCalendar calendar) : ISetupSteps
{
    public async Task<IReadOnlyList<SetupStep>> StepsAsync(CancellationToken ct)
    {
        var (first, last) = (calendar.Today, calendar.Today.AddYears(1));
        var holidays = await db.Set<Holiday>().CountAsync(h => h.Date >= first && h.Date <= last, ct);
        return
        [
            new(50, "holidays", holidays > 0, "/time-setup?tab=holidays", holidays), new(51, "leaveRules", null, "/time-setup?tab=leaveTypes"),
            new(52, "clocks", await db.Set<TimeSettings>().AnyAsync(s => s.StartsOn != null, ct), "/time-setup"),
        ];
    }
}
