using Hrms.Contracts;
using Hrms.Platform;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;

namespace Hrms.Engagement;

public sealed record WhyBody(string? Why);
public sealed record ComingBody(bool Comes);
public sealed record PresentBody(List<Guid>? EmploymentIds);

/// <summary>Recognition, events, suggestions, actions, the overview and the settings.</summary>
internal static class CommunityEndpoints
{
    private const int PageSize = 20;

    public static void MapCommunity(this RouteGroupBuilder engagement)
    {
        engagement.MapGet("/overview", async (HrmsDbContext db, People people, BusinessCalendar calendar, CancellationToken ct) =>
        {
            people.RequireResults();
            var (today, since) = (calendar.Today, calendar.Now.AddDays(-90));
            var closed = (await db.Set<Survey>().AsNoTracking().Where(s => s.State == SurveyState.Closed).ToListAsync(ct)).OrderBy(s => s.Data.From).ThenBy(s => s.Id).TakeLast(12).ToList();
            var ids = closed.Select(s => s.Id).ToList();
            var replies = (await db.Set<SurveyReply>().AsNoTracking().Where(r => ids.Contains(r.SurveyId)).ToListAsync(ct)).ToLookup(r => r.SurveyId);
            var invited = await db.Set<SurveyInvitation>().Where(i => ids.Contains(i.SurveyId)).GroupBy(i => i.SurveyId).Select(g => new { g.Key, Count = g.Count() }).ToDictionaryAsync(g => g.Key, g => g.Count, ct);
            var thanked = await (from r in db.Set<Recognition>() join p in db.Set<RecognitionPerson>() on r.Id equals p.RecognitionId where !r.IsRemoved && r.At >= since select new { r.Id, r.FromId, r.ValueCode, p.EmploymentId }).ToListAsync(ct);
            var (everyone, settings) = (await people.EveryoneAsync(ct), await people.SettingsAsync(ct));
            return new
            {
                Surveys = closed.Select(s =>
                {
                    var (mine, least) = (replies[s.Id].ToList(), SurveyService.Least(s));
                    var recommend = s.Data.Questions.FirstOrDefault(q => q.Kind == AskKind.Recommend);
                    return new { s.Id, Title = s.Data.TitleIn(people.IsBangla), s.Data.From, Percent = SurveyMath.Percent(mine.Count, invited.GetValueOrDefault(s.Id)), Score = SurveyMath.Score(s.Data, mine, least), Recommend = recommend is null ? null : SurveyMath.Of(recommend, mine, least).Promoters };
                }),
                OpenSurveys = await db.Set<Survey>().CountAsync(s => s.State == SurveyState.Open, ct),
                Recognitions = thanked.Select(t => t.Id).Distinct().Count(), RecognisedPercent = SurveyMath.Percent(thanked.Select(t => t.EmploymentId).Distinct().Count(everyone.ContainsKey), everyone.Count),
                Values = settings.Values.Select(v => new { Name = v.In(people.IsBangla), Count = thanked.Where(t => t.ValueCode == v.Code).Select(t => t.Id).Distinct().Count() }).Where(v => v.Count > 0).OrderByDescending(v => v.Count),
                Departments = everyone.Values.GroupBy(p => p.Department).Select(g => new { Name = g.Key, People = g.Count(), Recognised = thanked.Select(t => t.EmploymentId).Distinct().Count(id => everyone.TryGetValue(id, out var p) && p.Department == g.Key) }).OrderBy(d => d.Name),
                NewSuggestions = await db.Set<Suggestion>().CountAsync(s => s.State == SuggestionState.New, ct), OpenSuggestions = await db.Set<Suggestion>().CountAsync(s => s.State == SuggestionState.Reviewing || s.State == SuggestionState.Planned, ct),
                OpenActions = await db.Set<ActionItem>().CountAsync(a => a.State == ActionState.Open, ct), LateActions = await db.Set<ActionItem>().CountAsync(a => a.State == ActionState.Open && a.Due < today, ct),
            };
        });

        engagement.MapGet("/settings", async (People people, CancellationToken ct) =>
        {
            people.RequireHr();
            return await people.SettingsAsync(ct);
        });
        engagement.MapPut("/settings", async (EngagementSettingsData body, HrmsDbContext db, People people, CancellationToken ct) =>
        {
            people.RequireHr();
            (await db.Set<EngagementSettings>().SingleAsync(ct)).Set(body);
            await db.SaveChangesAsync(ct);
            return await people.SettingsAsync(ct);
        });

        MapRecognition(engagement);
        MapEvents(engagement);
        MapSuggestions(engagement);
        MapActions(engagement);
    }

