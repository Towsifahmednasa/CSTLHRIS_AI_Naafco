using Hrms.Contracts;
using Hrms.Platform;
using Microsoft.EntityFrameworkCore;

namespace Hrms.Workflow;

internal sealed class WorkflowChecks(HrmsDbContext db) : ISetupSteps
{
    public async Task<IReadOnlyList<SetupStep>> StepsAsync(CancellationToken ct) =>
        [new(70, "approvalSteps", null, "/workflow", await db.Set<WorkflowDefinition>().Select(d => d.TransactionType).Distinct().CountAsync(ct))];
}
