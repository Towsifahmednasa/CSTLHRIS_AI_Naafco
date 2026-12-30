using System.Globalization;
using System.Text;
using Hrms.Contracts;
using Hrms.Platform;

namespace Hrms.Learning;

public enum QuestionType { SingleChoice, Checkboxes, Dropdown, TrueFalse, ShortAnswer, Paragraph, ChoiceGrid, CheckboxGrid, Matching, FillBlanks, Rating, FileUpload }
public enum Difficulty { Easy, Medium, Hard }

/// <summary>A question with its key. The key leaves the server only for a trainer, or after the exam when the rules of the exam say so.</summary>
/// <param name="Options">What can be chosen. In a matching question they are the right-hand side.</param>
/// <param name="Rows">The lines of a grid, the left-hand side of a matching question, or the names of the blanks.</param>
/// <param name="Right">For each row the right options. A question without rows has one row.</param>
/// <param name="Words">For each blank the accepted answers. For a short answer one list; when it is empty a person marks it.</param>
/// <param name="PartMarks">An answer that is partly right gets a part of the marks.</param>
/// <param name="Guide">For whoever marks: what a full answer holds.</param>
public sealed record QuestionData(
    QuestionType Type, string Text, List<string> Options, List<string> Rows, List<List<int>> Right, List<List<string>> Words, decimal Marks, bool PartMarks, string? Explanation, string? Guide,
    Difficulty Difficulty, List<string> Tags, bool IsRetired = false)
{
    public bool IsMarkedByPerson => Type is QuestionType.Paragraph or QuestionType.FileUpload || (Type == QuestionType.ShortAnswer && Words.All(w => w.Count == 0));

    /// <summary>A yes comes before a no, and a scale has its order.</summary>
    public bool CanShuffle => Type is not (QuestionType.TrueFalse or QuestionType.Rating);

    public QuestionData Checked()
    {
        List<string> Lines(List<string>? lines, int most) => (lines ?? []).Count > most ? throw Wrong() : (lines ?? []).Select(l => Platform.Words.Text(l, 500)).ToList();
        var q = this with
        {
            Text = Platform.Words.Text(Text, 4000), Options = Type switch { QuestionType.TrueFalse => ["True", "False"], QuestionType.ShortAnswer or QuestionType.Paragraph or QuestionType.FillBlanks or QuestionType.FileUpload => [], _ => Lines(Options, 20) },
            Rows = Type is QuestionType.ChoiceGrid or QuestionType.CheckboxGrid or QuestionType.Matching or QuestionType.FillBlanks ? Lines(Rows, 20) : [], Right = Right ?? [],
            Words = (Words ?? []).Select(w => (w ?? []).Where(x => !string.IsNullOrWhiteSpace(x)).Select(x => Platform.Words.Text(x)).ToList()).ToList(),
            Explanation = Platform.Words.Optional(Explanation, 2000), Guide = Platform.Words.Optional(Guide, 2000), Tags = (Tags ?? []).Where(t => !string.IsNullOrWhiteSpace(t)).Select(t => Platform.Words.Text(t, 50)).Distinct().Take(10).ToList(),
        };
        if (q.Marks is < 0 or > 100 || q.Marks != Math.Round(q.Marks, 2) || (q.Marks == 0 && Type != QuestionType.Rating))
            throw Wrong();
        bool Picks(int rows, bool one) => q.Right.Count == rows && q.Right.All(r => r.Distinct().Count() == r.Count && r.All(i => i >= 0 && i < q.Options.Count) && (one ? r.Count == 1 : r.Count >= 1));
        var isWhole = Type switch
        {
            QuestionType.SingleChoice or QuestionType.Dropdown or QuestionType.TrueFalse => q.Options.Count >= 2 && Picks(1, true),
            QuestionType.Checkboxes => q.Options.Count >= 2 && Picks(1, false),
            QuestionType.ChoiceGrid => q.Options.Count >= 2 && q.Rows.Count >= 1 && Picks(q.Rows.Count, true),
            // More on the right than on the left is a fair trap. The same one twice would be a riddle.
            QuestionType.Matching => q.Options.Count >= 2 && q.Rows.Count >= 2 && Picks(q.Rows.Count, true) && q.Right.Select(r => r[0]).Distinct().Count() == q.Rows.Count,
            QuestionType.CheckboxGrid => q.Options.Count >= 2 && q.Rows.Count >= 1 && Picks(q.Rows.Count, false),
            QuestionType.FillBlanks => q.Rows.Count >= 1 && q.Words.Count == q.Rows.Count && q.Words.All(w => w.Count > 0),
            QuestionType.ShortAnswer => q.Words.Count <= 1,
            QuestionType.Rating => q.Options.Count >= 2,
            _ => true,
        };
        if (!isWhole || q.Options.Distinct().Count() != q.Options.Count || q.Rows.Distinct().Count() != q.Rows.Count)
            throw Wrong();
        // What the type does not use is not kept, so that an old key cannot stay behind.
        return Type switch
        {
            QuestionType.SingleChoice or QuestionType.Dropdown or QuestionType.TrueFalse => q with { Rows = [], Words = [], PartMarks = false, Guide = null },
            QuestionType.Checkboxes => q with { Rows = [], Words = [], Guide = null },
            QuestionType.ChoiceGrid or QuestionType.CheckboxGrid or QuestionType.Matching => q with { Words = [], Guide = null },
            QuestionType.FillBlanks => q with { Options = [], Right = [], Guide = null },
            QuestionType.ShortAnswer => q with { Options = [], Right = [], Rows = [], PartMarks = false },
            QuestionType.Rating => q with { Rows = [], Right = [], Words = [], PartMarks = false, Guide = null },
            _ => q with { Options = [], Rows = [], Right = [], Words = [], PartMarks = false },
        };

        static DomainException Wrong() => new("training.question", "Complete the question: the choices, at least one right answer, and marks above 0.");
    }
}

