using Hrms.Contracts;
using Hrms.Platform;
using Microsoft.EntityFrameworkCore;

namespace Hrms.Engagement;

/// <param name="Seats">Empty: as many as like to come.</param>
/// <param name="AnswerBy">Until the end of this day people can say whether they come.</param>
public sealed record EventData(string Title, string? TitleBn, string? About, string? AboutBn, string Place, string? Link, DateTime Starts, DateTime Ends, int? Seats, DateOnly? AnswerBy, Audience Audience)
{
    public EventData Checked()
    {
        if (Ends <= Starts || Ends > Starts.AddDays(31) || Seats is < 1 or > 100_000 || AnswerBy > DateOnly.FromDateTime(Starts) || (Words.Optional(Link, 500) is { } link && !Words.IsWebAddress(link)))
            throw new DomainException("event.data", "Check the times, the seats, the last day to answer, which is not after the event, and the address, which starts with https://.");
        return this with
        {
            Title = Words.Text(Title), TitleBn = Words.Optional(TitleBn), About = Words.Optional(About, 4000), AboutBn = Words.Optional(AboutBn, 4000), Place = Words.Text(Place), Link = Words.Optional(Link, 500),
            Audience = (Audience ?? throw new DomainException("training.audience", "Choose who is meant.")).Checked(),
        };
    }

    public string TitleIn(bool bangla) => bangla ? TitleBn ?? Title : Title;
}

/// <summary>Something people come together for: a town hall, a picnic, a blood donation.</summary>
public sealed class CompanyEvent(EventData data, DateTime starts, string byName) : TenantEntity
{
    private CompanyEvent() : this(null!, default, "") { }

    public EventData Data { get; private set; } = data;
    /// <summary>The clock on the wall at the company, also in <see cref="Data"/>. Here it can be searched.</summary>
    public DateTime Starts { get; private set; } = starts;
    public string ByName { get; private set; } = byName;
    public bool IsCancelled { get; internal set; }
    public string? CancelledWhy { get; internal set; }
    public bool IsReminded { get; internal set; }

    internal void Set(EventData data) => (Data, Starts) = (data, data.Starts);
}

public enum Coming { Yes, No, Waiting }

public sealed class EventAnswer(Guid eventId, Guid employmentId) : TenantEntity, INotAudited
{
    public Guid EventId { get; private set; } = eventId;
    public Guid EmploymentId { get; private set; } = employmentId;
    public Coming Coming { get; internal set; }
    /// <summary>Whoever waits longest gets the next free seat.</summary>
    public DateTimeOffset At { get; internal set; }
    public bool? HasCome { get; internal set; }
}

public sealed class EventService(HrmsDbContext db, ICurrentUser user, BusinessCalendar calendar, People people, INotifications notifications) : IBackgroundWork
{
    private static string Page(Guid id) => $"/engagement/events/{id}";

    public async Task<CompanyEvent> FindAsync(Guid id, CancellationToken ct) => await db.Set<CompanyEvent>().SingleOrDefaultAsync(e => e.Id == id, ct) ?? throw new NotFoundException("Event");

    public async Task<Guid> SaveAsync(Guid? id, EventData body, CancellationToken ct)
    {
        people.RequireHr();
        var data = body.Checked();
        if (data.Starts <= calendar.LocalNow)
            throw new DomainException("event.past", "The event must lie ahead.");
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        if (id is null)
        {
            var added = new CompanyEvent(data, data.Starts, user.DisplayName);
            db.Add(added);
            await notifications.SendAsync(new("EventNew", "", data.Title, Page(added.Id)), (await people.WhoAsync(data.Audience, ct)).Select(p => p.Id).ToList(), ct);
            await db.SaveChangesAsync(ct);
            await transaction.CommitAsync(ct);
            return added.Id;
        }
        await db.HoldAsync($"event:{id}", ct);
        var old = await FindAsync(id.Value, ct);
        RequireAhead(old);
        var moved = (old.Data.Starts, old.Data.Ends, old.Data.Place) != (data.Starts, data.Ends, data.Place);
        old.Set(data);
        if (moved)
        {
            old.IsReminded = false;
            await notifications.SendAsync(new("EventChanged", "", data.Title, Page(old.Id)), await db.Set<EventAnswer>().Where(a => a.EventId == id && a.Coming != Coming.No).Select(a => a.EmploymentId).ToListAsync(ct), ct);
        }
        await FillAsync(old, ct);
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return old.Id;
    }

