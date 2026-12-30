using Hrms.Contracts;
using Hrms.Platform;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;

namespace Hrms.Learning;

/// <param name="Seats">Empty: as many as like to come.</param>
public sealed record ClassBody(DateTime Starts, DateTime Ends, string Place, string? Link, string? Trainer, int? Seats, string? Contact = null, string? Bring = null);
public sealed record SeatBody(bool Comes);
public sealed record CancelClassBody(string? Why);
public sealed record AddToClassBody(Guid EmploymentId);
public sealed record PresentBody(List<Guid>? EmploymentIds);

/// <summary>A training that is given in a room, or in an online meeting, at a certain hour. Whoever was there has finished the content.</summary>
public sealed class ClassSession : TenantEntity
{
    private ClassSession() { }

    internal ClassSession(Guid courseId, ClassBody body, string byName)
    {
        (CourseId, ByName) = (courseId, byName);
        Set(body);
    }

    public Guid CourseId { get; private set; }
    /// <summary>The clock on the wall at the company.</summary>
    public DateTime Starts { get; private set; }
    public DateTime Ends { get; private set; }
    public string Place { get; private set; } = "";
    public string? Link { get; private set; }
    public string? Trainer { get; private set; }
    public int? Seats { get; private set; }
    /// <summary>Whom to ask.</summary>
    public string? Contact { get; private set; }
    /// <summary>What to bring, or to read before.</summary>
    public string? Bring { get; private set; }
    public string ByName { get; private set; } = "";
    public bool IsCancelled { get; internal set; }
    public string? CancelledWhy { get; internal set; }
    public bool IsReminded { get; internal set; }

    internal void Set(ClassBody b)
    {
        var link = Words.Optional(b.Link, 500);
        if (b.Ends <= b.Starts || b.Ends > b.Starts.AddDays(31) || b.Seats is < 1 or > 10_000 || (link is not null && !Words.IsWebAddress(link)))
            throw new DomainException("class.data", "Check the times, the seats and the address, which starts with https://.");
        (Contact, Bring) = (Words.Optional(b.Contact), Words.Optional(b.Bring, 1000));
        (Starts, Ends, Place, Link, Trainer, Seats) = (b.Starts, b.Ends, Words.Text(b.Place, 200), link, Words.Optional(b.Trainer, 200), b.Seats);
    }
}

public enum SeatState { Yes, No, Waiting }

public sealed class ClassSeat(Guid sessionId, Guid employmentId) : TenantEntity, INotAudited
{
    public Guid SessionId { get; private set; } = sessionId;
    public Guid EmploymentId { get; private set; } = employmentId;
    public SeatState State { get; internal set; } = SeatState.No;
    /// <summary>Whoever waits longest gets the next free seat.</summary>
    public DateTimeOffset At { get; internal set; }
    public bool? HasCome { get; internal set; }
}

public sealed class ClassService(HrmsDbContext db, ICurrentUser user, BusinessCalendar calendar, LearnService learning, IEmployeeDirectory employees, INotifications notifications) : IBackgroundWork
{
    private void RequireTrainer() => user.RequireRole(Roles.Training, Roles.HrAdmin, Roles.HrHead);

    private async Task<ClassSession> FindAsync(Guid id, CancellationToken ct) => await db.Set<ClassSession>().SingleOrDefaultAsync(s => s.Id == id, ct) ?? throw new NotFoundException("Class");

    private void RequireAhead(ClassSession session)
    {
        if (session.IsCancelled || session.Starts <= calendar.LocalNow)
            throw new DomainException("class.over", "This class has begun, is over or was cancelled.");
    }

    public async Task<Guid> AddAsync(Guid courseId, ClassBody body, CancellationToken ct)
    {
        RequireTrainer();
        var course = await db.Set<Course>().AsNoTracking().SingleOrDefaultAsync(c => c.Id == courseId, ct) ?? throw new NotFoundException("Training");
        if (course.Data.IsRetired || !await db.Set<CourseVersion>().AnyAsync(v => v.CourseId == courseId && v.State == VersionState.Published, ct))
            throw new DomainException("training.not_published", "Only a training with published content can be given to people.");
        var session = new ClassSession(courseId, body, user.DisplayName);
        RequireAhead(session);
        db.Add(session);
        // Whoever still has to learn it hears about the class.
        await TellAsync("ClassNew", "", session, await db.Set<Enrolment>().Where(e => e.CourseId == courseId && e.State == EnrolmentState.Open && e.LearntAt == null).Select(e => e.EmploymentId).ToListAsync(ct), ct);
        await db.SaveChangesAsync(ct);
        return session.Id;
    }