public sealed class QuestionBank : TenantEntity
{
    public string Name { get; internal set; } = "";
    public string? About { get; internal set; }
}

public sealed class Question(Guid bankId) : TenantEntity
{
    public Guid BankId { get; internal set; } = bankId;
    [Sensitive] public QuestionData Data { get; internal set; } = null!;
}

/// <summary>When somebody who took part sees which answers were right.</summary>
public enum ShowRight { Never, AfterPassing, Always }

/// <param name="WrongPercent">So many percent of the marks of a question are taken away for a wrong answer.</param>
/// <param name="WaitHours">Between two attempts.</param>
/// <param name="LearnAgain">Whoever has used up all attempts goes through the content again and then may try again.</param>
public sealed record ExamRules(int Minutes, int PassPercent, int Attempts, int WrongPercent, bool ShuffleQuestions, bool ShuffleOptions, ShowRight ShowRight, int WaitHours, bool LearnAgain, string? Instructions);

/// <param name="Take">So many of the questions, drawn anew for each attempt. Empty: all.</param>
public sealed record ExamSection(Guid Id, string Title, string? About, List<Guid> QuestionIds, int? Take);

public sealed record ExamData(string Title, string? TitleBn, Guid? CourseId, bool IsRequired, bool IsRetired = false);

/// <param name="courseId">Without a training the exam stands alone.</param>
public sealed class Exam(string code) : TenantEntity
{
    public string Code { get; private set; } = code;
    public string Title { get; private set; } = "";
    public string? TitleBn { get; private set; }
    public Guid? CourseId { get; private set; }
    /// <summary>The training is finished only when this is passed.</summary>
    public bool IsRequired { get; private set; }
    public bool IsRetired { get; private set; }

    public string TitleIn(bool bangla) => bangla ? TitleBn ?? Title : Title;
    public void Set(ExamData d) => (Title, TitleBn, CourseId, IsRequired, IsRetired) = (Words.Text(d.Title), Words.Optional(d.TitleBn), d.CourseId, d.IsRequired && d.CourseId is not null, d.IsRetired);
}

public sealed record PaperQuestion(Guid Id, QuestionData Data);

public sealed class ExamVersion(Guid examId, int number) : TenantEntity
{
    public Guid ExamId { get; private set; } = examId;
    public int Number { get; private set; } = number;
    public ExamRules Rules { get; internal set; } = new(30, 60, 3, 0, true, true, ShowRight.AfterPassing, 0, false, null);
    public List<ExamSection> Sections { get; internal set; } = [];
    public VersionState State { get; internal set; }
    public Guid? RequestId { get; internal set; }
    public DateTimeOffset? PublishedAt { get; internal set; }
    /// <summary>The questions as they were when the version was sent for approval. A later change in the bank does not reach them.</summary>
    [Sensitive] public List<PaperQuestion> Questions { get; internal set; } = [];

    /// <summary>The most marks that one attempt can get.</summary>
    public decimal MarksOf(IReadOnlyDictionary<Guid, QuestionData> questions) => Sections.Sum(s =>
        s.QuestionIds.Select(q => questions.GetValueOrDefault(q)?.Marks ?? 0).Order().TakeLast(s.Take ?? s.QuestionIds.Count).Sum());
}

/// <summary>An exam is open to these people in this time. To give a training to somebody does not open its exam.</summary>
/// <param name="audience">Empty: whoever has the training.</param>
public sealed class ExamSchedule(Guid examId, DateTimeOffset from, DateTimeOffset? to, Audience? audience, string byName) : TenantEntity
{
    public Guid ExamId { get; private set; } = examId;
    public DateTimeOffset From { get; internal set; } = from;
    public DateTimeOffset? To { get; internal set; } = to;
    public Audience? Audience { get; internal set; } = audience;
    public string ByName { get; private set; } = byName;
    public bool IsCancelled { get; internal set; }
    public DateTimeOffset? ToldAt { get; internal set; }
    /// <summary>One entry for each attempt that a trainer gave somebody on top.</summary>
    public List<Guid> Extra { get; internal set; } = [];
}

