using Hrms.Platform;
using Hrms.Contracts;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;

namespace Hrms.Recruitment;

internal static class HiringReport
{
    /// <summary>Counts only, of the requisitions that the caller may see. Everything is about applications that came in between the two days.</summary>
    public static void MapHiringReport(this IEndpointRouteBuilder group) => group.MapGet("/report", async (
        HrmsDbContext db, RecruitmentService service, BusinessCalendar calendar, CancellationToken ct, DateOnly? from = null, DateOnly? to = null) =>
    {
        var (first, last) = (from ?? calendar.Today.AddYears(-1).AddDays(1), to ?? calendar.Today);
        var (start, end) = (calendar.Moment(first.ToDateTime(default)), calendar.Moment(last.AddDays(1).ToDateTime(default)));
        var visible = service.Visible();
        var applications = db.Set<JobApplication>().Where(a => visible.Any(r => r.Id == a.RequisitionId) && a.Moves.Any(m => m.Order == 1 && m.At >= start && m.At < end));
        var moves = db.Set<StageMove>().Where(m => applications.Any(a => a.Id == m.ApplicationId));

        var reached = await moves.GroupBy(m => m.To).Select(g => new { g.Key, Count = g.Select(m => m.ApplicationId).Distinct().Count() }).ToDictionaryAsync(g => g.Key, g => g.Count, ct);
        var channels = await applications.GroupBy(a => a.Channel)
            .Select(g => new { Channel = g.Key, Applied = g.Count(), Hired = g.Count(a => a.Stage == Stage.Hired) }).ToListAsync(ct);
        var causes = await moves.Where(m => m.Cause != null && applications.Any(a => a.Id == m.ApplicationId && a.Stage == m.To))
            .GroupBy(m => m.Cause).Select(g => new { Cause = g.Key, Count = g.Select(m => m.ApplicationId).Distinct().Count() }).ToListAsync(ct);
        var hires = await (from a in applications
                           where a.Stage == Stage.Hired
                           join r in db.Set<Requisition>() on a.RequisitionId equals r.Id
                           select new { Applied = a.Moves.Min(m => m.At), Hired = a.Moves.Max(m => m.At), Opened = r.OpenedAt }).ToListAsync(ct);
        // How long applications stay in a step before the next one, so that HR sees where they wait.
        var steps = await moves.Select(m => new { m.ApplicationId, m.Order, m.To, m.At }).ToListAsync(ct);
        var waits = steps.GroupBy(m => m.ApplicationId).SelectMany(g => g.OrderBy(m => m.Order).Zip(g.OrderBy(m => m.Order).Skip(1), (a, b) => (a.To, Days: (b.At - a.At).TotalDays)))
            .Where(w => w.To is not (Stage.Rejected or Stage.Withdrawn or Stage.Hired)).ToLookup(w => w.To, w => w.Days);
        var offers = await db.Set<Offer>().Where(o => applications.Any(a => a.Id == o.ApplicationId)).GroupBy(o => o.State)
            .Select(g => new { g.Key, Count = g.Count() }).ToDictionaryAsync(g => g.Key, g => g.Count, ct);
        var today = calendar.Today;
        var open = await visible.Where(r => r.State == RequisitionState.Open).Select(r => new { Seats = r.Seats - r.Hired, IsLate = r.NeededBy < today }).ToListAsync(ct);
        return new
        {
            From = first, To = last,
            Funnel = new[] { Stage.Applied, Stage.Screening, Stage.Interview, Stage.Offer, Stage.Hired }.Select(s => new { Stage = s, Count = reached.GetValueOrDefault(s) }),
            Channels = channels.OrderByDescending(c => c.Applied), Causes = causes.OrderByDescending(c => c.Count),
            DaysToHire = Average(hires.Select(h => (h.Hired - h.Applied).TotalDays)),
            DaysToFill = Average(hires.Where(h => h.Opened != null).Select(h => (h.Hired - h.Opened!.Value).TotalDays)),
            Waits = waits.OrderBy(w => w.Key).Select(w => new { Stage = w.Key, Days = Average(w), Count = w.Count() }),
            Offers = new { Accepted = offers.GetValueOrDefault(OfferState.Accepted), Declined = offers.GetValueOrDefault(OfferState.Declined), Waiting = offers.GetValueOrDefault(OfferState.Approved) },
            OpenRequisitions = open.Count, OpenSeats = open.Sum(r => r.Seats), LateRequisitions = open.Count(r => r.IsLate),
        };
    });

    private static double? Average(IEnumerable<double> days) => days.Any() ? Math.Round(days.Average(), 1) : null;
}

/// <summary>What is due by the clock: results that interviewers still owe, and people whose details may not be kept any longer.</summary>
internal sealed class HiringDeadlines(HrmsDbContext db, RecruitmentService service, TimeProvider clock, BusinessCalendar calendar) : IBackgroundWork
{
    public async Task RunAsync(CancellationToken ct)
    {
        var yesterday = clock.GetUtcNow().AddDays(-1);
        var owed = await (from i in db.Set<Interview>()
                          join a in db.Set<JobApplication>() on i.ApplicationId equals a.Id
                          join r in db.Set<Requisition>() on a.RequisitionId equals r.Id
                          where i.At < yesterday && i.ScoredAt == null && i.CancelledAt == null && !i.IsReminded
                          select new { Interview = i, Requisition = r }).Take(500).ToListAsync(ct);
        foreach (var row in owed)
        {
            row.Interview.IsReminded = true;
            await service.TellInterviewersAsync(row.Requisition, "ResultDue", [row.Interview.InterviewerId], ct);
        }
        await db.SaveChangesAsync(ct);

        var today = calendar.Today;
        var over = await db.Set<Candidate>().Where(c => !c.IsErased && c.KeepUntil < today
                && !db.Set<JobApplication>().Any(a => a.CandidateId == c.Id && a.Stage != Stage.Hired && a.Stage != Stage.Rejected && a.Stage != Stage.Withdrawn))
            .Select(c => c.Id).Take(100).ToListAsync(ct);
        foreach (var id in over)
            await service.ForgetAsync(id, ct);
        await db.SaveChangesAsync(ct);
    }
}
