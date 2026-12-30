using System.ComponentModel;
using Hrms.Contracts;
using Hrms.Platform;
using Microsoft.EntityFrameworkCore;

namespace Hrms.Engagement;

/// <summary>What the assistant may read here: numbers of groups that are large enough, never an answer, a comment or a grievance.</summary>
internal sealed class EngagementTools(HrmsDbContext db, ICurrentUser user, BusinessCalendar calendar, People people) : IAssistantTools
{
    private readonly List<AssistantForm> _forms = [];

    public IReadOnlyList<AssistantForm> Forms => _forms;

    public IEnumerable<AssistantTool> Tools =>
    [
        new("get_my_engagement", "For the person asking: surveys that wait for an answer, events ahead and whether they come, recognitions of the last 90 days, and actions they own.", Mine),
        new("get_survey_results", "Results of closed surveys as averages of the company and of departments that are large enough, with the trend. Only for HR and the management.", Results),
        new("get_engagement_actions", "What the company does about surveys and suggestions: owner, last day, progress.", Actions),
        new("prepare_recognition", "Fills in the form to thank a colleague. It sends nothing.", PrepareRecognition),
        new("prepare_suggestion", "Fills in the form for a suggestion to the company. It sends nothing.", PrepareSuggestion),
    ];

    private async Task<object> Mine(CancellationToken ct = default)
    {
        if (user.EmploymentId is not { } me)
            return "This account is not linked to an employee.";
        var (now, since) = (calendar.LocalNow, calendar.Now.AddDays(-90));
        var surveys = await (from i in db.Set<SurveyInvitation>().AsNoTracking() join s in db.Set<Survey>().AsNoTracking() on i.SurveyId equals s.Id where i.EmploymentId == me && !i.IsAnswered && s.State == SurveyState.Open select s).ToListAsync(ct);
        var events = new List<object>();
        var mine = await db.Set<EventAnswer>().AsNoTracking().Where(a => a.EmploymentId == me).ToDictionaryAsync(a => a.EventId, a => a.Coming, ct);
        foreach (var e in await db.Set<CompanyEvent>().AsNoTracking().Where(e => !e.IsCancelled && e.Starts >= now).OrderBy(e => e.Starts).Take(20).ToListAsync(ct))
        {
            if (await people.IsMeantAsync(e.Data.Audience, ct))
                events.Add(new { Title = e.Data.TitleIn(people.IsBangla), e.Data.Place, e.Data.Starts, e.Data.Ends, e.Data.AnswerBy, MyAnswer = mine.TryGetValue(e.Id, out var coming) ? coming.ToString() : null });
        }
        var thanks = await (from p in db.Set<RecognitionPerson>() join r in db.Set<Recognition>() on p.RecognitionId equals r.Id where p.EmploymentId == me && !r.IsRemoved && r.At >= since orderby r.At descending select new { r.FromId, r.Text, r.At }).Take(20).ToListAsync(ct);
        var names = await people.NamesAsync(thanks.Select(t => (Guid?)t.FromId), ct);
        return new
        {
            SurveysToAnswer = surveys.Select(s => new { Title = s.Data.TitleIn(people.IsBangla), LastDay = s.Data.To, s.Data.IsAnonymous }), Events = events,
            Recognitions = thanks.Select(t => new { From = names.GetValueOrDefault(t.FromId), t.Text, On = DateOnly.FromDateTime(calendar.Local(t.At)) }),
            MyActions = await db.Set<ActionItem>().Where(a => a.OwnerId == me && a.State == ActionState.Open).OrderBy(a => a.Due).Select(a => new { a.Title, LastDay = a.Due, a.Percent }).ToListAsync(ct),
        };
    }