    private static void MapRecognition(RouteGroupBuilder engagement)
    {
        engagement.MapGet("/recognitions", async (HrmsDbContext db, RecognitionService service, People people, ICurrentUser user, BusinessCalendar calendar, CancellationToken ct, string? value = null, bool mine = false, int page = 1) =>
        {
            var me = user.EmploymentId ?? default;
            var query = (await service.VisibleAsync(ct)).Where(r => (value == null || r.ValueCode == value) && (!mine || r.FromId == me || db.Set<RecognitionPerson>().Any(p => p.RecognitionId == r.Id && p.EmploymentId == me)));
            var (total, shown) = (await query.CountAsync(ct), await query.OrderByDescending(r => r.At).ThenByDescending(r => r.Id).Skip((Math.Max(page, 1) - 1) * PageSize).Take(PageSize).ToListAsync(ct));
            var ids = shown.Select(r => r.Id).ToList();
            var thanked = (await db.Set<RecognitionPerson>().Where(p => ids.Contains(p.RecognitionId)).OrderBy(p => p.Id).ToListAsync(ct)).ToLookup(p => p.RecognitionId, p => p.EmploymentId);
            var applause = (await db.Set<Applause>().Where(a => ids.Contains(a.RecognitionId)).Select(a => new { a.RecognitionId, a.EmploymentId }).ToListAsync(ct)).ToLookup(a => a.RecognitionId, a => a.EmploymentId);
            var names = await people.NamesAsync([.. shown.Select(r => (Guid?)r.FromId), .. thanked.SelectMany(t => t).Select(p => (Guid?)p)], ct);
            var values = (await people.SettingsAsync(ct)).Values;
            return new
            {
                Total = total, PageSize, Values = values.Where(v => !v.IsRetired).Select(v => new { v.Code, Name = v.In(people.IsBangla) }),
                Items = shown.Select(r => new
                {
                    r.Id, From = names.GetValueOrDefault(r.FromId), To = thanked[r.Id].Select(p => names.GetValueOrDefault(p)), Value = values.FirstOrDefault(v => v.Code == r.ValueCode)?.In(people.IsBangla), r.Text, At = calendar.Local(r.At), r.IsPublic,
                    Applause = applause[r.Id].Count(), HaveApplauded = applause[r.Id].Contains(me), CanRemove = r.FromId == me || user.IsHr(), IsFromMe = r.FromId == me, IsForMe = thanked[r.Id].Contains(me),
                }),
            };
        });
        engagement.MapPost("/recognitions", (RecognitionBody body, RecognitionService service, CancellationToken ct) => EngagementModule.Added(service.ThankAsync(body, ct)));
        engagement.MapPost("/recognitions/{id:guid}/applause", async (Guid id, RecognitionService service, CancellationToken ct) => new { HaveApplauded = await service.ApplaudAsync(id, ct) });
        engagement.MapPost("/recognitions/{id:guid}/remove", (Guid id, WhyBody body, RecognitionService service, CancellationToken ct) => EngagementModule.Done(id, service.RemoveAsync(id, body.Why, ct)));
    }

