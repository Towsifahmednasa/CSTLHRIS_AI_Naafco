using Hrms.Contracts;
using Hrms.Platform;

namespace Hrms.Engagement;

public enum SurveyKind { Pulse, Engagement, Satisfaction, Feedback }
public enum SurveyState { Draft, Planned, Open, Closed }

/// <summary>Asks each person at a moment of their own, instead of everybody on one day.</summary>
public enum SurveyMoment { AfterJoining, BeforeLeaving }

/// <summary>Scale runs from 1, not at all, to 5, completely. Recommend runs from 0 to 10.</summary>
public enum AskKind { Scale, Recommend, YesNo, Choice, Choices, Text }

public enum Theme { Work, Manager, Team, Growth, Pay, Wellbeing, Company, Other }

public sealed record AskOption(string Id, string Text, string? TextBn);

/// <param name="Id">Stays the same when a survey is held again, so that the answers can be compared.</param>
public sealed record AskItem(string Id, AskKind Kind, string Text, string? TextBn, Theme Theme, bool IsRequired, List<AskOption>? Options);

/// <param name="Moment">Such a survey stays open for its whole period, and then begins a new one, so that its results come period by period.</param>
/// <param name="MomentDays">Days after the first working day, or before the last one.</param>
/// <param name="RepeatMonths">After it closes, the same survey opens again so many months after the last time.</param>
public sealed record SurveyData(
    string Title, string? TitleBn, string? About, string? AboutBn, SurveyKind Kind, bool IsAnonymous, List<AskItem> Questions, Audience Audience, DateOnly From, DateOnly To, int? RepeatMonths,
    SurveyMoment? Moment = null, int MomentDays = 0)
{
    public SurveyData Checked()
    {
        var ids = new HashSet<string>();
        string Known(string? id) => id is { Length: > 0 and <= 40 } && ids.Add(id) ? id : Guid.NewGuid().ToString("N")[..12];
        if (Questions is not { Count: >= 1 and <= 60 })
            throw new DomainException("survey.questions", "A survey needs 1 to 60 questions.");
        if (To < From || To.DayNumber - From.DayNumber > (Moment is null ? 180 : 366) || MomentDays is < 0 or > 365 || (Moment is { } m && !Enum.IsDefined(m)) || RepeatMonths is < 1 or > 24)
            throw new DomainException("survey.dates", "A survey is open for at most 180 days, and is repeated after 1 to 24 months.");
        return this with
        {
            To = PeriodEnd(From), MomentDays = Moment is null ? 0 : MomentDays, Title = Words.Text(Title), TitleBn = Words.Optional(TitleBn), About = Words.Optional(About, 2000), AboutBn = Words.Optional(AboutBn, 2000), Audience = (Audience ?? throw new DomainException("training.audience", "Choose who is meant.")).Checked(),
            Questions = Questions.Select(q => q with
            {
                Id = Known(q.Id), Text = Words.Text(q.Text, 500), TextBn = Words.Optional(q.TextBn, 500),
                Options = q.Kind is not (AskKind.Choice or AskKind.Choices) ? null : q.Options is { Count: >= 2 and <= 20 } options
                    ? options.Select(o => new AskOption(Known(o.Id), Words.Text(o.Text), Words.Optional(o.TextBn))).ToList()
                    : throw new DomainException("survey.options", "A question to choose from needs 2 to 20 options."),
            }).ToList(),
        };
    }

    /// <summary>Periods of a survey about a moment follow each other without a gap, or somebody would be missed.</summary>
    public DateOnly PeriodEnd(DateOnly from) => Moment is not null && RepeatMonths is { } months ? from.AddMonths(months).AddDays(-1) : from.AddDays(To.DayNumber - From.DayNumber);

    public string TitleIn(bool bangla) => bangla ? TitleBn ?? Title : Title;
}

/// <summary>What the comments say, first written by the assistant or by hand. A person has read and saved it.</summary>
public sealed record SurveySummary(List<SummaryTheme> Themes);
public sealed record SummaryTheme(string Name, string About, string? Idea);

