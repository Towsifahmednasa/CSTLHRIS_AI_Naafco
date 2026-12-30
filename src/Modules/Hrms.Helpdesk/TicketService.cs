using Hrms.Contracts;
using Hrms.Platform;
using Microsoft.EntityFrameworkCore;

namespace Hrms.Helpdesk;

/// <param name="ForId">The employee, when a helper writes it down for somebody.</param>
public sealed record TicketBody(Guid CategoryId, Priority Priority, string Subject, string Text, Guid? ForId = null, TicketMore? More = null);

/// <param name="Then">What a helper's answer does to the ticket: it is solved, or it waits for the employee.</param>
public sealed record TicketMessageBody(string? Text, bool IsNote = false, TicketState? Then = null);
public sealed record TicketWorkBody(Guid? CategoryId, Priority? Priority, string? HelperUserId, DateOnly? FollowUpOn = null, bool NoFollowUp = false);
public sealed record TicketRatingBody(int Stars, string? Note);

public sealed class TicketService(
    HrmsDbContext db, ICurrentUser user, BusinessCalendar calendar, IEmployeeDirectory employees, IWorkDays workDays, INotifications notifications, IAccountDirectory accounts) : IBackgroundWork
{
    private IReadOnlyDictionary<Guid, Category>? _categories;

    private static string Page(Guid id) => $"/helpdesk/tickets/{id}";

    /// <summary>Answers everything that is not confidential.</summary>
    public bool IsHelper => user.IsHr() || user.IsInRole(Roles.Helpdesk);
    public bool IsBangla => user.Language == "bn";

    public async Task<IReadOnlyDictionary<Guid, Category>> CategoriesAsync(CancellationToken ct) => _categories ??= await db.Set<Category>().AsNoTracking().ToDictionaryAsync(c => c.Id, ct);
    public async Task<HelpdeskSettingsData> SettingsAsync(CancellationToken ct) => (await db.Set<HelpdeskSettings>().AsNoTracking().SingleAsync(ct)).Data;

    private bool MayHelp(CategoryData c) => c.Helpers.Contains(user.UserId) || (c.IsConfidential ? user.IsInRole(Roles.HrHead) : IsHelper);

    /// <summary>The subjects that the caller answers.</summary>
    public async Task<List<Guid>> MineToHelpAsync(CancellationToken ct) => (await CategoriesAsync(ct)).Values.Where(c => MayHelp(c.Data)).Select(c => c.Id).ToList();

    /// <summary>The tickets that the caller answers. A helper's own ticket is for somebody else.</summary>
    public async Task<IQueryable<Ticket>> ToHelpAsync(CancellationToken ct)
    {
        var mine = await MineToHelpAsync(ct);
        return db.Set<Ticket>().Where(t => mine.Contains(t.CategoryId) && (user.EmploymentId == null || t.RequesterId != user.EmploymentId));
    }

    public async Task<List<AccountInfo>> HelpersAsync(CategoryData c, Guid requester, CancellationToken ct)
    {
        var known = await accounts.FindAsync([], [Roles.HrAdmin, Roles.HrHead, Roles.Helpdesk], ct);
        var named = new List<AccountInfo>();
        foreach (var id in c.Helpers)
        {
            if ((known.FirstOrDefault(a => a.UserId == id) ?? await accounts.GetAsync(id, ct)) is { } account)
                named.Add(account);
        }
        var all = c.IsConfidential ? named.Concat(known.Where(a => a.Roles.Contains(Roles.HrHead))) : named.Concat(known);
        return all.DistinctBy(a => a.UserId).Where(a => a.EmploymentId != requester).ToList();
    }

    /// <summary>Who hears of a new ticket: the helpers named for the subject, or everybody in the helpdesk.</summary>
    private async Task<List<AccountInfo>> FirstAskedAsync(CategoryData c, Guid requester, CancellationToken ct)
    {
        var all = await HelpersAsync(c, requester, ct);
        var named = all.Where(a => c.Helpers.Contains(a.UserId)).ToList();
        return named.Count > 0 ? named : all;
    }

    private async Task<WorkClock> ClockAsync(DateTime from, CancellationToken ct)
    {
        var settings = await SettingsAsync(ct);
        return new(settings.Opens, settings.Closes, await workDays.DaysOffAsync(DateOnly.FromDateTime(from), ct));
    }

    private static TimeSpan Hours(int hours, Priority priority) => TimeSpan.FromHours(hours) * (priority switch { Priority.Low => 2, Priority.High => 0.5, Priority.Urgent => 0.25, _ => 1 });

    private async Task SetDuesAsync(Ticket t, CategoryData c, CancellationToken ct)
    {
        var clock = await ClockAsync(t.At, ct);
        (t.AnswerDue, t.SolveDue) = (clock.Add(t.At, Hours(c.AnswerHours, t.Priority)), clock.Add(t.At, Hours(c.SolveHours, t.Priority)));
    }

    public async Task<(Guid Id, string Number)> SendAsync(TicketBody body, CancellationToken ct)
    {
        if (!(await CategoriesAsync(ct)).TryGetValue(body.CategoryId, out var category) || category.Data.IsRetired)
            throw new DomainException("help.subject", "Choose what it is about.");
        if (body.ForId is not null && !MayHelp(category.Data))
            throw new ForbiddenException("Only a helper can write a ticket for somebody else.");
        var requester = body.ForId ?? user.EmploymentId;
        if (requester is null || (await employees.EveryoneAsync(ct)).All(p => p.Id != requester))
            throw new DomainException("help.employee", "A ticket belongs to an employee who works here today.");
        var (subject, text) = (Words.Text(body.Subject), Words.Text(body.Text, 8000));
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        var isMine = requester == user.EmploymentId;
        var more = (body.More ?? new()).Checked() with { FollowUpOn = null };
        var ticket = await AddTicketAsync(category, requester.Value, isMine ? null : user.DisplayName, body.Priority, subject, text, isMine ? more with { Channel = TicketChannel.Web } : more, user.DisplayName, ct);
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return (ticket.Id, ticket.Number);
    }

    /// <summary>The caller holds the transaction and saves.</summary>
    private async Task<Ticket> AddTicketAsync(Category category, Guid requester, string? sentBy, Priority priority, string subject, string text, TicketMore more, string byName, CancellationToken ct)
    {
        var now = calendar.LocalNow;
        await db.HoldAsync("ticket-number", ct);
        var prefix = $"H-{now.Year}-";
        var last = await db.Set<Ticket>().Where(t => t.Number.StartsWith(prefix)).OrderByDescending(t => t.Number.Length).ThenByDescending(t => t.Number).Select(t => t.Number).FirstOrDefaultAsync(ct);
        var ticket = new Ticket($"{prefix}{(last is null ? 0 : int.Parse(last[prefix.Length..])) + 1:0000}", requester, sentBy, category.Id, priority, subject, now) { More = more };
        await SetDuesAsync(ticket, category.Data, ct);
        db.Add(ticket);
        await AddAsync(ticket, TicketEntryKind.Message, sentBy is null, text, null, ct, byName);
        var asked = await FirstAskedAsync(category.Data, requester, ct);
        if (category.Data.SharesOut && asked.Count > 0)
        {
            var ids = asked.Select(a => a.UserId).ToList();
            var load = await db.Set<Ticket>().Where(t => t.HelperUserId != null && ids.Contains(t.HelperUserId) && t.State != TicketState.Solved && t.State != TicketState.Closed).GroupBy(t => t.HelperUserId!).Select(g => new { g.Key, Count = g.Count() }).ToDictionaryAsync(g => g.Key, g => g.Count, ct);
            var next = asked.OrderBy(a => load.GetValueOrDefault(a.UserId)).ThenBy(a => a.Name).First();
            await GiveAsync(ticket, next, ct);
        }
        else
        {
            notifications.Send(new("TicketNew", ticket.Subject, ticket.Number, Page(ticket.Id)), asked.Where(a => a.UserId != user.UserId).Select(a => a.UserId).ToList());
        }
        return ticket;
    }

    /// <summary>An employee wrote by email: a new ticket, or more about one of their own. The caller holds the transaction and saves.</summary>
    internal async Task TakeEmailAsync(Guid sender, string name, Guid categoryId, string? number, string subject, string text, IReadOnlyList<Upload> files, CancellationToken ct)
    {
        text = Words.Cut(text, 8000) is { Length: > 0 } words ? words : "–";
        var ticket = number is null ? null : await db.Set<Ticket>().SingleOrDefaultAsync(t => t.Number == number && t.RequesterId == sender && t.State != TicketState.Closed, ct);
        var isNew = ticket is null;
        if (ticket is null)
        {
            var category = (await CategoriesAsync(ct))[categoryId];
            ticket = await AddTicketAsync(category, sender, null, Priority.Normal, Words.Cut(subject, 200) is { Length: > 0 } title ? title : category.Data.Name, text, new(TicketChannel.Email), name, ct);
            await notifications.SendAsync(new("TicketByEmail", ticket.Subject, ticket.Number, Page(ticket.Id)), [sender], ct);
        }
        else
        {
            await db.HoldAsync($"ticket:{ticket.Id}", ct);
            await AddAsync(ticket, TicketEntryKind.Message, true, text, null, ct, name);
        }
        foreach (var file in files.Take(30 - await db.Set<TicketFile>().CountAsync(f => f.TicketId == ticket.Id, ct)))
        {
            var added = new TicketFile(ticket.Id, file.Name, file.ContentType, file.Content);
            db.Add(added);
            await AddAsync(ticket, TicketEntryKind.Message, true, "", added.Id, ct, name);
        }
        if (!isNew)
            await HeardAsync(ticket, calendar.LocalNow, ct);
    }

    /// <summary>The person wrote again, so it goes on.</summary>
    private async Task HeardAsync(Ticket t, DateTime now, CancellationToken ct)
    {
        if (t.State == TicketState.Solved)
        {
            (t.Reopened, t.SolvedAt, t.State, t.ToldSolveLate) = (t.Reopened + 1, null, TicketState.Working, false);
            t.SolveDue = (await ClockAsync(now, ct)).Add(now, Hours((await CategoriesAsync(ct))[t.CategoryId].Data.SolveHours, t.Priority));
            await AddAsync(t, TicketEntryKind.Step, true, "Reopened", null, ct);
        }
        else if (t.State == TicketState.Waiting)
        {
            await ResumeAsync(t, now, ct);
        }
        await TellHelpersAsync("TicketMessage", t, ct);
    }

    /// <summary>The ticket and the side on which the caller stands.</summary>
    public async Task<(Ticket Ticket, bool IsRequester)> OpenAsync(Guid id, CancellationToken ct)
    {
        var t = await db.Set<Ticket>().SingleOrDefaultAsync(t => t.Id == id, ct);
        if (t is not null && t.RequesterId == user.EmploymentId)
            return (t, true);
        return t is not null && (await CategoriesAsync(ct)).TryGetValue(t.CategoryId, out var c) && MayHelp(c.Data) ? (t, false) : throw new NotFoundException("Ticket");
    }

    public Task WriteAsync(Guid id, TicketMessageBody body, Upload? file, CancellationToken ct) => ChangeAsync(id, async (t, isRequester) =>
    {
        var now = calendar.LocalNow;
        if (t.State == TicketState.Closed)
            throw new DomainException("help.closed", "This ticket is closed. Send a new one.");
        TicketFile? added = null;
        if (file is not null)
        {
            if (await db.Set<TicketFile>().CountAsync(f => f.TicketId == id, ct) >= 30)
                throw new DomainException("help.files", "A ticket can hold 30 files.");
            db.Add(added = new TicketFile(id, file.Name, file.ContentType, file.Content));
        }
        var isNote = body.IsNote && !isRequester;
        var text = added is null ? Words.Text(body.Text, 8000) : Words.Optional(body.Text, 8000) ?? "";
        await AddAsync(t, isNote ? TicketEntryKind.Note : TicketEntryKind.Message, isRequester, text, added?.Id, ct);
        if (isRequester)
        {
            await HeardAsync(t, now, ct);
            return;
        }
        if (isNote)
            return;
        if (t.HelperUserId is null)
            (t.HelperUserId, t.HelperName) = (user.UserId, user.DisplayName);
        t.AnsweredAt ??= now;
        if (body.Then is TicketState.Solved)
        {
            if (t.State == TicketState.Waiting)
                await ResumeAsync(t, now, ct);
            if (t.State != TicketState.Solved)
                await AddAsync(t, TicketEntryKind.Step, false, "Solved", null, ct);
            (t.State, t.SolvedAt) = (TicketState.Solved, t.SolvedAt ?? now);
        }
        else if (body.Then is TicketState.Waiting && !t.IsOver)
        {
            (t.State, t.WaitingSince) = (TicketState.Waiting, t.WaitingSince ?? now);
        }
        else if (t.State == TicketState.New)
        {
            t.State = TicketState.Working;
        }
        await notifications.SendAsync(new(body.Then is TicketState.Solved ? "TicketSolved" : "TicketAnswered", t.Subject, t.Number, Page(t.Id)), [t.RequesterId], ct);
    }, ct);

    private async Task ResumeAsync(Ticket t, DateTime now, CancellationToken ct)
    {
        var clock = await ClockAsync(t.WaitingSince!.Value < t.SolveDue ? t.WaitingSince.Value : t.SolveDue, ct);
        t.SolveDue = clock.Add(t.SolveDue, clock.Between(t.WaitingSince.Value, now));
        (t.State, t.WaitingSince) = (TicketState.Working, null);
    }

    /// <summary>What a helper changes without a word to the employee.</summary>
    public Task WorkAsync(Guid id, TicketWorkBody body, CancellationToken ct) => ChangeAsync(id, async (t, isRequester) =>
    {
        if (isRequester)
            throw new ForbiddenException("A helper does this.");
        if (t.IsOver)
            throw new DomainException("help.closed", "This ticket is closed. Send a new one.");
        var categories = await CategoriesAsync(ct);
        if ((body.CategoryId is { } to && to != t.CategoryId) || (body.Priority is { } priority && priority != t.Priority))
        {
            var category = categories.GetValueOrDefault(body.CategoryId ?? t.CategoryId);
            if (category is null || (category.Data.IsRetired && category.Id != t.CategoryId))
                throw new DomainException("help.subject", "Choose what it is about.");
            var isMoved = category.Id != t.CategoryId;
            (t.CategoryId, t.Priority) = (category.Id, body.Priority ?? t.Priority);
            if (!Enum.IsDefined(t.Priority))
                throw new DomainException("help.subject", "Choose what it is about.");
            // By the new hours, counted from the day the ticket was sent.
            await SetDuesAsync(t, category.Data, ct);
            t.ToldSolveLate &= t.SolveDue < calendar.LocalNow;
            if (isMoved)
            {
                await AddAsync(t, TicketEntryKind.Step, false, "Moved:" + category.Data.Name, null, ct);
                var helpers = await HelpersAsync(category.Data, t.RequesterId, ct);
                if (t.HelperUserId is { } old && helpers.All(h => h.UserId != old))
                    (t.HelperUserId, t.HelperName) = (null, null);
                if (t.HelperUserId is null)
                    notifications.Send(new("TicketNew", t.Subject, t.Number, Page(t.Id)), (await FirstAskedAsync(category.Data, t.RequesterId, ct)).Where(a => a.UserId != user.UserId).Select(a => a.UserId).ToList());
            }
        }
        if (body.FollowUpOn is not null || body.NoFollowUp)
            t.More = t.More with { FollowUpOn = body.FollowUpOn };
        if (body.HelperUserId is { } helper && helper != t.HelperUserId)
            await GiveAsync(t, (await HelpersAsync(categories[t.CategoryId].Data, t.RequesterId, ct)).FirstOrDefault(h => h.UserId == helper) ?? throw new DomainException("help.helper", "This person cannot answer this ticket."), ct);
    }, ct);

    private async Task GiveAsync(Ticket t, AccountInfo helper, CancellationToken ct)
    {
        (t.HelperUserId, t.HelperName) = (helper.UserId, helper.Name);
        if (t.State == TicketState.New)
            t.State = TicketState.Working;
        await AddAsync(t, TicketEntryKind.Step, false, "Given:" + helper.Name, null, ct);
        if (helper.UserId != user.UserId)
            notifications.Send(new("TicketGiven", t.Subject, t.Number, Page(t.Id)), [helper.UserId]);
    }

    /// <summary>The employee says how it went, which also closes the ticket.</summary>
    public Task RateAsync(Guid id, TicketRatingBody body, CancellationToken ct) => ChangeAsync(id, async (t, isRequester) =>
    {
        if (!isRequester)
            throw new ForbiddenException("Only the person who asked can do this.");
        if (!t.IsOver || t.Rating is not null || body.Stars is < 1 or > 5)
            throw new DomainException("help.rating", "Give 1 to 5 stars, once, when the ticket is solved.");
        (t.Rating, t.RatingNote) = (body.Stars, Words.Optional(body.Note, 1000));
        await CloseAsync(t, true, ct);
    }, ct);

    /// <summary>The employee needs no help any more.</summary>
    public Task EndAsync(Guid id, CancellationToken ct) => ChangeAsync(id, async (t, isRequester) =>
    {
        if (!isRequester)
            throw new ForbiddenException("Only the person who asked can do this.");
        t.SolvedAt ??= calendar.LocalNow;
        await CloseAsync(t, true, ct);
    }, ct);

    private async Task CloseAsync(Ticket t, bool byRequester, CancellationToken ct)
    {
        if (t.State == TicketState.Closed)
            return;
        (t.State, t.WaitingSince) = (TicketState.Closed, null);
        await AddAsync(t, TicketEntryKind.Step, byRequester, "Closed", null, ct);
    }

    private async Task ChangeAsync(Guid id, Func<Ticket, bool, Task> change, CancellationToken ct)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await db.HoldAsync($"ticket:{id}", ct);
        var (ticket, isRequester) = await OpenAsync(id, ct);
        await change(ticket, isRequester);
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
    }

    private async Task AddAsync(Ticket t, TicketEntryKind kind, bool isRequester, string text, Guid? fileId, CancellationToken ct, string? byName = null)
    {
        var stored = await db.Set<TicketEntry>().Where(e => e.TicketId == t.Id).MaxAsync(e => (int?)e.Order, ct) ?? 0;
        var added = db.ChangeTracker.Entries<TicketEntry>().Where(e => e.State == EntityState.Added && e.Entity.TicketId == t.Id).Select(e => e.Entity.Order).DefaultIfEmpty(0).Max();
        db.Add(new TicketEntry(t.Id, Math.Max(stored, added) + 1, kind, isRequester, byName ?? user.DisplayName, calendar.LocalNow, text, fileId));
    }

    private async Task TellHelpersAsync(string kind, Ticket t, CancellationToken ct) =>
        await notifications.SendUnlessUnreadAsync(new(kind, t.Subject, t.Number, Page(t.Id)),
            t.HelperUserId is { } one ? [one] : (await FirstAskedAsync((await CategoriesAsync(ct))[t.CategoryId].Data, t.RequesterId, ct)).Select(a => a.UserId).ToList(), ct);

    /// <summary>Tells who is late, and closes what was solved long enough ago.</summary>
    public async Task RunAsync(CancellationToken ct)
    {
        var (now, settings) = (calendar.LocalNow, await SettingsAsync(ct));
        var before = now.AddDays(-settings.CloseDays);
        foreach (var t in await db.Set<Ticket>().Where(t => t.State == TicketState.Solved && t.SolvedAt < before).OrderBy(x => x.Id).Take(500).ToListAsync(ct))
            await CloseAsync(t, false, ct);
        foreach (var t in await db.Set<Ticket>().Where(t => (t.State == TicketState.New || t.State == TicketState.Working) && ((t.AnsweredAt == null && !t.ToldAnswerLate && t.AnswerDue < now) || (!t.ToldSolveLate && t.SolveDue < now))).OrderBy(x => x.Id).Take(500).ToListAsync(ct))
        {
            if (t.AnsweredAt is null && !t.ToldAnswerLate && t.AnswerDue < now)
            {
                t.ToldAnswerLate = true;
                await TellHelpersAsync("TicketAnswerLate", t, ct);
            }
            if (!t.ToldSolveLate && t.SolveDue < now)
            {
                t.ToldSolveLate = true;
                var heads = await accounts.FindAsync([], [Roles.HrHead], ct);
                notifications.Send(new("TicketLate", t.Subject, t.Number, Page(t.Id)), heads.Where(h => h.EmploymentId != t.RequesterId).Select(h => h.UserId).Append(t.HelperUserId).OfType<string>().Distinct().ToList());
                await AddAsync(t, TicketEntryKind.Step, false, "Raised", null, ct);
            }
        }
        await db.SaveChangesAsync(ct);
        db.ChangeTracker.Clear();
    }
}

/// <summary>Closed tickets, counted from the day they were closed for good.</summary>
internal sealed class TicketRetention(HrmsDbContext db) : IRetention
{
    public IReadOnlyList<string> Kinds => ["tickets"];

    public Task<int> CountAsync(string kind, DateOnly before, IReadOnlySet<Guid> held, CancellationToken ct) => Due(before, held).CountAsync(ct);

    public async Task<int> DeleteAsync(string kind, DateOnly before, IReadOnlySet<Guid> held, CancellationToken ct)
    {
        var due = Due(before, held);
        await db.Set<TicketEntry>().Where(e => due.Any(t => t.Id == e.TicketId)).ExecuteDeleteAsync(ct);
        await db.Set<TicketFile>().Where(f => due.Any(t => t.Id == f.TicketId)).ExecuteDeleteAsync(ct);
        return await due.ExecuteDeleteAsync(ct);
    }

    private IQueryable<Ticket> Due(DateOnly before, IReadOnlySet<Guid> held)
    {
        var moment = before.ToDateTime(default);
        return db.Set<Ticket>().Where(t => t.State == TicketState.Closed && t.SolvedAt < moment && !held.Contains(t.RequesterId));
    }
}