    private async Task<object> Results([Description("A part of the title. Empty for the latest surveys.")] string? survey = null, CancellationToken ct = default)
    {
        people.RequireResults();
        var closed = (await db.Set<Survey>().AsNoTracking().Where(s => s.State == SurveyState.Closed).ToListAsync(ct)).Where(s => string.IsNullOrWhiteSpace(survey) || s.Data.Title.Contains(survey, StringComparison.OrdinalIgnoreCase) || s.Data.TitleBn?.Contains(survey) == true)
            .OrderByDescending(s => s.Data.From).ThenByDescending(s => s.Id).Take(6).ToList();
        if (closed.Count == 0)
            return "No closed survey was found.";
        var ids = closed.Select(s => s.Id).ToList();
        var replies = (await db.Set<SurveyReply>().AsNoTracking().Where(r => ids.Contains(r.SurveyId)).ToListAsync(ct)).ToLookup(r => r.SurveyId);
        var invited = await db.Set<SurveyInvitation>().Where(i => ids.Contains(i.SurveyId)).GroupBy(i => i.SurveyId).Select(g => new { g.Key, Count = g.Count() }).ToDictionaryAsync(g => g.Key, g => g.Count, ct);
        var units = await people.UnitsAsync(ct);
        return closed.Select((s, place) =>
        {
            // The assistant gets no smaller groups than an anonymous survey, also when the survey was not anonymous.
            var (mine, least) = (replies[s.Id].ToList(), Math.Max(s.MinimumGroup, EngagementSettings.SmallestGroup));
            return new
            {
                Title = s.Data.TitleIn(people.IsBangla), s.Data.From, s.Data.To, Asked = invited.GetValueOrDefault(s.Id), Answered = mine.Count, TooFewToShow = mine.Count < least, PercentFavourable = SurveyMath.Score(s.Data, mine, least), AverageByTheme1To5 = SurveyMath.Themes(s.Data, mine, least).ToDictionary(t => t.Key.ToString(), t => t.Value),
                RecommendScore = s.Data.Questions.FirstOrDefault(q => q.Kind == AskKind.Recommend) is { } q ? SurveyMath.Of(q, mine, least).Promoters : null,
                Departments = place > 0 ? null : SurveyMath.Groups(s.Data, mine, r => r.UnitId, least).Select(g => new { Department = units.GetValueOrDefault(g.Group)?.Name, g.Answers, AverageByTheme1To5 = g.Themes.ToDictionary(t => t.Key.ToString(), t => t.Value) }),
                Summary = s.Summary?.Themes,
            };
        });
    }

    private async Task<object> Actions([Description("Only those whose last day has passed.")] bool onlyLate = false, CancellationToken ct = default)
    {
        var (today, all) = (calendar.Today, people.SeesResults);
        var found = await db.Set<ActionItem>().AsNoTracking().Where(a => a.State == ActionState.Open && (all || a.IsPublic || a.OwnerId == user.EmploymentId) && (!onlyLate || a.Due < today)).OrderBy(a => a.Due).Take(100).ToListAsync(ct);
        var names = await people.NamesAsync(found.Select(a => (Guid?)a.OwnerId), ct);
        return found.Select(a => new { a.Title, Theme = a.Theme.ToString(), Owner = names.GetValueOrDefault(a.OwnerId), LastDay = a.Due, IsLate = a.Due < today, a.Percent });
    }

    private async Task<object> PrepareRecognition([Description("The name or the employee number of the colleague.")] string colleague, [Description("What the person did, in the words of the one who thanks. 1 to 3 sentences.")] string text,
        [Description("The name of a company value that fits. Empty when none is clear.")] string? value = null, CancellationToken ct = default)
    {
        var found = (await people.EveryoneAsync(ct)).Values.Where(p => p.Id != user.EmploymentId && (p.EmployeeNo.Equals(colleague.Trim(), StringComparison.OrdinalIgnoreCase) || p.FullName.Contains(colleague.Trim(), StringComparison.OrdinalIgnoreCase))).Take(6).ToList();
        if (found.Count != 1)
            return new { Result = found.Count == 0 ? "Nobody with this name was found. Ask for the name or the employee number." : "Several people fit. Ask which one is meant.", People = found.Take(5).Select(p => new { p.EmployeeNo, p.FullName, p.Department }) };
        var values = (await people.SettingsAsync(ct)).Values.Where(v => !v.IsRetired).ToList();
        var code = values.FirstOrDefault(v => value is not null && (v.Name.Equals(value.Trim(), StringComparison.OrdinalIgnoreCase) || v.NameBn == value.Trim()))?.Code;
        _forms.Clear(); // the newest wish counts
        _forms.Add(new("recognition", $"/engagement?tab=recognition&to={found[0].Id}&name={Uri.EscapeDataString(found[0].FullName)}&text={Uri.EscapeDataString(Words.Cut(text, 500))}{(code is null ? "" : "&value=" + code)}"));
        return new { Result = "The form is filled in and shown below the answer. Nothing was sent: the person must open it, check it and send it.", To = found[0].FullName, Values = values.Select(v => v.In(people.IsBangla)) };
    }

    private object PrepareSuggestion([Description("A short title.")] string title, [Description("The suggestion in the words of the person.")] string text)
    {
        _forms.Clear();
        _forms.Add(new("suggestion", $"/engagement?tab=suggestions&title={Uri.EscapeDataString(Words.Cut(title, 200))}&text={Uri.EscapeDataString(Words.Cut(text, 1000))}"));
        return new { Result = "The form is filled in and shown below the answer. Nothing was sent: the person must open it, choose the subject, and send it with or without their name." };
    }
}