public sealed class Survey(Guid? seriesId, SurveyData data, string byName) : TenantEntity
{
    private Survey() : this(null, null!, "") { }

    /// <summary>The first survey of a row of the same ones.</summary>
    public Guid? SeriesId { get; private set; } = seriesId;
    public SurveyData Data { get; internal set; } = data;
    public string ByName { get; private set; } = byName;
    public SurveyState State { get; internal set; } = SurveyState.Draft;

    /// <summary>As it was when the survey opened. To lower it later would break what people were promised.</summary>
    public int MinimumGroup { get; internal set; }
    public DateOnly? OpenedOn { get; internal set; }
    public DateOnly? ClosedOn { get; internal set; }

    /// <summary>Whoever was asked can read the overall result.</summary>
    public bool IsShared { get; internal set; }
    public SurveySummary? Summary { get; internal set; }

    public Guid Series => SeriesId ?? Id;
}

/// <summary>
/// That somebody was asked, and whether they have answered. It never points at the answers, and it is not in the audit log:
/// the moment of the change would tell which answers are theirs.
/// </summary>
public sealed class SurveyInvitation(Guid surveyId, Guid employmentId, Guid unitId, DateOnly? askedOn) : TenantEntity, INotAudited
{
    public Guid SurveyId { get; private set; } = surveyId;
    public Guid EmploymentId { get; private set; } = employmentId;
    public Guid UnitId { get; private set; } = unitId;
    public DateOnly? AskedOn { get; private set; } = askedOn;
    public bool IsAnswered { get; internal set; }
    public DateOnly? RemindedOn { get; internal set; }
}

/// <param name="Number">For Scale 1 to 5, for Recommend 0 to 10, for YesNo 1 or 0.</param>
public sealed record AskAnswer(string QuestionId, int? Number, List<string>? Picked, string? Text);

public enum Tenure { UnderOneYear, OneToThree, ThreeToFive, OverFive }

/// <summary>The answers of one person. In an anonymous survey nothing here tells whose they are or when they came.</summary>
public sealed class SurveyReply : TenantEntity, INotAudited
{
    private SurveyReply() { }

    public SurveyReply(Guid surveyId, Guid? employmentId, Guid unitId, Tenure tenure, List<AskAnswer> answers)
    {
        (SurveyId, EmploymentId, UnitId, Tenure, Answers) = (surveyId, employmentId, unitId, tenure, answers);
        HideTime();
    }

    public Guid SurveyId { get; private set; }
    /// <summary>Empty when the survey is anonymous.</summary>
    public Guid? EmploymentId { get; private set; }
    public Guid UnitId { get; private set; }
    public Tenure Tenure { get; private set; }
    public List<AskAnswer> Answers { get; private set; } = [];

    /// <summary>Only what the survey asks, and nothing required left out.</summary>
    public static List<AskAnswer> Checked(SurveyData survey, List<AskAnswer>? given)
    {
        var known = (given ?? []).Where(a => a.QuestionId is not null).DistinctBy(a => a.QuestionId).ToDictionary(a => a.QuestionId);
        var answers = new List<AskAnswer>();
        foreach (var q in survey.Questions)
        {
            var a = known.GetValueOrDefault(q.Id);
            var answer = q.Kind switch
            {
                AskKind.Text => Words.Optional(a?.Text, 4000) is { } text ? new AskAnswer(q.Id, null, null, text) : null,
                AskKind.Choice or AskKind.Choices => a?.Picked?.Distinct().ToList() is { Count: > 0 } picked
                    ? picked.All(p => q.Options!.Any(o => o.Id == p)) && (q.Kind == AskKind.Choices || picked.Count == 1) ? new(q.Id, null, picked, null) : throw Wrong() : null,
                _ => a?.Number is { } number ? number >= (q.Kind == AskKind.Scale ? 1 : 0) && number <= (q.Kind switch { AskKind.Scale => 5, AskKind.Recommend => 10, _ => 1 }) ? new(q.Id, number, null, null) : throw Wrong() : null,
            };
            if (answer is not null)
                answers.Add(answer);
            else if (q.IsRequired)
                throw new DomainException("survey.missing", "Answer the questions that are marked as required.");
        }
        return answers.Count > 0 ? answers : throw new DomainException("survey.missing", "Answer the questions that are marked as required.");

        static DomainException Wrong() => new("survey.answer", "An answer does not fit its question.");
    }

