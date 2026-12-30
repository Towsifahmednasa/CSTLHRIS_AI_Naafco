using Hrms.Contracts;
using Hrms.Platform;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;

namespace Hrms.Learning;

/// <summary>How far people are: for a manager the team, for a trainer everybody.</summary>
internal static class ReportEndpoints
{
    private const int PageSize = 50;

    public enum Standing { Open, Late, Done, Ending }

    private sealed record Row(Enrolment Enrolment, EmployeeInfo Person, string Course);

    public static void MapReports(this RouteGroupBuilder training)
    {
        training.MapGet("/people", async (HrmsDbContext db, IEmployeeDirectory employees, IPositionDirectory positions, AssignmentService assignments, BusinessCalendar calendar, ICurrentUser user, CancellationToken ct,
            Guid? courseId = null, Guid? unitId = null, Standing? standing = null, string? search = null, bool team = false, int page = 1) =>
        {
            var rows = await RowsAsync(courseId, unitId, standing, search, team, db, employees, assignments, calendar, user, ct);
            var shown = rows.Skip((Math.Max(page, 1) - 1) * PageSize).Take(PageSize).ToList();
            var (_, items, progress) = await TrainingEndpoints.PartsAsync(shown.Select(r => r.Enrolment).ToList(), db, ct);
            var myTeam = user.EmploymentId is { } me ? (await employees.TeamAsync(me, ct)).ToHashSet() : [];
            var today = calendar.Today;
            return new
            {
                Total = rows.Count, PageSize, Items = shown.Select(r => new
                {
                    r.Enrolment.Id, EmploymentId = r.Person.Id, r.Person.EmployeeNo, r.Person.FullName, r.Person.Department, r.Course, State = r.Enrolment.State.ToString(), r.Enrolment.Due, r.Enrolment.DoneOn, r.Enrolment.ValidUntil,
                    IsLate = r.Enrolment.State == EnrolmentState.Open && r.Enrolment.Due < today, Percent = TrainingEndpoints.PercentOf(items[r.Enrolment.VersionId], progress[r.Enrolment.Id]), IsLearnt = r.Enrolment.LearntAt is not null,
                    r.Enrolment.Effect, r.Enrolment.EffectNote, CanJudge = r.Enrolment.State == EnrolmentState.Done && myTeam.Contains(r.Person.Id),
                }),
                // A manager filters too, and does not get the lists of a trainer.
                Courses = (await db.Set<Course>().AsNoTracking().OrderBy(c => c.Code).ToListAsync(ct)).Select(c => new { c.Id, Title = c.Title(user.Language == "bn") }), Units = user.IsTrainer() ? (await positions.ChoicesAsync(ct)).Units : [],
            };
        });
        training.MapGet("/people.xlsx", async (HrmsDbContext db, IEmployeeDirectory employees, AssignmentService assignments, BusinessCalendar calendar, ICurrentUser user, CancellationToken ct,
            Guid? courseId = null, Guid? unitId = null, Standing? standing = null, string? search = null, bool team = false) =>
        {
            var today = calendar.Today;
            var rows = await RowsAsync(courseId, unitId, standing, search, team, db, employees, assignments, calendar, user, ct);
            return Excel.File("trainings", ["Employee no", "Name", "Department", "Position", "Training", "Status", "Last day", "Finished", "Valid until"], rows.Select(r => new object?[]
            {
                r.Person.EmployeeNo, r.Person.FullName, r.Person.Department, r.Person.Position, r.Course, r.Enrolment.State == EnrolmentState.Done ? "Finished" : r.Enrolment.Due < today ? "Late" : "Open", r.Enrolment.Due, r.Enrolment.DoneOn, r.Enrolment.ValidUntil,
            }));
        });

        // For the page of one employee: the person, the manager and HR.
        training.MapGet("/employees/{id:guid}", async (Guid id, HrmsDbContext db, IEmployeeDirectory employees, BusinessCalendar calendar, ICurrentUser user, CancellationToken ct) =>
        {
            var person = await employees.GetVisibleAsync(id, calendar.Today, ct);
            if (id != user.EmploymentId && person.ManagerId != user.EmploymentId && !user.IsHr())
                throw new NotFoundException("Employee");
            var (bangla, today) = (user.Language == "bn", calendar.Today);
            var enrolments = await db.Set<Enrolment>().AsNoTracking().Where(e => e.EmploymentId == id && e.State != EnrolmentState.Cancelled).OrderByDescending(e => e.Id).ToListAsync(ct);
            var courses = (await db.Set<Course>().AsNoTracking().ToListAsync(ct)).ToDictionary(c => c.Id, c => c.Title(bangla));
            var certificates = await db.Set<Certificate>().AsNoTracking().Where(c => c.EmploymentId == id && c.State != CertificateState.Waiting).ToDictionaryAsync(c => c.EnrolmentId, ct);
            return enrolments.Select(e => new
            {
                e.Id, Title = courses[e.CourseId], State = e.State.ToString(), e.Due, e.DoneOn, e.ValidUntil, IsLate = e.State == EnrolmentState.Open && e.Due < today,
                CertificateId = certificates.GetValueOrDefault(e.Id)?.Id, Certificate = certificates.TryGetValue(e.Id, out var c) ? TrainingEndpoints.StateOf(c, today) : null, c?.Percent,
            });
        });

        training.MapGet("/report", async (HrmsDbContext db, IEmployeeDirectory employees, CourseService trainings, BusinessCalendar calendar, ICurrentUser user, CancellationToken ct) =>
        {
            trainings.RequireTrainer();
            var (today, bangla) = (calendar.Today, user.Language == "bn");
            var people = (await employees.EveryoneAsync(ct)).ToDictionary(p => p.Id);
            var enrolments = (await db.Set<Enrolment>().Where(e => e.State != EnrolmentState.Cancelled).Select(e => new { e.Id, e.CourseId, e.EmploymentId, e.State, e.Due, e.DoneOn, e.Stars, e.Effect }).ToListAsync(ct)).Where(e => people.ContainsKey(e.EmploymentId)).ToList();
            var spent = await (from p in db.Set<ItemProgress>() join e in db.Set<Enrolment>() on p.EnrolmentId equals e.Id group p.Seconds by e.CourseId into g select new { g.Key, Seconds = g.Sum(s => (long)s) }).ToDictionaryAsync(x => x.Key, x => x.Seconds, ct);
            var attempts = (await (from a in db.Set<Attempt>() join x in db.Set<Exam>() on a.ExamId equals x.Id where a.State == AttemptState.Marked select new { a.ExamId, x.CourseId, a.IsPassed, a.Percent, a.EmploymentId }).ToListAsync(ct));
            var (byCourse, tries) = (enrolments.ToLookup(e => e.CourseId), attempts.ToLookup(a => a.CourseId));
            var courses = await db.Set<Course>().AsNoTracking().OrderBy(c => c.Code).ToListAsync(ct);
            var mandatory = courses.Where(c => c.Data.IsMandatory).Select(c => c.Id).ToHashSet();
            static decimal? Average(IEnumerable<int?> values) => values.Average() is { } a ? Math.Round((decimal)a, 1) : null;
            return new
            {
                People = people.Count, Open = enrolments.Count(e => e.State == EnrolmentState.Open), Late = enrolments.Count(e => e.State == EnrolmentState.Open && e.Due < today), Done = enrolments.Count(e => e.State == EnrolmentState.Done),
                Hours = Math.Round(spent.Values.Sum() / 3600m, 1), Attempts = attempts.Count, PassPercent = attempts.Count == 0 ? (int?)null : 100 * attempts.Count(a => a.IsPassed == true) / attempts.Count,
                Certificates = await db.Set<Certificate>().CountAsync(c => c.State == CertificateState.Valid && (c.ValidUntil == null || c.ValidUntil >= today), ct),
                Courses = courses.Where(c => byCourse[c.Id].Any()).Select(c =>
                {
                    var (mine, tried) = (byCourse[c.Id].ToList(), tries[c.Id].ToList());
                    return new
                    {
                        c.Id, Title = c.Title(bangla), Given = mine.Count, Done = mine.Count(e => e.State == EnrolmentState.Done), Late = mine.Count(e => e.State == EnrolmentState.Open && e.Due < today), Hours = Math.Round(spent.GetValueOrDefault(c.Id) / 3600m, 1),
                        Attempts = tried.Count, PassPercent = tried.Count == 0 ? (int?)null : 100 * tried.Count(a => a.IsPassed == true) / tried.Count, Stars = Average(mine.Select(e => e.Stars)), Effect = Average(mine.Select(e => e.Effect)),
                    };
                }),
                // Only what people must do: a unit is not behind because nobody chose anything.
                Departments = enrolments.Where(e => mandatory.Contains(e.CourseId)).GroupBy(e => people[e.EmploymentId].Department).OrderBy(g => g.Key)
                    .Select(g => new { Department = g.Key, Given = g.Count(), Done = g.Count(e => e.State == EnrolmentState.Done), Late = g.Count(e => e.State == EnrolmentState.Open && e.Due < today) }),
            };
        });
    }

