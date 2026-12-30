using Hrms.Contracts;
using Hrms.Platform;
using Microsoft.EntityFrameworkCore;

namespace Hrms.Recruitment;

/// <summary>Jobs that are still open near the day somebody is needed, and offers that wait for an answer.</summary>
internal sealed class LateJobs(HrmsDbContext db, ICurrentUser user, IPositionDirectory positions) : IOpenMatters
{
    public async Task<IReadOnlyList<Matter>> MattersAsync(DateOnly until, CancellationToken ct)
    {
        var (isHr, me) = (user.IsHr(), user.EmploymentId);
        var jobs = await db.Set<Requisition>().AsNoTracking().Where(r => r.State == RequisitionState.Open && r.Seats > r.Hired && r.NeededBy <= until && (isHr || (me != null && r.HiringManagerId == me)))
            .Select(r => new { r.Id, r.Number, r.PositionId, r.NeededBy, Free = r.Seats - r.Hired }).ToListAsync(ct);
        var titles = await positions.GetAsync(jobs.Select(j => j.PositionId).Distinct().ToList(), ct);
        var all = jobs.Select(j => new Matter("Job", $"{j.Number}: {titles[j.PositionId].Title}", null, null, j.NeededBy, $"/recruitment/{j.Id}", j.Free)).ToList();
        if (isHr)
            all.AddRange((await (from o in db.Set<Offer>() join a in db.Set<JobApplication>() on o.ApplicationId equals a.Id where o.State == OfferState.Approved && o.AnswerBy <= until
                                 select new { a.Id, a.Candidate.FullName, o.AnswerBy }).ToListAsync(ct)).Select(o => new Matter("Offer", "", o.FullName, null, o.AnswerBy!.Value, $"/applications/{o.Id}")));
        return all;
    }
}
