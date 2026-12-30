using Hrms.Platform;

namespace Hrms.Recruitment;

/// <summary>A test that the candidate has to do, and what came of it.</summary>
public sealed class Assessment : TenantEntity
{
    private Assessment() { }

    public Assessment(Guid applicationId, string? title, string? instructions, DateOnly? dueOn, int maxScore, int passScore)
    {
        if (string.IsNullOrWhiteSpace(title) || title.Length > 200 || instructions?.Length > 2000)
            throw new DomainException("assessment.text", "Give the test a name of up to 200 characters.");
        if (maxScore is < 1 or > 1000 || passScore < 0 || passScore > maxScore)
            throw new DomainException("assessment.score", "The score must lie between 0 and the highest score.");
        (ApplicationId, Title, Instructions, DueOn, MaxScore, PassScore) =
            (applicationId, title.Trim(), string.IsNullOrWhiteSpace(instructions) ? null : instructions.Trim(), dueOn, maxScore, passScore);
    }

    public Guid ApplicationId { get; private set; }
    public string Title { get; private set; } = "";
    public string? Instructions { get; private set; }
    public DateOnly? DueOn { get; private set; }
    public int MaxScore { get; private set; }
    public int PassScore { get; private set; }
    [Sensitive] public decimal? Score { get; private set; }
    [Sensitive] public string? Comment { get; private set; }
    public DateTimeOffset? ScoredAt { get; private set; }
    public string? ScoredByName { get; private set; }

    /// <summary>Whether it was passed says something about the test. It decides nothing.</summary>
    public bool? IsPassed => Score is null ? null : Score >= PassScore;

    public void Mark(decimal score, string? comment, ICurrentUser user, DateTimeOffset now)
    {
        if (score < 0 || score > MaxScore)
            throw new DomainException("assessment.score", "The score must lie between 0 and the highest score.");
        if (comment?.Length > 2000)
            throw new DomainException("assessment.text", "The comment may hold 2000 characters.");
        (Score, Comment, ScoredAt, ScoredByName) = (score, string.IsNullOrWhiteSpace(comment) ? null : comment.Trim(), now, user.DisplayName);
    }

    public void Forget() => (Score, Comment) = (null, null);
}

public enum CheckKind { Reference, Employment, Education, Background }

public enum CheckState { Open, Clear, Concern }

/// <summary>Asking a former employer or a school about the candidate. Never without the candidate's own permission for it.</summary>
public sealed class CandidateCheck : TenantEntity
{
    private CandidateCheck() { }

    public CandidateCheck(Guid applicationId, CheckKind kind, string? contact, bool consent, DateTimeOffset now)
    {
        if (!consent)
            throw new DomainException("check.consent", "The candidate must agree to this check first.");
        if (!Enum.IsDefined(kind) || string.IsNullOrWhiteSpace(contact) || contact.Length > 500)
            throw new DomainException("check.contact", "Say who is asked, in up to 500 characters.");
        (ApplicationId, Kind, Contact, ConsentAt) = (applicationId, kind, contact.Trim(), now);
    }

    public Guid ApplicationId { get; private set; }
    public CheckKind Kind { get; private set; }
    [Sensitive] public string Contact { get; private set; } = "";
    public DateTimeOffset ConsentAt { get; private set; }
    public CheckState State { get; private set; }
    [Sensitive] public string? Notes { get; private set; }
    public DateTimeOffset? DoneAt { get; private set; }
    public string? DoneByName { get; private set; }

    public void Finish(CheckState state, string? notes, ICurrentUser user, DateTimeOffset now)
    {
        if (state is not (CheckState.Clear or CheckState.Concern) || string.IsNullOrWhiteSpace(notes) || notes.Length > 2000)
            throw new DomainException("check.notes", "Say what was found, in up to 2000 characters.");
        (State, Notes, DoneAt, DoneByName) = (state, notes.Trim(), now, user.DisplayName);
    }
}

/// <summary>How this customer hires: the career page and the wording of the offer letter. One row for each customer.</summary>
public sealed class HiringSettings : TenantEntity
{
    /// <summary>The page stays closed until HR opens it.</summary>
    public bool IsCareerPageOn { get; private set; }
    public string? Intro { get; private set; }
    public string? IntroBn { get; private set; }
    public string? Letter { get; private set; }
    public string? LetterBn { get; private set; }

    public void Set(bool isOn, string? intro, string? introBn, string? letter, string? letterBn)
    {
        if (new[] { intro, introBn, letter, letterBn }.Any(t => t?.Length > 8000))
            throw new DomainException("settings.text", "Each text may hold 8000 characters.");
        (IsCareerPageOn, Intro, IntroBn, Letter, LetterBn) = (isOn, Text(intro), Text(introBn), Text(letter), Text(letterBn));
    }

    private static string? Text(string? text) => string.IsNullOrWhiteSpace(text) ? null : text.Trim();

    public const string DefaultLetter = """
        Date: {today}

        Dear {candidate},

        We are pleased to offer you the position of {position} in the {department} department of {company}.

        Your first working day will be {start}, and you will report to {manager}. Your gross monthly salary will be {salary}.

        {terms}

        This offer depends on the documents that you bring on your first day. The company's policies apply to your employment.

        Please tell us by {answerBy} whether you accept, and return a signed copy of this letter.

        We look forward to working with you.


        For {company}


        ______________________


        I accept this offer.


        ______________________
        {candidate}
        """;

    public const string DefaultLetterBn = """
        তারিখ: {today}

        প্রিয় {candidate},

        আমরা আনন্দের সঙ্গে আপনাকে {company}-এর {department} বিভাগে {position} পদে নিয়োগের প্রস্তাব দিচ্ছি।

        আপনার প্রথম কর্মদিবস {start} এবং আপনি {manager}-এর অধীনে কাজ করবেন। আপনার মাসিক মোট বেতন হবে {salary}।

        {terms}

        প্রথম দিনে আপনার আনা কাগজপত্র ঠিক থাকলে এই প্রস্তাব কার্যকর হবে। আপনার চাকরিতে প্রতিষ্ঠানের নীতিমালা প্রযোজ্য হবে।

        আপনি প্রস্তাবটি গ্রহণ করছেন কি না, তা {answerBy} তারিখের মধ্যে জানান এবং এই চিঠির স্বাক্ষর করা একটি কপি ফেরত দিন।

        আপনার সঙ্গে কাজ করার অপেক্ষায় রইলাম।


        {company}-এর পক্ষে


        ______________________


        আমি এই প্রস্তাব গ্রহণ করছি।


        ______________________
        {candidate}
        """;
}