    public static Tenure TenureOf(DateOnly hired, DateOnly today) => today < hired.AddYears(1) ? Tenure.UnderOneYear : today < hired.AddYears(3) ? Tenure.OneToThree : today < hired.AddYears(5) ? Tenure.ThreeToFive : Tenure.OverFive;
}

/// <param name="Answers">How many answered it. Without the numbers when they are too few to show.</param>
/// <param name="Average">For Scale and Recommend.</param>
/// <param name="Favourable">Percent of 4 and 5 on a scale, or of yes.</param>
/// <param name="Promoters">Percent of 9 and 10 less percent of 0 to 6, for Recommend.</param>
/// <param name="Counts">How many chose each number or option.</param>
public sealed record AskResult(string QuestionId, int Answers, bool IsHidden, decimal? Average, int? Favourable, int? Promoters, Dictionary<string, int>? Counts);

public sealed record GroupResult<T>(T Group, int Answers, IReadOnlyDictionary<Theme, decimal> Themes);

/// <summary>What answers add up to, and what must stay hidden.</summary>
public static class SurveyMath
{
    /// <summary>
    /// The groups that can be shown. What is left out must be enough people together, or the total less the shown groups would tell
    /// their answers after all. If need be the next smallest group stays out as well.
    /// </summary>
    public static HashSet<T> Showable<T>(IReadOnlyDictionary<T, int> sizes, int least) where T : notnull
    {
        var shown = sizes.Where(s => s.Value >= least).OrderByDescending(s => s.Value).Select(s => s.Key).ToList();
        var hidden = sizes.Values.Sum() - shown.Sum(k => sizes[k]);
        while (hidden > 0 && hidden < least && shown.Count > 0)
        {
            hidden += sizes[shown[^1]];
            shown.RemoveAt(shown.Count - 1);
        }
        return [.. shown];
    }

    public static AskResult Of(AskItem question, IEnumerable<SurveyReply> replies, int least)
    {
        var answers = replies.Select(r => r.Answers.FirstOrDefault(a => a.QuestionId == question.Id)).OfType<AskAnswer>().ToList();
        if (answers.Count < least)
            return new(question.Id, answers.Count, true, null, null, null, null);
        if (question.Kind is AskKind.Text)
            return new(question.Id, answers.Count, false, null, null, null, null);
        if (question.Kind is AskKind.Choice or AskKind.Choices)
            return new(question.Id, answers.Count, false, null, null, null, question.Options!.ToDictionary(o => o.Id, o => answers.Count(a => a.Picked!.Contains(o.Id))));
        var numbers = answers.Select(a => a.Number!.Value).ToList();
        var steps = question.Kind switch { AskKind.Scale => Enumerable.Range(1, 5), AskKind.Recommend => Enumerable.Range(0, 11), _ => [1, 0] };
        return new(question.Id, numbers.Count, false, question.Kind == AskKind.YesNo ? null : Round(numbers.Average()),
            question.Kind switch { AskKind.Scale => Percent(numbers.Count(n => n >= 4), numbers.Count), AskKind.YesNo => Percent(numbers.Sum(), numbers.Count), _ => null },
            question.Kind == AskKind.Recommend ? (int)Math.Round(100m * (numbers.Count(n => n >= 9) - numbers.Count(n => n <= 6)) / numbers.Count, MidpointRounding.AwayFromZero) : null,
            steps.ToDictionary(n => n.ToString(), n => numbers.Count(x => x == n)));
    }

