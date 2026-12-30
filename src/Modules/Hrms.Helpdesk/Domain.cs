using Hrms.Platform;

namespace Hrms.Helpdesk;

public enum TicketState { New, Working, Waiting, Solved, Closed }
public enum Priority { Low, Normal, High, Urgent }

/// <summary>Something HR can be asked for.</summary>
/// <param name="AnswerHours">Working hours until the first answer, at normal priority.</param>
/// <param name="SolveHours">Working hours until it is solved, at normal priority.</param>
/// <param name="IsConfidential">Only its helpers and the head of HR read these tickets.</param>
/// <param name="Helpers">Accounts that answer it. With none, everybody in the helpdesk does.</param>
/// <param name="SharesOut">A new ticket goes at once to the helper with the fewest open ones.</param>
public sealed record CategoryData(string Name, string? NameBn, string? About, string? AboutBn, int AnswerHours, int SolveHours, bool IsConfidential, List<string> Helpers, bool SharesOut, bool IsRetired = false)
{
    public string In(bool bangla) => bangla ? NameBn ?? Name : Name;
    public string? AboutIn(bool bangla) => bangla ? AboutBn ?? About : About;

    public CategoryData Checked() => AnswerHours is < 1 or > 1000 || SolveHours < AnswerHours || SolveHours > 5000 || Helpers?.Count > 50 || (IsConfidential && Helpers is not { Count: > 0 })
        ? throw new DomainException("help.category", "Check the hours. A confidential subject needs at least one helper.")
        : this with { Name = Words.Text(Name, 100), NameBn = Words.Optional(NameBn, 100), About = Words.Optional(About, 1000), AboutBn = Words.Optional(AboutBn, 1000), Helpers = Helpers?.Distinct().ToList() ?? [] };
}

public sealed class Category(CategoryData data) : TenantEntity
{
    private Category() : this(null!) { }

    public CategoryData Data { get; internal set; } = data;
}

/// <param name="CloseDays">A solved ticket closes after so many days without a word. Until then the person can open it again.</param>
/// <param name="EmailCategoryId">What an email to the mailbox of HR is taken for. Null: the mailbox is not read.</param>
public sealed record HelpdeskSettingsData(TimeOnly Opens, TimeOnly Closes, int CloseDays, Guid? EmailCategoryId = null);

public sealed class HelpdeskSettings(HelpdeskSettingsData data) : TenantEntity
{
    private HelpdeskSettings() : this(null!) { }

    public HelpdeskSettingsData Data { get; private set; } = data;

    public void Set(HelpdeskSettingsData d) => Data = d.Opens < d.Closes && d.CloseDays is >= 1 and <= 90 ? d : throw new DomainException("help.settings", "Check the hours and the days.");
}

public enum TicketChannel { Web, Phone, Email, Visit }
public enum TicketReach { One, Team, Everybody }

/// <summary>What helps to answer it without asking back.</summary>
/// <param name="Reach">For how many people it matters.</param>
/// <param name="FollowUpOn">When the helper wants to look at it again.</param>
public sealed record TicketMore(TicketChannel Channel = TicketChannel.Web, TicketReach Reach = TicketReach.One, string? Phone = null, string? Place = null, string? BestTime = null, DateOnly? NeededBy = null, DateOnly? FollowUpOn = null)
{
    public TicketMore Checked() => this with { Phone = Words.Optional(Phone, 50), Place = Words.Optional(Place), BestTime = Words.Optional(BestTime) };
}

/// <summary>A question or a wish of an employee. Times are those on the wall at the customer.</summary>
public sealed class Ticket : TenantEntity
{
    private Ticket() { }

    public Ticket(string number, Guid requesterId, string? sentByName, Guid categoryId, Priority priority, string subject, DateTime at) =>
        (Number, RequesterId, SentByName, CategoryId, Priority, Subject, At) = (number, requesterId, sentByName, categoryId, priority, subject, at);

    public string Number { get; private set; } = "";
    public Guid RequesterId { get; private set; }

    /// <summary>Who wrote it down for the employee, for example after a call.</summary>
    public string? SentByName { get; private set; }
    public Guid CategoryId { get; internal set; }
    public Priority Priority { get; internal set; }
    [Sensitive] public string Subject { get; private set; } = "";
    public TicketMore More { get; internal set; } = new();
    public DateTime At { get; private set; }
    public TicketState State { get; internal set; } = TicketState.New;
    public string? HelperUserId { get; internal set; }
    public string? HelperName { get; internal set; }

