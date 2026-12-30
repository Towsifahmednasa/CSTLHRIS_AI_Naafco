using Hrms.Contracts;
using Hrms.Platform;
using Microsoft.EntityFrameworkCore;

namespace Hrms.Engagement;

public enum SuggestionState { New, Reviewing, Planned, Done, Declined }

/// <summary>An idea for the company. Without a name nothing in the database tells whose it is.</summary>
public sealed class Suggestion : TenantEntity, IFromAnybody
{
    private Suggestion() { }

    public Suggestion(Guid? authorId, string subjectCode, string title, string text, DateOnly on)
    {
        (AuthorId, SubjectCode, Title, Text, On) = (authorId, subjectCode, title, text, on);
        HidesAuthor = authorId is null;
        if (HidesAuthor)
            HideTime();
    }

    public Guid? AuthorId { get; private set; }
    public string SubjectCode { get; private set; } = "";
    public string Title { get; private set; } = "";
    public string Text { get; private set; } = "";
    public DateOnly On { get; private set; }
    public SuggestionState State { get; internal set; } = SuggestionState.New;

    /// <summary>HR has read it, and everybody may now read it and vote for it.</summary>
    public bool IsPublished { get; internal set; }
    public string? Answer { get; internal set; }
    public string? AnsweredBy { get; internal set; }
    public DateOnly? AnsweredOn { get; internal set; }

    /// <summary>Only while it is being sent. Not a column.</summary>
    public bool HidesAuthor { get; }
}

public sealed class SuggestionVote(Guid suggestionId, Guid employmentId) : TenantEntity, INotAudited
{
    public Guid SuggestionId { get; private set; } = suggestionId;
    public Guid EmploymentId { get; private set; } = employmentId;
}

public sealed record SuggestionBody(string SubjectCode, string Title, string Text, bool IsAnonymous);
public sealed record SuggestionAnswerBody(SuggestionState State, string? Answer, bool IsPublished);

public sealed class SuggestionService(HrmsDbContext db, ICurrentUser user, BusinessCalendar calendar, People people, INotifications notifications, IAccountDirectory accounts)
{
    private const string Page = "/engagement?tab=suggestions";

    public async Task<Guid> SendAsync(SuggestionBody body, CancellationToken ct)
    {
        var (me, settings) = (await people.MeAsync(ct), await people.SettingsAsync(ct));
        if (!settings.Subjects.Any(s => s.Code == body.SubjectCode && !s.IsRetired))
            throw new DomainException("suggestion.subject", "Choose a subject.");
        if (body.IsAnonymous && !settings.AnonymousSuggestions)
            throw new DomainException("suggestion.name_needed", "Suggestions are sent with a name in this company.");
        var suggestion = new Suggestion(body.IsAnonymous ? null : me.Id, body.SubjectCode, Words.Text(body.Title), Words.Text(body.Text, 4000), calendar.Today);
        db.Add(suggestion);
        await notifications.SendUnlessUnreadAsync(new("SuggestionNew", "", suggestion.Title, Page), (await accounts.FindAsync([], [Roles.HrAdmin, Roles.HrHead], ct)).Select(a => a.UserId).ToList(), ct);
        await db.SaveChangesAsync(ct);
        return suggestion.Id;
    }

    /// <summary>What everybody may read, what I sent, and for HR all of them.</summary>
    public IQueryable<Suggestion> Visible()
    {
        var all = db.Set<Suggestion>().AsNoTracking();
        return user.IsHr() ? all : all.Where(s => s.IsPublished || (s.AuthorId != null && s.AuthorId == user.EmploymentId));
    }

    public async Task AnswerAsync(Guid id, SuggestionAnswerBody body, CancellationToken ct)
    {
        people.RequireHr();
        var suggestion = await db.Set<Suggestion>().SingleOrDefaultAsync(s => s.Id == id, ct) ?? throw new NotFoundException("Suggestion");
        var answer = Words.Optional(body.Answer, 2000);
        if (answer is null && body.State is SuggestionState.Done or SuggestionState.Declined)
            throw new DomainException("suggestion.answer", "Write an answer when a suggestion is carried out or declined.");
        var isNews = answer != suggestion.Answer || body.State != suggestion.State;
        (suggestion.State, suggestion.IsPublished) = (body.State, body.IsPublished);
        if (answer != suggestion.Answer)
            (suggestion.Answer, suggestion.AnsweredBy, suggestion.AnsweredOn) = (answer, user.DisplayName, calendar.Today);
        if (isNews && suggestion.AuthorId is { } author)
            await notifications.SendAsync(new("SuggestionAnswered", "", suggestion.Title, Page), [author], ct);
        await db.SaveChangesAsync(ct);
    }

    public async Task<bool> VoteAsync(Guid id, CancellationToken ct)
    {
        var me = await people.MeAsync(ct);
        if (!await db.Set<Suggestion>().AnyAsync(s => s.Id == id && s.IsPublished, ct))
            throw new NotFoundException("Suggestion");
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await db.HoldAsync($"vote:{me.Id}", ct);
        var had = await db.Set<SuggestionVote>().SingleOrDefaultAsync(v => v.SuggestionId == id && v.EmploymentId == me.Id, ct);
        if (had is null)
            db.Add(new SuggestionVote(id, me.Id));
        else
            db.Remove(had);
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return had is null;
    }
}
