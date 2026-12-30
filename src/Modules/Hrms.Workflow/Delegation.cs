using Hrms.Contracts;
using Hrms.Platform;
using Microsoft.EntityFrameworkCore;

namespace Hrms.Workflow;

/// <summary>
/// For some days another person decides what waits for this one. It is never deleted, so that later everybody
/// can see who was allowed to decide for whom.
/// </summary>
public sealed class Delegation : TenantEntity
{
    private Delegation() { }

    /// <param name="withRoles">Also what waits for the roles of the person, not only for the person. Nobody else may give those away.</param>
    public Delegation(AccountInfo from, AccountInfo to, DateOnly start, DateOnly end, string? note, bool withRoles, DateOnly today, ICurrentUser by)
    {
        if (from.UserId == to.UserId || (from.EmploymentId is { } id && id == to.EmploymentId))
            throw new DomainException("delegation.self", "Choose somebody else.");
        if (start < today || end < start || end > start.AddYears(1))
            throw new DomainException("delegation.dates", "Give days from today on, for one year at most.");
        if (note?.Length > 200)
            throw new DomainException("text.invalid", "The note may hold 200 characters.");
        (FromUserId, FromName, ToUserId, ToName) = (from.UserId, from.Name, to.UserId, to.Name);
        (Start, End, Note, WithRoles, MadeByName) = (start, end, string.IsNullOrWhiteSpace(note) ? null : note.Trim(), withRoles, by.DisplayName);
    }

    public string FromUserId { get; private set; } = "";
    public string FromName { get; private set; } = "";
    public string ToUserId { get; private set; } = "";
    public string ToName { get; private set; } = "";
    public DateOnly Start { get; private set; }
    public DateOnly End { get; private set; }
    public string? Note { get; private set; }
    public bool WithRoles { get; private set; }
    public string MadeByName { get; private set; } = "";
    public DateTimeOffset? EndedAt { get; private set; }

    public void Stop(DateTimeOffset now) => EndedAt ??= now;
}

/// <summary>A line in somebody's list of news.</summary>
public sealed class Notification : TenantEntity, INotAudited
{
    private Notification() { }

    internal Notification(string userId, Notice notice, DateTimeOffset at) =>
        (UserId, Kind, Topic, Name, Link, At) = (userId, notice.Kind, notice.Topic, notice.Name, notice.Link, at);

    public string UserId { get; private set; } = "";
    public string Kind { get; private set; } = "";
    public string Topic { get; private set; } = "";
    public string Name { get; private set; } = "";
    public string Link { get; private set; } = "";
    public DateTimeOffset At { get; private set; }
    public DateTimeOffset? ReadAt { get; internal set; }
}

internal static class NotificationFilter
{
    /// <summary>Without news about pages of a part that the company has switched off: nobody could open them.</summary>
    public static IQueryable<Notification> ThatOpen(this IQueryable<Notification> news, IReadOnlySet<string> off)
    {
        foreach (var page in Areas.All.Where(a => off.Contains(a.Key)).SelectMany(a => a.Pages))
            news = news.Where(n => n.Link != page && !n.Link.StartsWith(page + "/") && !n.Link.StartsWith(page + "?"));
        return news;
    }
}

internal sealed class Notifications(HrmsDbContext db, IAccountDirectory accounts, TimeProvider clock) : INotifications
{
    public async Task SendAsync(Notice notice, IReadOnlyCollection<Guid> employmentIds, CancellationToken ct) =>
        Send(notice, (await accounts.FindAsync(employmentIds, [], ct)).Select(a => a.UserId).ToList());

    public void Send(Notice notice, IReadOnlyCollection<string> userIds) =>
        db.AddRange(userIds.Distinct().Select(id => new Notification(id, notice, clock.GetUtcNow())));

    public async Task SendUnlessUnreadAsync(Notice notice, IReadOnlyCollection<string> userIds, CancellationToken ct)
    {
        var unread = await db.Set<Notification>().Where(n => userIds.Contains(n.UserId) && n.Kind == notice.Kind && n.Link == notice.Link && n.ReadAt == null)
            .Select(n => n.UserId).ToListAsync(ct);
        Send(notice, userIds.Except(unread).ToList());
    }
}