    public async Task ChangeAsync(Guid id, ClassBody body, CancellationToken ct)
    {
        RequireTrainer();
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await db.HoldAsync($"class:{id}", ct);
        var session = await FindAsync(id, ct);
        RequireAhead(session);
        var old = (session.Starts, session.Ends, session.Place);
        session.Set(body);
        RequireAhead(session);
        if (old != (session.Starts, session.Ends, session.Place))
        {
            session.IsReminded = false;
            await TellAsync("ClassChanged", "", session, await ComingAsync(id, true, ct), ct);
        }
        await FillAsync(session, ct);
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
    }

    public async Task CancelAsync(Guid id, string? why, CancellationToken ct)
    {
        RequireTrainer();
        var session = await FindAsync(id, ct);
        RequireAhead(session);
        (session.IsCancelled, session.CancelledWhy) = (true, Words.Text(why, 200));
        await TellAsync("ClassCancelled", session.CancelledWhy, session, await ComingAsync(id, true, ct), ct);
        await db.SaveChangesAsync(ct);
    }

    /// <summary>I take a seat, or give it back.</summary>
    public Task<SeatState> AnswerAsync(Guid id, bool comes, CancellationToken ct) => SeatAsync(id, learning.Me, comes, ct);

    /// <summary>A trainer puts somebody into the class who has to learn this.</summary>
    public async Task<SeatState> PutAsync(Guid id, Guid employmentId, CancellationToken ct)
    {
        RequireTrainer();
        return await SeatAsync(id, employmentId, true, ct);
    }

