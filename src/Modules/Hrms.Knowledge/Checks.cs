using Hrms.Contracts;
using Hrms.Platform;
using Microsoft.EntityFrameworkCore;

namespace Hrms.Knowledge;

internal sealed class PolicyChecks(HrmsDbContext db) : ISetupSteps
{
    public async Task<IReadOnlyList<SetupStep>> StepsAsync(CancellationToken ct)
    {
        var published = await db.Set<PolicyVersion>().Where(v => v.PublishedAt != null).Select(v => v.PolicyId).Distinct().CountAsync(ct);
        return [new(80, "policies", published > 0, "/policies", published)];
    }
}
