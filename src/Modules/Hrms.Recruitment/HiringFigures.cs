using Hrms.Contracts;
using Hrms.Platform;
using Microsoft.EntityFrameworkCore;

namespace Hrms.Recruitment;

internal sealed class HiringFigures(HrmsDbContext db, BusinessCalendar calendar) : IHiringFigures
{
    public async Task<IReadOnlyList<ApplicationFigure>> ApplicationsAsync(DateOnly from, DateOnly to, CancellationToken ct)
    {
        var (start, end) = (calendar.Moment(from.ToDateTime(default)), calendar.Moment(to.AddDays(1).ToDateTime(default)));
        var found = await (from a in db.Set<JobApplication>().AsNoTracking()
                           join r in db.Set<Requisition>() on a.RequisitionId equals r.Id
                           where a.Moves.Any(m => (m.Order == 1 || m.To == Stage.Hired) && m.At >= start && m.At < end)
                           select new { r.PositionId, r.OpenedAt, a.Channel, a.Stage, Moves = a.Moves.Select(m => new { m.Order, m.To, m.At }).ToList() }).ToListAsync(ct);
        DateOnly Day(DateTimeOffset at) => DateOnly.FromDateTime(calendar.Local(at));
        return found.Select(a => new ApplicationFigure(a.PositionId, a.Channel.ToString(), Day(a.Moves.Min(m => m.At)),
            a.Stage == Stage.Hired ? Day(a.Moves.Where(m => m.To == Stage.Hired).Max(m => m.At)) : null, a.OpenedAt is { } opened ? Day(opened) : null, a.Moves.Select(m => m.To.ToString()).Distinct().ToList())).ToList();
    }

    public async Task<IReadOnlyList<OpenJobFigure>> OpenJobsAsync(CancellationToken ct) =>
        await db.Set<Requisition>().Where(r => r.State == RequisitionState.Open && r.Seats > r.Hired).Select(r => new OpenJobFigure(r.PositionId, r.Seats - r.Hired, r.NeededBy)).ToListAsync(ct);
}