    private async Task<SeatState> SeatAsync(Guid id, Guid person, bool comes, CancellationToken ct)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await db.HoldAsync($"class:{id}", ct);
        var session = await FindAsync(id, ct);
        var enrolment = await db.Set<Enrolment>().SingleOrDefaultAsync(e => e.CourseId == session.CourseId && e.EmploymentId == person && e.State == EnrolmentState.Open, ct);
        var seat = await db.Set<ClassSeat>().SingleOrDefaultAsync(s => s.SessionId == id && s.EmploymentId == person, ct);
        if (enrolment is null && seat is null)
            throw new DomainException("class.not_meant", "This training is not open for this person.");
        RequireAhead(session);
        if (comes && seat?.State is not (SeatState.Yes or SeatState.Waiting))
        {
            if (enrolment is not { LearntAt: null })
                throw new DomainException("class.not_meant", "This training is not open for this person.");
            if (enrolment.StartedAt is null && (await learning.MissingAsync(await db.Set<Course>().AsNoTracking().SingleAsync(c => c.Id == session.CourseId, ct), enrolment.AssignmentId, person, ct)).Count > 0)
                throw new DomainException("training.needs", "Another training has to be finished first.");
            if (await db.Set<ClassSeat>().AnyAsync(s => s.EmploymentId == person && s.State != SeatState.No && db.Set<ClassSession>().Any(o => o.Id == s.SessionId && o.Id != id && !o.IsCancelled && o.Starts < session.Ends && o.Ends > session.Starts), ct))
                throw new DomainException("class.overlap", "There is another class at the same time.");
            if (seat is null)
                db.Add(seat = new ClassSeat(id, person));
            var taken = await db.Set<ClassSeat>().CountAsync(s => s.SessionId == id && s.State == SeatState.Yes, ct);
            (seat.State, seat.At) = (taken < (session.Seats ?? int.MaxValue) ? SeatState.Yes : SeatState.Waiting, calendar.Now);
            if (person != user.EmploymentId)
                await TellAsync("ClassSeat", "", session, [person], ct);
        }
        else if (!comes && seat is { State: not SeatState.No })
        {
            (seat.State, seat.At) = (SeatState.No, calendar.Now);
            await db.SaveChangesAsync(ct);
            await FillAsync(session, ct);
        }
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return seat?.State ?? SeatState.No;
    }

    /// <summary>Notes who was there. For them the content of the training is finished, and an exam may follow.</summary>
    public async Task MarkAsync(Guid id, List<Guid>? present, CancellationToken ct)
    {
        RequireTrainer();
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await db.HoldAsync($"class:{id}", ct);
        var session = await FindAsync(id, ct);
        if (session.IsCancelled || session.Starts > calendar.LocalNow)
            throw new DomainException("class.not_begun", "Who came can be noted once the class has begun.");
        var came = (present ?? []).ToHashSet();
        var seats = await db.Set<ClassSeat>().Where(s => s.SessionId == id).ToListAsync(ct);
        var enrolments = await db.Set<Enrolment>().Where(e => e.CourseId == session.CourseId && e.State == EnrolmentState.Open && came.Contains(e.EmploymentId)).ToListAsync(ct);
        // The certificate cannot be taken back by a tick.
        if (seats.Any(s => s.HasCome == true && !came.Contains(s.EmploymentId)))
            throw new DomainException("class.noted", "Somebody who was noted as present cannot be removed. Revoke the certificate instead.");
        foreach (var seat in seats)
            seat.HasCome = came.Contains(seat.EmploymentId);
        // Some come without a seat. They must have this training, or nothing would be finished by it.
        db.AddRange(enrolments.Select(e => e.EmploymentId).Except(seats.Select(s => s.EmploymentId)).Select(p => new ClassSeat(id, p) { At = calendar.Now, HasCome = true }));
        foreach (var enrolment in enrolments.Where(e => e.LearntAt is null))
        {
            enrolment.StartedAt ??= calendar.Now;
            enrolment.LearntAt = calendar.Now;
            await learning.FinishAsync(enrolment, ct);
        }
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
    }

    /// <summary>The classes of a training as one person sees them.</summary>
    public async Task<object> ForMeAsync(Guid courseId, CancellationToken ct)
    {
        var (me, now) = (user.EmploymentId ?? default, calendar.LocalNow);
        var sessions = await db.Set<ClassSession>().AsNoTracking().Where(s => s.CourseId == courseId && !s.IsCancelled && (s.Ends > now || db.Set<ClassSeat>().Any(x => x.SessionId == s.Id && x.EmploymentId == me && x.State == SeatState.Yes))).OrderBy(s => s.Starts).ToListAsync(ct);
        var ids = sessions.Select(s => s.Id).ToList();
        var taken = await TakenAsync(ids, ct);
        var mine = await db.Set<ClassSeat>().AsNoTracking().Where(s => ids.Contains(s.SessionId) && s.EmploymentId == me).ToDictionaryAsync(s => s.SessionId, ct);
        return sessions.Select(s => new
        {
            s.Id, s.Starts, s.Ends, s.Place, s.Trainer, s.Seats, s.Contact, s.Bring, Taken = taken.GetValueOrDefault(s.Id), Mine = mine.GetValueOrDefault(s.Id)?.State.ToString(), mine.GetValueOrDefault(s.Id)?.HasCome,
            HasBegun = s.Starts <= now, Link = mine.GetValueOrDefault(s.Id)?.State == SeatState.Yes ? s.Link : null,
        });
    }

    public async Task<object> ForTrainersAsync(Guid courseId, CancellationToken ct)
    {
        RequireTrainer();
        var now = calendar.LocalNow;
        var sessions = await db.Set<ClassSession>().AsNoTracking().Where(s => s.CourseId == courseId).OrderByDescending(s => s.Starts).Take(200).ToListAsync(ct);
        var ids = sessions.Select(s => s.Id).ToList();
        var seats = (await db.Set<ClassSeat>().AsNoTracking().Where(s => ids.Contains(s.SessionId)).OrderBy(s => s.At).ToListAsync(ct)).ToLookup(s => s.SessionId);
        var names = await employees.NamesAsync(seats.SelectMany(s => s).Select(s => s.EmploymentId).Distinct().ToList(), ct);
        return sessions.Select(s => new
        {
            s.Id, s.Starts, s.Ends, s.Place, s.Link, s.Trainer, s.Seats, s.Contact, s.Bring, s.IsCancelled, s.CancelledWhy, HasBegun = s.Starts <= now,
            Taken = seats[s.Id].Count(x => x.State == SeatState.Yes),
            People = seats[s.Id].Where(x => x.State != SeatState.No || x.HasCome is not null).Select(x => new { x.EmploymentId, Name = names.GetValueOrDefault(x.EmploymentId) ?? "–", State = x.State.ToString(), x.HasCome }),
        });
    }

    private async Task<Dictionary<Guid, int>> TakenAsync(List<Guid> ids, CancellationToken ct) =>
        await db.Set<ClassSeat>().Where(s => ids.Contains(s.SessionId) && s.State == SeatState.Yes).GroupBy(s => s.SessionId).Select(g => new { g.Key, Count = g.Count() }).ToDictionaryAsync(g => g.Key, g => g.Count, ct);

    private Task<List<Guid>> ComingAsync(Guid id, bool orWaiting, CancellationToken ct) =>
        db.Set<ClassSeat>().Where(s => s.SessionId == id && (s.State == SeatState.Yes || (orWaiting && s.State == SeatState.Waiting))).Select(s => s.EmploymentId).ToListAsync(ct);

    /// <summary>Gives free seats to those who wait.</summary>
    private async Task FillAsync(ClassSession session, CancellationToken ct)
    {
        var free = (session.Seats ?? int.MaxValue) - await db.Set<ClassSeat>().CountAsync(s => s.SessionId == session.Id && s.State == SeatState.Yes, ct);
        if (free <= 0)
            return;
        var next = await db.Set<ClassSeat>().Where(s => s.SessionId == session.Id && s.State == SeatState.Waiting).OrderBy(s => s.At).Take(free).ToListAsync(ct);
        foreach (var seat in next)
            seat.State = SeatState.Yes;
        if (next.Count > 0)
            await TellAsync("ClassSeat", "", session, next.Select(s => s.EmploymentId).ToList(), ct);
    }

    /// <summary>Everybody gets the link to their own page of the training.</summary>
    private async Task TellAsync(string kind, string topic, ClassSession session, List<Guid> people, CancellationToken ct)
    {
        var title = (await db.Set<Course>().AsNoTracking().SingleAsync(c => c.Id == session.CourseId, ct)).Data.Title;
        var pages = await db.Set<Enrolment>().Where(e => e.CourseId == session.CourseId && people.Contains(e.EmploymentId) && e.State == EnrolmentState.Open).ToDictionaryAsync(e => e.EmploymentId, e => e.Id, ct);
        foreach (var person in people)
            await notifications.SendAsync(new(kind, topic, title, pages.TryGetValue(person, out var page) ? $"/training/learn/{page}" : "/training"), [person], ct);
    }

    /// <summary>The day before, everybody with a seat is reminded.</summary>
    public async Task RunAsync(CancellationToken ct)
    {
        var (now, until) = (calendar.LocalNow, calendar.LocalNow.AddDays(1));
        foreach (var session in await db.Set<ClassSession>().Where(s => !s.IsCancelled && !s.IsReminded && s.Starts > now && s.Starts <= until).ToListAsync(ct))
        {
            session.IsReminded = true;
            await TellAsync("ClassSoon", "", session, await ComingAsync(session.Id, false, ct), ct);
        }
        await db.SaveChangesAsync(ct);
        db.ChangeTracker.Clear();
    }
}

