using Hrms.Contracts;
using Hrms.Platform;
using Microsoft.EntityFrameworkCore;

namespace Hrms.Recruitment;

/// <summary>What the assistant may read about hiring. Never contact details, a salary or an interviewer's words.</summary>
internal sealed class RecruitmentTools(HrmsDbContext db, RecruitmentService service, IPositionDirectory positions) : IAssistantTools
{
    public IEnumerable<AssistantTool> Tools =>
    [
        new("get_requisitions", "Requisitions this person may see, the newest 30: position, seats, how many were hired, state.", Requisitions),
        new("get_candidates", "The candidates of one requisition with their step and how their CV met the criteria, by requisition number.", Candidates),
    ];

    private async Task<object> Requisitions(CancellationToken ct)
    {
        var rows = await service.Visible().AsNoTracking().OrderByDescending(r => r.Id).Take(30).ToListAsync(ct);
        var found = await positions.GetAsync(rows.Select(r => r.PositionId).Distinct().ToList(), ct);
        return rows.Select(r => new { r.Number, Position = found[r.PositionId].Title, found[r.PositionId].Department, r.Seats, r.Hired, r.State, r.NeededBy });
    }

    private async Task<object> Candidates(string requisitionNumber, CancellationToken ct)
    {
        var requisition = await service.Visible().AsNoTracking().SingleOrDefaultAsync(r => r.Number == requisitionNumber, ct)
            ?? throw new NotFoundException("Requisition");
        var rows = await db.Set<JobApplication>().AsNoTracking().Include(a => a.Candidate).Where(a => a.RequisitionId == requisition.Id)
            .OrderBy(a => a.Id).Take(100).ToListAsync(ct);
        return rows.Select(a => new
        {
            a.Candidate.FullName, a.Stage,
            Criteria = a.Checks.Zip(requisition.Criteria, (check, criterion) => new { criterion.Text, criterion.Required, check.Result }),
        });
    }
}