    /// <summary>The average of the scale questions of each theme, where enough people answered.</summary>
    public static Dictionary<Theme, decimal> Themes(SurveyData survey, IReadOnlyCollection<SurveyReply> replies, int least) =>
        survey.Questions.Where(q => q.Kind == AskKind.Scale).GroupBy(q => q.Theme)
            .Select(g => (g.Key, Means: Means(replies, g.Select(q => q.Id).ToHashSet()))).Where(t => t.Means.Count >= least).ToDictionary(t => t.Key, t => Round(t.Means.Average()));

    /// <summary>The same for each group, such as a department.</summary>
    public static List<GroupResult<T>> Groups<T>(SurveyData survey, IReadOnlyCollection<SurveyReply> replies, Func<SurveyReply, T> by, int least) where T : notnull
    {
        var groups = replies.GroupBy(by).ToDictionary(g => g.Key, g => g.ToList());
        var shown = Showable(groups.ToDictionary(g => g.Key, g => g.Value.Count), least);
        var results = shown.ToDictionary(g => g, _ => new Dictionary<Theme, decimal>());
        foreach (var theme in survey.Questions.Where(q => q.Kind == AskKind.Scale).GroupBy(q => q.Theme))
        {
            var ids = theme.Select(q => q.Id).ToHashSet();
            var means = groups.ToDictionary(g => g.Key, g => Means(g.Value, ids));
            foreach (var group in Showable(means.ToDictionary(m => m.Key, m => m.Value.Count), least).Where(shown.Contains))
                results[group][theme.Key] = Round(means[group].Average());
        }
        return shown.Select(g => new GroupResult<T>(g, groups[g].Count, results[g])).ToList();
    }

    /// <summary>One number for the whole survey: the percent of 4 and 5 over all scale questions.</summary>
    public static int? Score(SurveyData survey, IReadOnlyCollection<SurveyReply> replies, int least)
    {
        var ids = survey.Questions.Where(q => q.Kind == AskKind.Scale).Select(q => q.Id).ToHashSet();
        var numbers = replies.SelectMany(r => r.Answers).Where(a => ids.Contains(a.QuestionId)).Select(a => a.Number!.Value).ToList();
        return Means(replies, ids).Count < least ? null : Percent(numbers.Count(n => n >= 4), numbers.Count);
    }

    /// <summary>One mean for each person, so that nobody counts double.</summary>
    private static List<decimal> Means(IEnumerable<SurveyReply> replies, HashSet<string> questions) =>
        replies.Select(r => r.Answers.Where(a => questions.Contains(a.QuestionId)).Select(a => (decimal)a.Number!.Value).ToList()).Where(n => n.Count > 0).Select(n => n.Average()).ToList();

    private static decimal Round(decimal value) => Math.Round(value, 1, MidpointRounding.AwayFromZero);
    private static decimal Round(double value) => Round((decimal)value);
    public static int Percent(int part, int whole) => whole == 0 ? 0 : (int)Math.Round(100m * part / whole, MidpointRounding.AwayFromZero);
}

/// <summary>Questions that suit most companies, to begin with. The customer changes them as they like.</summary>
public static class StarterQuestions
{
    public static List<AskItem> For(SurveyKind kind, SurveyMoment? moment = null) => moment switch
    {
        SurveyMoment.AfterJoining => [Welcome, AsTold, Ready, Helped, TeamWork, Future, Change],
        SurveyMoment.BeforeLeaving => [Respect, Fair, Balance, Learn, Trust, Recommend, Good, Change],
        _ => For(kind),
    };

    private static List<AskItem> For(SurveyKind kind) => kind switch
    {
        SurveyKind.Pulse => [Mood, Load, Recommend, Change],
        SurveyKind.Engagement => [Proud, Clear, Tools, Load, Helped, Respect, TeamWork, Learn, Future, Fair, Balance, Trust, Recommend, Good, Change],
        SurveyKind.Satisfaction => [Mood, Tools, Fair, Balance, Respect, Recommend, Change],
        _ => [Good, Change],
    };

