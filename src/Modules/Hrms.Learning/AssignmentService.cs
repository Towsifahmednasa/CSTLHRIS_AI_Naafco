using Hrms.Contracts;
using Hrms.Platform;
using Microsoft.EntityFrameworkCore;

namespace Hrms.Learning;

public sealed record AssignmentBody(Guid? CourseId, Guid? PathId, Audience Audience, DateOnly? DueOn, int? DueDays);

/// <summary>
/// Turns rules into trainings of people. It runs when a rule or a version is new, and every day for whoever joined, moved or has to
/// repeat something. Running it twice changes nothing.
/// </summary>
public sealed class AssignmentService(
    HrmsDbContext db, ICurrentUser user, BusinessCalendar calendar, IEmployeeDirectory employees, IPositionDirectory positions, INotifications notifications) : IBackgroundWork
{
    private const string Page = "/training";

    public async Task<TrainingSettingsData> SettingsAsync(CancellationToken ct) => (await db.Set<TrainingSettings>().AsNoTracking().SingleAsync(ct)).Data;

    public async Task<IReadOnlyDictionary<Guid, UnitChoice>> UnitsAsync(CancellationToken ct) => (await positions.ChoicesAsync(ct)).Units.ToDictionary(u => u.Id);

    public async Task<List<EmployeeInfo>> PeopleAsync(Audience audience, CancellationToken ct)
    {
        var units = await UnitsAsync(ct);
        return (await employees.EveryoneAsync(ct)).Where(p => audience.Includes(p, units)).ToList();
    }

    public async Task<(Guid Id, int People)> AssignAsync(AssignmentBody body, CancellationToken ct)
    {
        user.RequireRole(Roles.Training, Roles.HrAdmin, Roles.HrHead);
        var audience = body.Audience?.Checked() ?? throw new DomainException("training.audience", "Choose who is meant.");
        if (body.CourseId is null == body.PathId is null || (body.DueOn is not null && body.DueDays is not null) || body.DueOn < calendar.Today || body.DueDays is < 1 or > 1000)
            throw new DomainException("training.assignment", "Choose a training or a path, and a last day that lies ahead or a number of days.");
        var courses = body.CourseId is { } one ? [one] : (await db.Set<LearningPath>().SingleOrDefaultAsync(p => p.Id == body.PathId, ct))?.Data is { IsRetired: false } path ? path.CourseIds : throw new NotFoundException("Path");
        var found = await db.Set<Course>().AsNoTracking().Where(c => courses.Contains(c.Id)).ToListAsync(ct);
        if (found.Count != courses.Count)
            throw new NotFoundException("Training");
        var published = await db.Set<CourseVersion>().Where(v => courses.Contains(v.CourseId) && v.State == VersionState.Published).Select(v => v.CourseId).Distinct().CountAsync(ct);
        if (found.Any(c => c.Data.IsRetired) || published != courses.Count)
            throw new DomainException("training.not_published", "Only a training with published content can be given to people.");
        var people = await PeopleAsync(audience, ct);
        if (people.Count == 0 && !audience.HasRule)
            throw new DomainException("training.audience", "Choose who is meant.");
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        var assignment = new CourseAssignment(body.CourseId, body.PathId, audience, body.DueOn, body.DueDays, calendar.Today, user.DisplayName);
        db.Add(assignment);
        await db.SaveChangesAsync(ct);
        foreach (var course in courses)
            await SyncAsync(course, ct);
        await transaction.CommitAsync(ct);
        return (assignment.Id, people.Count);
    }

    /// <summary>The rule gives nothing to anybody any more. What people have not begun can be taken back.</summary>
    public async Task EndAsync(Guid id, bool takeBack, CancellationToken ct)
    {
        user.RequireRole(Roles.Training, Roles.HrAdmin, Roles.HrHead);
        var assignment = await db.Set<CourseAssignment>().SingleOrDefaultAsync(a => a.Id == id, ct) ?? throw new NotFoundException("Assignment");
        assignment.IsEnded = true;
        if (takeBack)
        {
            foreach (var enrolment in await db.Set<Enrolment>().Where(e => e.AssignmentId == id && e.State == EnrolmentState.Open && e.StartedAt == null).ToListAsync(ct))
                enrolment.State = EnrolmentState.Cancelled;
        }
        await db.SaveChangesAsync(ct);
    }

    /// <summary>Brings one training up to date: which version holds, who has it, and who has to repeat it.</summary>
    public async Task SyncAsync(Guid courseId, CancellationToken ct)
    {
        var own = db.Database.CurrentTransaction is null ? await db.Database.BeginTransactionAsync(ct) : null;
        await using var _ = own;
        await db.HoldAsync($"training:{courseId}", ct);
        var today = calendar.Today;
        var course = await db.Set<Course>().AsNoTracking().SingleAsync(c => c.Id == courseId, ct);
        var versions = await db.Set<CourseVersion>().Where(v => v.CourseId == courseId && v.State == VersionState.Published).OrderBy(v => v.Number).ToListAsync(ct);
        if (versions.LastOrDefault(v => v.EffectiveFrom <= today) is { } now && !course.Data.IsRetired)
        {
            var open = await db.Set<Enrolment>().Where(e => e.CourseId == courseId && e.State == EnrolmentState.Open).ToListAsync(ct);
            if (!now.IsInForce)
            {
                foreach (var version in versions.Where(v => v.Number <= now.Number))
                    version.IsInForce = true;
                await MoveAsync(open, versions, now, ct);
            }
            await GiveAsync(course, versions, now, open, today, ct);
        }
        await db.SaveChangesAsync(ct);
        if (own is not null)
            await own.CommitAsync(ct);
    }

    /// <summary>Whoever has not begun gets the new content. Whoever has begun goes on with the old one, unless everybody has to know the new one.</summary>
    private async Task MoveAsync(List<Enrolment> open, List<CourseVersion> versions, CourseVersion now, CancellationToken ct)
    {
        var numbers = versions.ToDictionary(v => v.Id, v => v.Number);
        foreach (var enrolment in open.Where(e => e.VersionId != now.Id))
        {
            var mustRepeat = versions.Any(v => v.MustRepeat && v.Number > numbers[enrolment.VersionId] && v.Number <= now.Number);
            if (enrolment.StartedAt is not null && !mustRepeat)
                continue;
            if (enrolment.StartedAt is not null)
            {
                await notifications.SendAsync(new("TrainingChanged", "", (await db.Set<Course>().AsNoTracking().SingleAsync(c => c.Id == enrolment.CourseId, ct)).Data.Title, $"{Page}/learn/{enrolment.Id}"), [enrolment.EmploymentId], ct);
                await db.Set<ItemProgress>().Where(p => p.EnrolmentId == enrolment.Id).ExecuteDeleteAsync(ct);
                (enrolment.StartedAt, enrolment.LearntAt) = (null, null);
            }
            enrolment.VersionId = now.Id;
        }
    }

    private async Task GiveAsync(Course course, List<CourseVersion> versions, CourseVersion now, List<Enrolment> open, DateOnly today, CancellationToken ct)
    {
        var paths = (await db.Set<LearningPath>().AsNoTracking().ToListAsync(ct)).Where(p => !p.Data.IsRetired && p.Data.CourseIds.Contains(course.Id)).Select(p => p.Id).ToHashSet();
        var rules = (await db.Set<CourseAssignment>().AsNoTracking().Where(a => !a.IsEnded).OrderBy(a => a.Id).ToListAsync(ct)).Where(a => a.CourseId == course.Id || (a.PathId is { } p && paths.Contains(p))).ToList();
        if (rules.Count == 0)
            return;
        var (units, people) = (await UnitsAsync(ct), await employees.EveryoneAsync(ct));
        var settings = await SettingsAsync(ct);
        var past = (await db.Set<Enrolment>().AsNoTracking().Where(e => e.CourseId == course.Id && e.State != EnrolmentState.Open).ToListAsync(ct)).ToLookup(e => e.EmploymentId);
        var (having, numbers) = (open.ToDictionary(e => e.EmploymentId), versions.ToDictionary(v => v.Id, v => v.Number));
        var given = new List<Guid>();
        foreach (var rule in rules)
        {
            foreach (var person in people.Where(p => rule.Audience.Includes(p, units)))
            {
                if (having.TryGetValue(person.Id, out var has))
                {
                    // Began by choice, and now it is a duty.
                    if (has.AssignmentId is null)
                        (has.AssignmentId, has.Due) = (rule.Id, has.Due ?? rule.DueFor(person.HireDate, today));
                    continue;
                }
                // A trainer took it off this person: the same rule does not bring it back.
                if (past[person.Id].Any(e => e.State == EnrolmentState.Cancelled && e.AssignmentId == rule.Id))
                    continue;
                var (cause, due) = (EnrolmentCause.Assigned, rule.DueFor(person.HireDate, today));
                if (past[person.Id].Where(e => e.State == EnrolmentState.Done).MaxBy(e => e.Id) is { } done)
                {
                    if (versions.Any(v => v.MustRepeat && v.Number > numbers[done.VersionId] && v.Number <= now.Number))
                        (cause, due) = (EnrolmentCause.NewVersion, today.AddDays(rule.DueDays ?? 30));
                    else if (done.ValidUntil is { } until && until.AddDays(-settings.RenewDays) <= today)
                        (cause, due) = (EnrolmentCause.Renewal, until < today ? today.AddDays(settings.RenewDays) : until);
                    else
                        continue;
                }
                var enrolment = new Enrolment(person.Id, course.Id, now.Id, rule.Id, cause, today, due);
                db.Add(enrolment);
                having[person.Id] = enrolment;
                given.Add(person.Id);
            }
        }
        if (given.Count > 0)
            await notifications.SendAsync(new("TrainingGiven", "", course.Data.Title, Page), given, ct);
    }

    public async Task RunAsync(CancellationToken ct)
    {
        foreach (var course in await db.Set<CourseVersion>().Where(v => v.State == VersionState.Published).Select(v => v.CourseId).Distinct().ToListAsync(ct))
        {
            db.ChangeTracker.Clear();
            await SyncAsync(course, ct);
        }
        db.ChangeTracker.Clear();

        // Whoever left has nothing more to learn here.
        var waiting = await db.Set<Enrolment>().Where(e => e.State == EnrolmentState.Open).Select(e => e.EmploymentId).Distinct().ToListAsync(ct);
        var left = await employees.LeftAsync(waiting, ct);
        if (left.Count > 0)
        {
            foreach (var enrolment in await db.Set<Enrolment>().Where(e => e.State == EnrolmentState.Open && left.Contains(e.EmploymentId)).ToListAsync(ct))
                enrolment.State = EnrolmentState.Cancelled;
            await db.SaveChangesAsync(ct);
        }
        await RemindAsync(ct);
    }

    /// <summary>Once some days before the last day, and once when it has passed. The manager hears of the second.</summary>
    private async Task RemindAsync(CancellationToken ct)
    {
        var (today, days) = (calendar.Today, (await SettingsAsync(ct)).RemindDays);
        var soon = today.AddDays(days);
        var due = await db.Set<Enrolment>().Where(e => e.State == EnrolmentState.Open && e.Due <= soon && (e.RemindedOn == null || (e.Due < today && e.RemindedOn <= e.Due))).ToListAsync(ct);
        if (due.Count == 0)
            return;
        var courseIds = due.Select(e => e.CourseId).Distinct().ToList();
        var titles = await db.Set<Course>().AsNoTracking().Where(c => courseIds.Contains(c.Id)).ToDictionaryAsync(c => c.Id, c => c.Data.Title, ct);
        var managers = (await employees.EveryoneAsync(ct)).ToDictionary(p => p.Id, p => p.ManagerId);
        foreach (var group in due.GroupBy(e => (e.CourseId, IsLate: e.Due < today)))
        {
            await TellAsync(group.Key.IsLate ? "TrainingLate" : "TrainingDue", titles[group.Key.CourseId], Page, group.Select(e => e.EmploymentId), ct);
            if (group.Key.IsLate)
                await TellAsync("TeamTrainingLate", titles[group.Key.CourseId], Page + "?tab=people", group.Select(e => managers.GetValueOrDefault(e.EmploymentId)).OfType<Guid>(), ct);
            foreach (var enrolment in group)
                enrolment.RemindedOn = today;
        }
        await db.SaveChangesAsync(ct);
    }

    private async Task TellAsync(string kind, string title, string link, IEnumerable<Guid> people, CancellationToken ct) =>
        await notifications.SendAsync(new(kind, "", title, link), people.Distinct().ToList(), ct);
}