    private static void MapEvents(RouteGroupBuilder engagement)
    {
        engagement.MapGet("/events", async (HrmsDbContext db, People people, ICurrentUser user, BusinessCalendar calendar, CancellationToken ct, bool past = false) =>
        {
            var now = calendar.LocalNow;
            var query = db.Set<CompanyEvent>().AsNoTracking();
            var found = past ? await query.Where(e => e.Starts < now).OrderByDescending(e => e.Starts).Take(50).ToListAsync(ct) : await query.Where(e => e.Starts >= now).OrderBy(e => e.Starts).Take(100).ToListAsync(ct);
            var shown = new List<object>();
            var ids = found.Select(e => e.Id).ToList();
            var answers = (await db.Set<EventAnswer>().AsNoTracking().Where(a => ids.Contains(a.EventId)).Select(a => new { a.EventId, a.EmploymentId, a.Coming }).ToListAsync(ct)).ToLookup(a => a.EventId);
            foreach (var e in found)
            {
                var isMeant = await people.IsMeantAsync(e.Data.Audience, ct);
                if (isMeant || user.IsHr())
                    shown.Add(new { e.Id, Title = e.Data.TitleIn(people.IsBangla), e.Data.Place, e.Data.Starts, e.Data.Ends, e.Data.Seats, e.IsCancelled, Coming = answers[e.Id].Count(a => a.Coming == Coming.Yes), Mine = answers[e.Id].FirstOrDefault(a => a.EmploymentId == user.EmploymentId)?.Coming.ToString(), IsMeant = isMeant });
            }
            return shown;
        });
        engagement.MapGet("/events/{id:guid}", async (Guid id, HrmsDbContext db, EventService service, People people, ICurrentUser user, BusinessCalendar calendar, CancellationToken ct) =>
        {
            var e = await service.FindAsync(id, ct);
            var (d, isMeant, bangla) = (e.Data, await people.IsMeantAsync(e.Data.Audience, ct), people.IsBangla);
            var answers = await db.Set<EventAnswer>().AsNoTracking().Where(a => a.EventId == id).OrderBy(a => a.At).ToListAsync(ct);
            var mine = answers.FirstOrDefault(a => a.EmploymentId == user.EmploymentId);
            if (!isMeant && mine is null && !user.IsHr())
                throw new NotFoundException("Event");
            var names = user.IsHr() ? await people.NamesAsync(answers.Select(a => (Guid?)a.EmploymentId), ct) : null;
            return new
            {
                e.Id, Title = d.TitleIn(bangla), About = bangla ? d.AboutBn ?? d.About : d.About, d.Place, d.Link, d.Starts, d.Ends, d.Seats, d.AnswerBy, e.IsCancelled, e.CancelledWhy, IsMeant = isMeant, Mine = mine?.Coming.ToString(), HasBegun = e.Starts <= calendar.LocalNow,
                CanAnswer = isMeant && !e.IsCancelled && e.Starts > calendar.LocalNow, CanSayYes = d.AnswerBy is null || d.AnswerBy >= calendar.Today,
                Coming = answers.Count(a => a.Coming == Coming.Yes), Waiting = answers.Count(a => a.Coming == Coming.Waiting), Came = answers.Count(a => a.HasCome == true), Data = user.IsHr() ? d : null,
                People = names is null ? null : answers.Select(a => new { a.EmploymentId, Name = names.GetValueOrDefault(a.EmploymentId), Coming = a.Coming.ToString(), a.HasCome }),
            };
        });
        engagement.MapPost("/events", (EventData body, EventService service, CancellationToken ct) => EngagementModule.Added(service.SaveAsync(null, body, ct)));
        engagement.MapPut("/events/{id:guid}", (Guid id, EventData body, EventService service, CancellationToken ct) => EngagementModule.Done(id, service.SaveAsync(id, body, ct)));
        engagement.MapPost("/events/{id:guid}/cancel", (Guid id, WhyBody body, EventService service, CancellationToken ct) => EngagementModule.Done(id, service.CancelAsync(id, body.Why, ct)));
        engagement.MapPost("/events/{id:guid}/answer", async (Guid id, ComingBody body, EventService service, CancellationToken ct) => new { Coming = (await service.AnswerAsync(id, body.Comes, ct)).ToString() });
        engagement.MapPost("/events/{id:guid}/present", (Guid id, PresentBody body, EventService service, CancellationToken ct) => EngagementModule.Done(id, service.MarkAsync(id, body.EmploymentIds, ct)));
        engagement.MapGet("/events/{id:guid}/people.xlsx", async (Guid id, HrmsDbContext db, EventService service, People people, CancellationToken ct) =>
        {
            people.RequireHr();
            await service.FindAsync(id, ct);
            var (answers, everyone) = (await db.Set<EventAnswer>().AsNoTracking().Where(a => a.EventId == id).OrderBy(a => a.At).ToListAsync(ct), await people.EveryoneAsync(ct));
            var names = await people.NamesAsync(answers.Select(a => (Guid?)a.EmploymentId), ct);
            return Excel.File("event", ["Employee no", "Name", "Department", "Answer", "Came"], answers.Select(a => new object?[]
                { everyone.GetValueOrDefault(a.EmploymentId)?.EmployeeNo, names.GetValueOrDefault(a.EmploymentId), everyone.GetValueOrDefault(a.EmploymentId)?.Department, a.Coming.ToString(), a.HasCome is { } came ? came ? "Yes" : "No" : null }));
        });
    }