/// <param name="Picks">For each row the chosen places, as the person saw them.</param>
public sealed record Answer(Guid Of, List<List<int>>? Picks, List<string>? Texts, Guid? FileId);

/// <param name="Order">Which option stood at each place.</param>
public sealed record AskedQuestion(Guid Id, Guid SectionId, List<int> Order);

/// <param name="Points">Empty while a person has to mark it.</param>
public sealed record QuestionMark(Guid Of, decimal? Points, string? Note, bool ByPerson = false);

public enum AttemptState { Running, Waiting, Marked }

public sealed class Attempt(Guid scheduleId, Guid examId, Guid versionId, Guid employmentId, Guid? enrolmentId, int number, DateTimeOffset at, DateTimeOffset endsAt, List<AskedQuestion> asked) : TenantEntity
{
    private Attempt() : this(default, default, default, default, null, 0, default, default, []) { }

    public Guid ScheduleId { get; private set; } = scheduleId;
    public Guid ExamId { get; private set; } = examId;
    public Guid VersionId { get; private set; } = versionId;
    public Guid EmploymentId { get; private set; } = employmentId;
    public Guid? EnrolmentId { get; private set; } = enrolmentId;
    public int Number { get; private set; } = number;
    public DateTimeOffset StartedAt { get; private set; } = at;
    public DateTimeOffset EndsAt { get; private set; } = endsAt;
    public DateTimeOffset? HandedInAt { get; internal set; }
    public List<AskedQuestion> Asked { get; private set; } = asked;
    [Sensitive] public List<QuestionMark> Marks { get; internal set; } = [];
    public AttemptState State { get; internal set; }
    public decimal? Score { get; internal set; }
    public decimal? Percent { get; internal set; }
    public bool? IsPassed { get; internal set; }
    public string? MarkedByName { get; internal set; }
    /// <summary>How often the person left the page. It proves nothing by itself.</summary>
    public int TimesAway { get; internal set; }
}

/// <summary>Kept apart from the attempt, because it is written again and again while the clock runs.</summary>
public sealed class AttemptAnswers(Guid attemptId) : TenantEntity, INotAudited
{
    public Guid AttemptId { get; private set; } = attemptId;
    public List<Answer> Answers { get; internal set; } = [];
    public DateTimeOffset SavedAt { get; internal set; }
}

public static class Marking
{
    /// <summary>The points for one answer, or null when a person has to mark it.</summary>
    public static decimal? Points(QuestionData q, List<int> order, Answer? answer, int wrongPercent)
    {
        var picks = q.Options.Count == 0 ? [] : (answer?.Picks ?? []).Select(row => row.Select(place => place >= 0 && place < order.Count ? order[place] : -1).ToHashSet()).ToList();
        var texts = answer?.Texts ?? [];
        // Nothing written is neither right nor wrong.
        if (picks.All(p => p.Count == 0) && texts.All(string.IsNullOrWhiteSpace) && answer?.FileId is null)
            return 0;
        if (q.IsMarkedByPerson)
            return null;
        var wrong = -Round(q.Marks * wrongPercent / 100);
        switch (q.Type)
        {
            case QuestionType.Rating:
                return q.Marks;
            case QuestionType.ShortAnswer:
                return q.Words[0].Any(w => Same(w, texts[0])) ? q.Marks : wrong;
            case QuestionType.FillBlanks:
                return Rows(q.Words.Count, i => q.Words[i].Any(w => Same(w, texts.ElementAtOrDefault(i))));
            case QuestionType.Checkboxes when q.PartMarks:
                var right = q.Right[0].ToHashSet();
                return Round(q.Marks * Math.Max(0, picks[0].Count(right.Contains) - picks[0].Count(p => !right.Contains(p))) / right.Count);
            default:
                return Rows(q.Right.Count, i => picks.ElementAtOrDefault(i)?.SetEquals(q.Right[i]) == true);
        }

        decimal Rows(int count, Func<int, bool> isRight)
        {
            var good = Enumerable.Range(0, count).Count(isRight);
            return good == count ? q.Marks : q.PartMarks ? Round(q.Marks * good / count) : wrong;
        }
    }

    private static decimal Round(decimal value) => Math.Round(value, 2, MidpointRounding.AwayFromZero);

    /// <summary>Capital letters, spaces and the kind of digits do not matter.</summary>
    public static bool Same(string expected, string? given) => Plain(expected) == Plain(given ?? "");

    private static string Plain(string text)
    {
        var result = new StringBuilder();
        foreach (var c in text.Normalize(NormalizationForm.FormKC).Trim())
        {
            if (char.IsWhiteSpace(c))
            {
                if (result.Length > 0 && result[^1] != ' ')
                    result.Append(' ');
            }
            else if (char.IsDigit(c))
                result.Append((int)CharUnicodeInfo.GetNumericValue(c));
            else
                result.Append(char.ToLowerInvariant(c));
        }
        return result.ToString().TrimEnd('.', ' ');
    }
}
