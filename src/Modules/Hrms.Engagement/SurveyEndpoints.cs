using Hrms.Platform;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;

namespace Hrms.Engagement;

public sealed record AnswerBody(List<AskAnswer>? Answers);
public sealed record ShareBody(bool IsShared);
public sealed record AboutBody(string About);

internal static class SurveyEndpoints
{
    public static void MapSurveys(this RouteGroupBuilder engagement)
    {
        var surveys = engagement.MapGroup("/surveys");

        // What I am asked, and the results that were shared with me.
        surveys.MapGet("/mine", async (HrmsDbContext db, ICurrentUser user, People people, CancellationToken ct) =>
        {
            var mine = await (from i in db.Set<SurveyInvitation>().AsNoTracking() join s in db.Set<Survey>().AsNoTracking() on i.SurveyId equals s.Id
                              where i.EmploymentId == user.EmploymentId && (s.State == SurveyState.Open || s.IsShared) select new { Survey = s, i.IsAnswered }).ToListAsync(ct);
            return mine.OrderBy(m => m.Survey.State).ThenBy(m => m.Survey.Data.To).Select(m => new
            {
                m.Survey.Id, Title = m.Survey.Data.TitleIn(people.IsBangla), Kind = m.Survey.Data.Kind.ToString(), State = m.Survey.State.ToString(), m.Survey.Data.IsAnonymous, m.Survey.Data.To, m.IsAnswered, m.Survey.IsShared, Questions = m.Survey.Data.Questions.Count,
            });
        });
        surveys.MapGet("/{id:guid}/form", async (Guid id, SurveyService service, People people, CancellationToken ct) =>
        {
            var (survey, invitation) = await service.MineAsync(id, ct);
            var (d, bangla) = (survey.Data, people.IsBangla);
            return new
            {
                survey.Id, Title = d.TitleIn(bangla), About = bangla ? d.AboutBn ?? d.About : d.About, d.IsAnonymous, survey.MinimumGroup, d.To, IsOpen = survey.State == SurveyState.Open, invitation.IsAnswered,
                Questions = d.Questions.Select(q => new { q.Id, Kind = q.Kind.ToString(), Text = bangla ? q.TextBn ?? q.Text : q.Text, q.IsRequired, Options = q.Options?.Select(o => new { o.Id, Text = bangla ? o.TextBn ?? o.Text : o.Text }) }),
            };
        });
        surveys.MapPost("/{id:guid}/answers", (Guid id, AnswerBody body, SurveyService service, CancellationToken ct) => EngagementModule.Done(id, service.AnswerAsync(id, body.Answers, ct)));

        surveys.MapGet("", async (HrmsDbContext db, People people, CancellationToken ct) =>
        {
            people.RequireResults();
            var counts = await db.Set<SurveyInvitation>().GroupBy(i => new { i.SurveyId, i.IsAnswered }).Select(g => new { g.Key.SurveyId, g.Key.IsAnswered, Count = g.Count() }).ToListAsync(ct);
            return (await db.Set<Survey>().AsNoTracking().OrderByDescending(s => s.Id).ToListAsync(ct)).Select(s =>
            {
                var (invited, answered) = (counts.Where(c => c.SurveyId == s.Id).Sum(c => c.Count), counts.Where(c => c.SurveyId == s.Id && c.IsAnswered).Sum(c => c.Count));
                return new { s.Id, Title = s.Data.TitleIn(people.IsBangla), Kind = s.Data.Kind.ToString(), State = s.State.ToString(), s.Data.IsAnonymous, s.Data.From, s.Data.To, s.Data.RepeatMonths, s.Data.Moment, s.Data.MomentDays, Invited = invited, Answered = answered, s.IsShared, s.ByName };
            });
        });
        surveys.MapGet("/starter", (SurveyKind kind, People people, SurveyMoment? moment = null) =>
        {
            people.RequireHr();
            return StarterQuestions.For(kind, moment);
        });
        surveys.MapPost("/draft-questions", (AboutBody body, SurveyService service, CancellationToken ct) => service.DraftQuestionsAsync(body.About, ct));
        surveys.MapPost("", (SurveyData body, SurveyService service, CancellationToken ct) => EngagementModule.Added(service.SaveAsync(null, body, ct)));
        surveys.MapGet("/{id:guid}", async (Guid id, SurveyService service, People people, CancellationToken ct) =>
        {
            people.RequireResults();
            var s = await service.FindAsync(id, ct);
            return new { s.Id, State = s.State.ToString(), s.Data, s.MinimumGroup, s.OpenedOn, s.ClosedOn, s.IsShared, s.ByName };
        });
        surveys.MapPut("/{id:guid}", (Guid id, SurveyData body, SurveyService service, CancellationToken ct) => EngagementModule.Done(id, service.SaveAsync(id, body, ct)));
        surveys.MapDelete("/{id:guid}", (Guid id, SurveyService service, CancellationToken ct) => EngagementModule.Done(id, service.RemoveAsync(id, ct)));
        surveys.MapPost("/{id:guid}/release", (Guid id, SurveyService service, CancellationToken ct) => EngagementModule.Done(id, service.ReleaseAsync(id, ct)));
        surveys.MapPost("/{id:guid}/close", (Guid id, SurveyService service, CancellationToken ct) => EngagementModule.Done(id, service.CloseAsync(id, ct)));
        surveys.MapPost("/{id:guid}/again", (Guid id, SurveyService service, CancellationToken ct) => EngagementModule.Added(service.AgainAsync(id, ct)));
        surveys.MapPost("/{id:guid}/share", (Guid id, ShareBody body, SurveyService service, CancellationToken ct) => EngagementModule.Done(id, service.ShareAsync(id, body.IsShared, ct)));
        surveys.MapPost("/{id:guid}/draft-summary", (Guid id, SurveyService service, CancellationToken ct) => service.DraftSummaryAsync(id, ct));
        surveys.MapPut("/{id:guid}/summary", (Guid id, SurveySummary body, SurveyService service, CancellationToken ct) => EngagementModule.Done(id, service.SaveSummaryAsync(id, body, ct)));

        surveys.MapGet("/{id:guid}/results", async (Guid id, HrmsDbContext db, SurveyService service, People people, CancellationToken ct) =>
        {
            // Whoever was asked reads the overall numbers and the summary once they are shared, never the comments or the parts of the company.
            var full = people.SeesResults;
            if (!full && !(await service.MineAsync(id, ct)).Survey.IsShared)
                throw new NotFoundException("Survey");
            var (survey, replies) = await service.ClosedAsync(id, ct);
            var (d, least, bangla) = (survey.Data, SurveyService.Least(survey), people.IsBangla);
            // For those who only read what was shared, the group is never smaller than for an anonymous survey.
            if (!full)
                least = Math.Max(least, survey.MinimumGroup);
            var units = full ? await people.UnitsAsync(ct) : null;
            var invited = await db.Set<SurveyInvitation>().Where(i => i.SurveyId == id).GroupBy(i => i.UnitId).Select(g => new { g.Key, Count = g.Count(), Answered = g.Count(i => i.IsAnswered) }).ToListAsync(ct);
            var themes = SurveyMath.Themes(d, replies, least);
            var row = full ? (await db.Set<Survey>().AsNoTracking().Where(s => s.State == SurveyState.Closed && (s.Id == survey.Series || s.SeriesId == survey.Series)).ToListAsync(ct)).OrderBy(s => s.Data.From).ThenBy(s => s.Id).ToList() : [];
            var rowIds = row.Select(s => s.Id).ToList();
            var rowReplies = (await db.Set<SurveyReply>().AsNoTracking().Where(r => rowIds.Contains(r.SurveyId)).ToListAsync(ct)).ToLookup(r => r.SurveyId);
            return new
            {
                survey.Id, Title = d.TitleIn(bangla), Kind = d.Kind.ToString(), d.IsAnonymous, survey.MinimumGroup, d.From, d.To, survey.ClosedOn, survey.IsShared, IsFull = full,
                Invited = invited.Sum(i => i.Count), Answered = replies.Count, Percent = SurveyMath.Percent(replies.Count, invited.Sum(i => i.Count)), Score = SurveyMath.Score(d, replies, least),
                Themes = themes.OrderByDescending(t => t.Value).Select(t => new { Theme = t.Key.ToString(), Average = t.Value }),
                Questions = d.Questions.Where(q => full || q.Kind != AskKind.Text).Select(q => new
                {
                    q.Id, Kind = q.Kind.ToString(), Theme = q.Theme.ToString(), Text = bangla ? q.TextBn ?? q.Text : q.Text, Result = SurveyMath.Of(q, replies, least),
                    Options = q.Options?.Select(o => new { o.Id, Text = bangla ? o.TextBn ?? o.Text : o.Text }), Comments = full && q.Kind == AskKind.Text ? SurveyService.Comments(survey, q, replies) : [],
                }),
                Units = !full ? null : SurveyMath.Groups(d, replies, r => r.UnitId, least).Select(g => new { Name = units!.GetValueOrDefault(g.Group)?.Name ?? "?", g.Answers, Themes = g.Themes.ToDictionary(t => t.Key.ToString(), t => t.Value) }).OrderBy(g => g.Name),
                Tenures = !full ? null : SurveyMath.Groups(d, replies, r => r.Tenure, least).OrderBy(g => g.Group).Select(g => new { Name = g.Group.ToString(), g.Answers, Themes = g.Themes.ToDictionary(t => t.Key.ToString(), t => t.Value) }),
                // Who takes part is no secret in numbers, but a unit with one person would be.
                Participation = !full ? null : invited.Where(i => i.Count >= survey.MinimumGroup).Select(i => new { Name = units!.GetValueOrDefault(i.Key)?.Name ?? "?", Invited = i.Count, i.Answered }).OrderBy(i => i.Name),
                Trend = row.Count < 2 ? null : row.Select(s => new { s.Id, s.Data.From, Answers = rowReplies[s.Id].Count(), Score = SurveyMath.Score(s.Data, rowReplies[s.Id].ToList(), SurveyService.Least(s)), Themes = SurveyMath.Themes(s.Data, rowReplies[s.Id].ToList(), SurveyService.Least(s)).ToDictionary(t => t.Key.ToString(), t => t.Value) }),
                survey.Summary,
            };
        });
        surveys.MapGet("/{id:guid}/results.xlsx", async (Guid id, SurveyService service, People people, CancellationToken ct) =>
        {
            people.RequireResults();
            var (survey, replies) = await service.ClosedAsync(id, ct);
            var d = survey.Data;
            if (!d.IsAnonymous)
            {
                var (names, options) = (await people.NamesAsync(replies.Select(r => r.EmploymentId), ct), d.Questions.SelectMany(q => q.Options ?? []).ToDictionary(o => o.Id, o => o.Text));
                return Excel.File("survey", ["Name", .. d.Questions.Select(q => q.Text)], replies.OrderBy(r => names.GetValueOrDefault(r.EmploymentId!.Value)).Select(r => (object?[])[names.GetValueOrDefault(r.EmploymentId!.Value), .. d.Questions.Select(q =>
                    r.Answers.FirstOrDefault(a => a.QuestionId == q.Id) is not { } a ? null : a.Text ?? (a.Picked is { } picked ? string.Join(", ", picked.Select(p => options[p])) : (object?)a.Number))]));
            }
            return Excel.File("survey", ["Question", "Theme", "Answers", "Average", "Percent favourable", "Recommend score"], d.Questions.Where(q => q.Kind != AskKind.Text).Select(q =>
            {
                var result = SurveyMath.Of(q, replies, survey.MinimumGroup);
                return new object?[] { q.Text, q.Theme.ToString(), result.IsHidden ? "too few" : result.Answers, result.Average, result.Favourable, result.Promoters };
            }));
        });
    }
}