    private static void MapSuggestions(RouteGroupBuilder engagement)
    {
        engagement.MapGet("/suggestions", async (HrmsDbContext db, SuggestionService service, People people, ICurrentUser user, CancellationToken ct, SuggestionState? state = null, string? subject = null, bool popular = false, int page = 1) =>
        {
            var query = service.Visible().Where(s => (state == null || s.State == state) && (subject == null || s.SubjectCode == subject));
            var votes = db.Set<SuggestionVote>();
            var ordered = popular ? query.OrderByDescending(s => votes.Count(v => v.SuggestionId == s.Id)).ThenByDescending(s => s.On) : query.OrderByDescending(s => s.On).ThenByDescending(s => s.Id);
            var (total, shown) = (await query.CountAsync(ct), await ordered.Skip((Math.Max(page, 1) - 1) * PageSize).Take(PageSize).ToListAsync(ct));
            var ids = shown.Select(s => s.Id).ToList();
            var cast = (await votes.Where(v => ids.Contains(v.SuggestionId)).Select(v => new { v.SuggestionId, v.EmploymentId }).ToListAsync(ct)).ToLookup(v => v.SuggestionId, v => v.EmploymentId);
            var (names, settings) = (await people.NamesAsync(shown.Select(s => s.AuthorId), ct), await people.SettingsAsync(ct));
            return new
            {
                Total = total, PageSize, settings.AnonymousSuggestions, Subjects = settings.Subjects.Where(s => !s.IsRetired).Select(s => new { s.Code, Name = s.In(people.IsBangla) }), CanAnswer = user.IsHr(),
                Items = shown.Select(s => new
                {
                    s.Id, s.Title, s.Text, Subject = settings.Subjects.FirstOrDefault(x => x.Code == s.SubjectCode)?.In(people.IsBangla), s.On, State = s.State.ToString(), s.IsPublished, s.Answer, s.AnsweredBy, s.AnsweredOn,
                    Author = s.AuthorId is { } author ? names.GetValueOrDefault(author) : null, IsMine = s.AuthorId is not null && s.AuthorId == user.EmploymentId, Votes = cast[s.Id].Count(), HaveVoted = user.EmploymentId is { } me && cast[s.Id].Contains(me),
                }),
            };
        });
        engagement.MapPost("/suggestions", (SuggestionBody body, SuggestionService service, CancellationToken ct) => EngagementModule.Added(service.SendAsync(body, ct)));
        engagement.MapPut("/suggestions/{id:guid}", (Guid id, SuggestionAnswerBody body, SuggestionService service, CancellationToken ct) => EngagementModule.Done(id, service.AnswerAsync(id, body, ct)));
        engagement.MapPost("/suggestions/{id:guid}/vote", async (Guid id, SuggestionService service, CancellationToken ct) => new { HaveVoted = await service.VoteAsync(id, ct) });
    }

    private static void MapActions(RouteGroupBuilder engagement)
    {
        engagement.MapGet("/actions", async (HrmsDbContext db, People people, ICurrentUser user, BusinessCalendar calendar, CancellationToken ct, bool finished = false) =>
        {
            var (today, all) = (calendar.Today, people.SeesResults);
            var shown = await db.Set<ActionItem>().AsNoTracking().Where(a => a.State == ActionState.Open != finished && (all || a.IsPublic || a.OwnerId == user.EmploymentId)).OrderBy(a => a.Due).Take(500).ToListAsync(ct);
            var sourceIds = shown.Select(a => a.SourceId).OfType<Guid>().ToList();
            var surveys = (await db.Set<Survey>().AsNoTracking().Where(s => sourceIds.Contains(s.Id)).ToListAsync(ct)).ToDictionary(s => s.Id, s => s.Data.TitleIn(people.IsBangla));
            var ideas = await db.Set<Suggestion>().Where(s => sourceIds.Contains(s.Id)).ToDictionaryAsync(s => s.Id, s => s.Title, ct);
            var names = await people.NamesAsync(shown.Select(a => (Guid?)a.OwnerId), ct);
            return shown.Select(a =>
            {
                var (isOwner, open) = (a.OwnerId == user.EmploymentId, a.State == ActionState.Open);
                return new
                {
                    a.Id, a.Title, a.Text, Theme = a.Theme.ToString(), Source = a.Source.ToString(), a.SourceId, SourceName = a.SourceId is { } s ? surveys.GetValueOrDefault(s) ?? ideas.GetValueOrDefault(s) : null, a.OwnerId, Owner = names.GetValueOrDefault(a.OwnerId),
                    a.Due, State = a.State.ToString(), a.Percent, a.IsPublic, IsLate = open && a.Due < today, CanReport = open && (isOwner || user.IsHr()), CanChange = open && user.IsHr(),
                    // Notes are written for those who work on it.
                    Notes = all || isOwner ? a.Notes : [],
                };
            });
        });
        engagement.MapPost("/actions", (ActionBody body, ActionService service, CancellationToken ct) => EngagementModule.Added(service.SaveAsync(null, body, ct)));
        engagement.MapPut("/actions/{id:guid}", (Guid id, ActionBody body, ActionService service, CancellationToken ct) => EngagementModule.Done(id, service.SaveAsync(id, body, ct)));
        engagement.MapPost("/actions/{id:guid}/progress", (Guid id, ActionProgressBody body, ActionService service, CancellationToken ct) => EngagementModule.Done(id, service.ReportAsync(id, body, ct)));
    }
}
