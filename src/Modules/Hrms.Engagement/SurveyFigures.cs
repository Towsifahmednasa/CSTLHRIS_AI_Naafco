using Hrms.Contracts;
using Hrms.Platform;
using Microsoft.EntityFrameworkCore;

namespace Hrms.Engagement;

internal sealed class SurveyFigures(HrmsDbContext db, People people) : ISurveyFigures
{
    public async Task<IReadOnlyList<SurveyFigure>> ClosedAsync(DateOnly from, DateOnly to, CancellationToken ct)
    {
        var surveys = await db.Set<Survey>().AsNoTracking().Where(s => s.State == SurveyState.Closed && s.ClosedOn >= from && s.ClosedOn <= to).OrderBy(s => s.ClosedOn).ThenBy(s => s.Id).Take(100).ToListAsync(ct);
        var ids = surveys.Select(s => s.Id).ToList();
        var replies = (await db.Set<SurveyReply>().AsNoTracking().Where(r => ids.Contains(r.SurveyId)).ToListAsync(ct)).ToLookup(r => r.SurveyId);
        var invited = await db.Set<SurveyInvitation>().Where(i => ids.Contains(i.SurveyId)).GroupBy(i => i.SurveyId).Select(g => new { g.Key, Count = g.Count() }).ToDictionaryAsync(g => g.Key, g => g.Count, ct);
        return surveys.Select(s => new SurveyFigure(s.Id, s.Data.TitleIn(people.IsBangla), s.Data.Kind.ToString(), s.ClosedOn!.Value, invited.GetValueOrDefault(s.Id), replies[s.Id].Count(),
            SurveyMath.Score(s.Data, replies[s.Id].ToList(), SurveyService.Least(s)))).ToList();
    }
}
