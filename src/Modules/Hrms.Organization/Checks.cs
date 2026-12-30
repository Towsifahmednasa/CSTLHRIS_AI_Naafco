using Hrms.Contracts;
using Hrms.Platform;
using Microsoft.EntityFrameworkCore;

namespace Hrms.Organization;

internal sealed class OrganizationChecks(HrmsDbContext db, ICurrentUser user) : ISetupSteps, IDataCheck
{
    public async Task<IReadOnlyList<SetupStep>> StepsAsync(CancellationToken ct)
    {
        var (units, grades, positions) = (await db.Set<Department>().CountAsync(ct), await db.Set<Grade>().CountAsync(ct), await db.Set<Position>().CountAsync(ct));
        return [new(30, "units", units > 0, "/organisation?tab=units", units), new(31, "grades", grades > 0, "/organisation?tab=lists", grades), new(32, "positions", positions > 0, "/organisation?tab=positions", positions)];
    }

    public async Task<IReadOnlyList<Flaw>> FlawsAsync(CancellationToken ct) =>
        (await db.Set<Department>().Where(d => d.IsActive && d.HeadPositionId == null).OrderBy(d => d.Code).ToListAsync(ct))
            .Select(d => new Flaw("NoHead", user.Language == "bn" ? d.NameBn ?? d.Name : d.Name, "/organisation?tab=units")).ToList();
}