    public async Task CancelAsync(Guid id, string? why, CancellationToken ct)
    {
        people.RequireHr();
        var old = await FindAsync(id, ct);
        RequireAhead(old);
        (old.IsCancelled, old.CancelledWhy) = (true, Words.Text(why, 200));
        await notifications.SendAsync(new("EventCancelled", old.CancelledWhy, old.Data.Title, Page(id)), await db.Set<EventAnswer>().Where(a => a.EventId == id && a.Coming != Coming.No).Select(a => a.EmploymentId).ToListAsync(ct), ct);
        await db.SaveChangesAsync(ct);
    }

    /// <summary>Whether I come. When all seats are taken I wait for one.</summary>
    public async Task<Coming> AnswerAsync(Guid id, bool comes, CancellationToken ct)
    {
        var me = await people.MeAsync(ct);
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await db.HoldAsync($"event:{id}", ct);
        var e = await FindAsync(id, ct);
        if (!await people.IsMeantAsync(e.Data.Audience, ct))
            throw new NotFoundException("Event");
        RequireAhead(e);
        var answer = await db.Set<EventAnswer>().SingleOrDefaultAsync(a => a.EventId == id && a.EmploymentId == me.Id, ct);
        // Whoever cannot come after all may always say so.
        if (comes && e.Data.AnswerBy < calendar.Today)
            throw new DomainException("event.too_late", "The last day to answer has passed.");
        if (answer is null)
            db.Add(answer = new EventAnswer(id, me.Id) { Coming = Coming.No });
        if (comes != answer.Coming is Coming.Yes or Coming.Waiting)
        {
            var taken = await db.Set<EventAnswer>().CountAsync(a => a.EventId == id && a.Coming == Coming.Yes, ct);
            (answer.Coming, answer.At) = (!comes ? Coming.No : taken < (e.Data.Seats ?? int.MaxValue) ? Coming.Yes : Coming.Waiting, calendar.Now);
            await db.SaveChangesAsync(ct);
            if (!comes)
                await FillAsync(e, ct);
        }
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return answer.Coming;
    }

    /// <summary>Gives free seats to those who wait.</summary>
    private async Task FillAsync(CompanyEvent e, CancellationToken ct)
    {
        var free = (e.Data.Seats ?? int.MaxValue) - await db.Set<EventAnswer>().CountAsync(a => a.EventId == e.Id && a.Coming == Coming.Yes, ct);
        if (free <= 0)
            return;
        var next = await db.Set<EventAnswer>().Where(a => a.EventId == e.Id && a.Coming == Coming.Waiting).OrderBy(a => a.At).Take(free).ToListAsync(ct);
        foreach (var answer in next)
            answer.Coming = Coming.Yes;
        if (next.Count > 0)
            await notifications.SendAsync(new("EventSeat", "", e.Data.Title, Page(e.Id)), next.Select(a => a.EmploymentId).ToList(), ct);
    }

    public async Task MarkAsync(Guid id, List<Guid>? present, CancellationToken ct)
    {
        people.RequireHr();
        var e = await FindAsync(id, ct);
        if (e.IsCancelled || e.Starts > calendar.LocalNow)
            throw new DomainException("event.not_begun", "Who came can be noted once the event has begun.");
        var (came, everyone) = ((present ?? []).ToHashSet(), await people.EveryoneAsync(ct));
        var answers = await db.Set<EventAnswer>().Where(a => a.EventId == id).ToListAsync(ct);
        foreach (var answer in answers)
            answer.HasCome = came.Contains(answer.EmploymentId);
        // Some come without having said so.
        db.AddRange(came.Except(answers.Select(a => a.EmploymentId)).Where(everyone.ContainsKey).Select(p => new EventAnswer(id, p) { Coming = Coming.No, At = calendar.Now, HasCome = true }));
        await db.SaveChangesAsync(ct);
    }

    private void RequireAhead(CompanyEvent e)
    {
        if (e.IsCancelled || e.Starts <= calendar.LocalNow)
            throw new DomainException("event.over", "This event has begun, is over or was cancelled.");
    }

    /// <summary>The day before, everybody who comes is reminded.</summary>
    public async Task RunAsync(CancellationToken ct)
    {
        var (now, until) = (calendar.LocalNow, calendar.LocalNow.AddDays(1));
        foreach (var e in await db.Set<CompanyEvent>().Where(e => !e.IsCancelled && !e.IsReminded && e.Starts > now && e.Starts <= until).ToListAsync(ct))
        {
            e.IsReminded = true;
            await notifications.SendAsync(new("EventSoon", "", e.Data.Title, Page(e.Id)), await db.Set<EventAnswer>().Where(a => a.EventId == e.Id && a.Coming == Coming.Yes).Select(a => a.EmploymentId).ToListAsync(ct), ct);
        }
        await db.SaveChangesAsync(ct);
        db.ChangeTracker.Clear();
    }
}