    private static async Task<List<Row>> RowsAsync(Guid? courseId, Guid? unitId, Standing? standing, string? search, bool team, HrmsDbContext db, IEmployeeDirectory employees, AssignmentService assignments, BusinessCalendar calendar, ICurrentUser user, CancellationToken ct)
    {
        IEnumerable<EmployeeInfo> people = await employees.EveryoneAsync(ct);
        if (team || !user.IsTrainer())
        {
            var mine = user.EmploymentId is { } me ? (await employees.TeamAsync(me, ct)).ToHashSet() : [];
            people = people.Where(p => mine.Contains(p.Id));
        }
        if (unitId is { } unit)
        {
            var (audience, units) = (new Audience(false, [unit], [], [], [], [], null, null), await assignments.UnitsAsync(ct));
            people = people.Where(p => audience.Includes(p, units));
        }
        if (!string.IsNullOrWhiteSpace(search))
            people = people.Where(p => p.FullName.Contains(search.Trim(), StringComparison.OrdinalIgnoreCase) || p.EmployeeNo.Contains(search.Trim(), StringComparison.OrdinalIgnoreCase));
        var known = people.ToDictionary(p => p.Id);
        var (today, soon) = (calendar.Today, calendar.Today.AddDays((await assignments.SettingsAsync(ct)).RenewDays));
        var titles = (await db.Set<Course>().AsNoTracking().ToListAsync(ct)).ToDictionary(c => c.Id, c => c.Title(user.Language == "bn"));
        var query = db.Set<Enrolment>().AsNoTracking().Where(e => e.State != EnrolmentState.Cancelled && (courseId == null || e.CourseId == courseId));
        query = standing switch
        {
            Standing.Open => query.Where(e => e.State == EnrolmentState.Open),
            Standing.Late => query.Where(e => e.State == EnrolmentState.Open && e.Due < today),
            Standing.Done => query.Where(e => e.State == EnrolmentState.Done),
            Standing.Ending => query.Where(e => e.State == EnrolmentState.Done && e.ValidUntil <= soon),
            _ => query,
        };
        return (await query.ToListAsync(ct)).Where(e => known.ContainsKey(e.EmploymentId)).Select(e => new Row(e, known[e.EmploymentId], titles[e.CourseId]))
            .OrderBy(r => r.Enrolment.State).ThenBy(r => r.Enrolment.Due ?? DateOnly.MaxValue).ThenBy(r => r.Person.EmployeeNo).ThenBy(r => r.Course).ToList();
    }
}
