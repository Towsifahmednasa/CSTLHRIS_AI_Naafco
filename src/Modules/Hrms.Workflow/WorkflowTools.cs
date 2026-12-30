using Hrms.Contracts;
using Hrms.Platform;
using Microsoft.EntityFrameworkCore;

namespace Hrms.Workflow;

internal sealed class WorkflowTools(HrmsDbContext db, ICurrentUser user, WorkflowService service) : IAssistantTools
{
    public IEnumerable<AssistantTool> Tools =>
    [
        new("get_requests_waiting_for_me", "Requests that wait for this person's decision now.", Waiting),
        new("get_my_requests", "Requests this person made, the newest 30, with where each one stands.", Mine),
    ];

    private async Task<object> Waiting(CancellationToken ct) =>
        (await service.InboxAsync(ct)).Select(r => new { r.TransactionType, r.SubjectName, r.RequestedByName, r.RequestedAt });

    private async Task<object> Mine(CancellationToken ct) =>
        await db.Set<WorkflowRequest>().Where(r => r.RequestedBy == user.UserId).OrderByDescending(r => r.RequestedAt).Take(30)
            .Select(r => new { r.TransactionType, r.SubjectName, r.RequestedAt, r.Status }).ToListAsync(ct);
}