    private static AskItem Scale(string id, Theme theme, string text, string bangla) => new(id, AskKind.Scale, text, bangla, theme, true, null);
    private static readonly AskItem Mood = Scale("mood", Theme.Wellbeing, "I am content with my work these days.", "ইদানীং আমি আমার কাজ নিয়ে সন্তুষ্ট।");
    private static readonly AskItem Welcome = Scale("welcome", Theme.Team, "I felt welcome from the first day.", "প্রথম দিন থেকেই আমাকে আপন করে নেওয়া হয়েছে।");
    private static readonly AskItem AsTold = Scale("astold", Theme.Work, "The job is what I was told before I joined.", "যোগ দেওয়ার আগে কাজ সম্পর্কে যা বলা হয়েছিল, কাজটা তেমনই।");
    private static readonly AskItem Ready = Scale("ready", Theme.Work, "My place, tools and access were ready when I came.", "যোগ দেওয়ার সময় আমার বসার জায়গা, যন্ত্রপাতি ও অ্যাকসেস তৈরি ছিল।");
    private static readonly AskItem Proud = Scale("proud", Theme.Company, "I am proud to work here.", "এখানে কাজ করে আমি গর্বিত।");
    private static readonly AskItem Clear = Scale("clear", Theme.Work, "I know what is expected of me.", "আমার কাছে কী প্রত্যাশা করা হয় তা আমি জানি।");
    private static readonly AskItem Tools = Scale("tools", Theme.Work, "I have what I need to do my work well.", "কাজ ভালোভাবে করার জন্য যা দরকার তা আমার আছে।");
    private static readonly AskItem Load = Scale("load", Theme.Wellbeing, "My workload can be managed.", "আমার কাজের চাপ সামলানোর মতো।");
    private static readonly AskItem Helped = Scale("helped", Theme.Manager, "My manager helps me when I need it.", "দরকার হলে আমার ম্যানেজার আমাকে সাহায্য করেন।");
    private static readonly AskItem Respect = Scale("respect", Theme.Manager, "My manager treats people fairly and with respect.", "আমার ম্যানেজার সবার সঙ্গে ন্যায্য ও সম্মানজনক আচরণ করেন।");
    private static readonly AskItem TeamWork = Scale("team", Theme.Team, "In my team we help each other.", "আমাদের দলে আমরা একে অন্যকে সাহায্য করি।");
    private static readonly AskItem Learn = Scale("learn", Theme.Growth, "I can learn and grow here.", "এখানে আমি শিখতে ও এগোতে পারি।");
    private static readonly AskItem Future = Scale("future", Theme.Growth, "I see a future for myself in this company.", "এই প্রতিষ্ঠানে আমি নিজের ভবিষ্যৎ দেখতে পাই।");
    private static readonly AskItem Fair = Scale("fair", Theme.Pay, "My pay and benefits are fair for what I do.", "আমার কাজের তুলনায় বেতন ও সুবিধা ন্যায্য।");
    private static readonly AskItem Balance = Scale("balance", Theme.Wellbeing, "Work leaves me enough time for my life.", "কাজের পরেও নিজের জীবনের জন্য যথেষ্ট সময় পাই।");
    private static readonly AskItem Trust = Scale("trust", Theme.Company, "I trust the people who lead the company.", "যাঁরা প্রতিষ্ঠান চালান তাঁদের ওপর আমার আস্থা আছে।");
    private static readonly AskItem Recommend = new("recommend", AskKind.Recommend, "How likely are you to recommend this company as a place to work?", "কাজের জায়গা হিসেবে এই প্রতিষ্ঠানের কথা অন্যকে বলার সম্ভাবনা কতটা?", Theme.Company, true, null);
    private static readonly AskItem Good = new("good", AskKind.Text, "What works well here and should stay?", "এখানে কোন জিনিসটা ভালো চলছে, যা থাকা উচিত?", Theme.Other, false, null);
    private static readonly AskItem Change = new("change", AskKind.Text, "What one thing should we change first?", "কোন একটা জিনিস আমাদের সবার আগে বদলানো উচিত?", Theme.Other, false, null);
}