    public DateTime AnswerDue { get; internal set; }
    public DateTime SolveDue { get; internal set; }
    public DateTime? AnsweredAt { get; internal set; }
    public DateTime? SolvedAt { get; internal set; }

    /// <summary>Since when an answer of the employee is missing. That time does not count.</summary>
    public DateTime? WaitingSince { get; internal set; }

    /// <summary>The helpers were told that no answer was given in time, and the head of HR that it was not solved in time.</summary>
    public bool ToldAnswerLate { get; internal set; }
    public bool ToldSolveLate { get; internal set; }
    public int Reopened { get; internal set; }

    /// <summary>1 to 5, from the employee.</summary>
    public int? Rating { get; internal set; }
    [Sensitive] public string? RatingNote { get; internal set; }

    public bool IsOver => State is TicketState.Solved or TicketState.Closed;
    public bool IsAnswerLate(DateTime now) => (AnsweredAt ?? (IsOver ? SolvedAt : null) ?? now) > AnswerDue;
    public bool IsSolveLate(DateTime now) => (SolvedAt ?? WaitingSince ?? now) > SolveDue;
}

public enum TicketEntryKind { Message, Note, Step }

/// <summary>What was written and done, in order. Notes are only for the helpers.</summary>
public sealed class TicketEntry(Guid ticketId, int order, TicketEntryKind kind, bool isFromRequester, string byName, DateTime at, string text, Guid? fileId) : TenantEntity, INotAudited
{
    public Guid TicketId { get; private set; } = ticketId;
    public int Order { get; private set; } = order;
    public TicketEntryKind Kind { get; private set; } = kind;
    public bool IsFromRequester { get; private set; } = isFromRequester;
    public string ByName { get; private set; } = byName;
    public DateTime At { get; private set; } = at;

    /// <summary>For a step its name, such as "Solved".</summary>
    public string Text { get; private set; } = text;
    public Guid? FileId { get; private set; } = fileId;
}

public sealed class TicketFile(Guid ticketId, string name, string contentType, byte[] content) : TenantEntity, INotAudited
{
    public Guid TicketId { get; private set; } = ticketId;
    public string Name { get; private set; } = name;
    public string ContentType { get; private set; } = contentType;
    public byte[] Content { get; private set; } = content;
}

/// <summary>Words that helpers use again and again. {name}, {number} and {helper} are filled in.</summary>
/// <param name="CategoryId">Only for this subject. Null: for all.</param>
public sealed record ReplyData(string Name, string Text, string? TextBn, Guid? CategoryId)
{
    public ReplyData Checked() => this with { Name = Words.Text(Name, 100), Text = Words.Text(Text, 4000), TextBn = Words.Optional(TextBn, 4000) };
}

public sealed class Reply(ReplyData data) : TenantEntity
{
    private Reply() : this(null!) { }

    public ReplyData Data { get; internal set; } = data;
}

/// <summary>An answer to something many people ask.</summary>
public sealed record ArticleData(Guid? CategoryId, string Title, string? TitleBn, string Text, string? TextBn, bool IsPublished)
{
    public string TitleIn(bool bangla) => bangla ? TitleBn ?? Title : Title;
    public string TextIn(bool bangla) => bangla ? TextBn ?? Text : Text;

    public ArticleData Checked() => this with { Title = Words.Text(Title), TitleBn = Words.Optional(TitleBn), Text = Words.Text(Text, 8000), TextBn = Words.Optional(TextBn, 8000) };
}

public sealed class Article(ArticleData data) : TenantEntity
{
    private Article() : this(null!) { }

    public ArticleData Data { get; private set; } = data;
    public DateOnly ChangedOn { get; private set; }
    public string ChangedBy { get; private set; } = "";

    public void Set(ArticleData data, string by, DateOnly on) => (Data, ChangedBy, ChangedOn) = (data.Checked(), by, on);
}

public sealed class ArticleVote(Guid articleId, Guid employmentId) : TenantEntity, INotAudited
{
    public Guid ArticleId { get; private set; } = articleId;
    public Guid EmploymentId { get; private set; } = employmentId;
    public bool Helped { get; internal set; }
}