internal static class ClassEndpoints
{
    public static void MapClasses(this RouteGroupBuilder training)
    {
        training.MapGet("/courses/{id:guid}/classes", (Guid id, ClassService classes, CancellationToken ct) => classes.ForTrainersAsync(id, ct));
        training.MapPost("/courses/{id:guid}/classes", (Guid id, ClassBody body, ClassService classes, CancellationToken ct) => LearningModule.Added(classes.AddAsync(id, body, ct)));
        training.MapPut("/classes/{id:guid}", (Guid id, ClassBody body, ClassService classes, CancellationToken ct) => LearningModule.Done(id, classes.ChangeAsync(id, body, ct)));
        training.MapPost("/classes/{id:guid}/cancel", (Guid id, CancelClassBody body, ClassService classes, CancellationToken ct) => LearningModule.Done(id, classes.CancelAsync(id, body.Why, ct)));
        training.MapPost("/classes/{id:guid}/people", async (Guid id, AddToClassBody body, ClassService classes, CancellationToken ct) => new { State = (await classes.PutAsync(id, body.EmploymentId, ct)).ToString() });
        training.MapPost("/classes/{id:guid}/present", (Guid id, PresentBody body, ClassService classes, CancellationToken ct) => LearningModule.Done(id, classes.MarkAsync(id, body.EmploymentIds, ct)));
        training.MapPost("/classes/{id:guid}/seat", async (Guid id, SeatBody body, ClassService classes, CancellationToken ct) => new { State = (await classes.AnswerAsync(id, body.Comes, ct)).ToString() });
        training.MapGet("/learn/{id:guid}/classes", async (Guid id, LearnService learning, ClassService classes, CancellationToken ct) => await classes.ForMeAsync((await learning.MineAsync(id, ct)).CourseId, ct));
    }
}
