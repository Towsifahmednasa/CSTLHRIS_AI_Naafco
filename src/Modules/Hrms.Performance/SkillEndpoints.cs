using Hrms.Contracts;
using Hrms.Platform;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;

namespace Hrms.Performance;

public sealed record NeedBody(Guid CompetencyId, Guid? DepartmentId, Guid? GradeId, int Level);
public sealed record LevelBody(Guid CompetencyId, int Level, string? Note);
public sealed record CareerBody(Guid FromId, Guid ToId);
public sealed record SuccessionBody(LossRisk Risk, List<Successor>? Successors);

/// <summary>What jobs need, what people can do, and what lies between.</summary>
internal static class SkillEndpoints
{
    public static string NameOf(Competency c, bool bangla) => bangla ? c.Rules.NameBn ?? c.Rules.Name : c.Rules.Name;
    public static string GroupOf(Competency c, bool bangla) => bangla ? c.Rules.GroupBn ?? c.Rules.Group : c.Rules.Group;

    public static string? AboutOf(Competency c, bool bangla) => bangla ? c.Rules.AboutBn ?? c.Rules.About : c.Rules.About;

    public static void MapSkills(this RouteGroupBuilder skills)
    {
        skills.MapGet("/needs", async (HrmsDbContext db, ICurrentUser user, CancellationToken ct) =>
        {
            user.RequireRole(Roles.HrAdmin, Roles.HrHead);
            return await db.Set<SkillNeed>().AsNoTracking().OrderBy(n => n.Id).Select(n => new { n.CompetencyId, n.DepartmentId, n.GradeId, n.Level }).ToListAsync(ct);
        });
        skills.MapPut("/needs", async (List<NeedBody> body, HrmsDbContext db, GoalService goals, ICurrentUser user, CancellationToken ct) =>
        {
            user.RequireRole(Roles.HrAdmin, Roles.HrHead);
            var most = (await goals.SettingsAsync(ct)).Levels.Count;
            var known = await db.Set<Competency>().Select(c => c.Id).ToListAsync(ct);
            if (body.Count > 2000 || body.Any(n => n.Level < 1 || n.Level > most || !known.Contains(n.CompetencyId)) || body.DistinctBy(n => (n.CompetencyId, n.DepartmentId, n.GradeId)).Count() != body.Count)
                throw new DomainException("skills.needs", "Each line needs a skill and a level, and no line may stand twice.");
            var old = await db.Set<SkillNeed>().ToListAsync(ct);
            db.RemoveRange(old.Where(o => !body.Contains(new(o.CompetencyId, o.DepartmentId, o.GradeId, o.Level))));
            db.AddRange(body.Where(n => !old.Any(o => new NeedBody(o.CompetencyId, o.DepartmentId, o.GradeId, o.Level) == n)).Select(n => new SkillNeed(n.CompetencyId, n.DepartmentId, n.GradeId, n.Level)));
            await db.SaveChangesAsync(ct);
            return body;
        });

        skills.MapGet("/people/{id:guid}", (Guid id, HrmsDbContext db, GoalService goals, ITrainingHints trainings, ICurrentUser user, CancellationToken ct) => ProfileAsync(id, db, goals, trainings, user, ct));
        skills.MapPost("/people/{id:guid}/levels", async (Guid id, List<LevelBody> body, HrmsDbContext db, GoalService goals, BusinessCalendar calendar, ICurrentUser user, CancellationToken ct) =>
        {
            var standing = await goals.StandingAsync(id, ct);
            var most = (await goals.SettingsAsync(ct)).Levels.Count;
            var known = (await db.Set<Competency>().AsNoTracking().ToListAsync(ct)).Where(c => c.Rules.IsActive).Select(c => c.Id).ToHashSet();
            if (body.Count is 0 or > 300 || body.Any(l => l.Level < 1 || l.Level > most || !known.Contains(l.CompetencyId)) || body.DistinctBy(l => l.CompetencyId).Count() != body.Count)
                throw new DomainException("skills.level", "Choose a skill and one of the levels.");
            db.AddRange(body.Select(l => new SkillLevel(id, l.CompetencyId, l.Level, standing.IsSelf ? SkillSource.Self : SkillSource.Manager, PerformanceModule.Long(l.Note), calendar.Today, user.DisplayName)));
            await db.SaveChangesAsync(ct);
            return new { Id = id };
        });
        skills.MapPost("/people/{id:guid}/steps", async (Guid id, DevelopmentBody body, HrmsDbContext db, GoalService goals, CancellationToken ct) =>
        {
            await goals.StandingAsync(id, ct);
            var step = new DevelopmentStep(id);
            await SetAsync(step, body, db, ct);
            db.Add(step);
            await db.SaveChangesAsync(ct);
            return Results.Json(new { step.Id }, statusCode: StatusCodes.Status201Created);
        });
        skills.MapPut("/steps/{id:guid}", async (Guid id, DevelopmentBody body, HrmsDbContext db, GoalService goals, CancellationToken ct) => await ChangeStepAsync(id, step => SetAsync(step, body, db, ct), db, goals, ct));
        skills.MapPost("/steps/{id:guid}/done", async (Guid id, StepBody body, HrmsDbContext db, GoalService goals, BusinessCalendar calendar, CancellationToken ct) => await ChangeStepAsync(id, step =>
        {
            step.DoneOn = body.IsDone ? calendar.Today : null;
            return Task.CompletedTask;
        }, db, goals, ct));
        skills.MapDelete("/steps/{id:guid}", async (Guid id, HrmsDbContext db, GoalService goals, CancellationToken ct) => await ChangeStepAsync(id, step =>
        {
            db.Remove(step);
            return Task.CompletedTask;
        }, db, goals, ct));

        // Everybody against every skill, for the team of a manager or for HR.
        skills.MapGet("/matrix", async (HrmsDbContext db, GoalService goals, IEmployeeDirectory employees, BusinessCalendar calendar, ICurrentUser user, CancellationToken ct, Guid? departmentId = null) =>
        {
            var people = await MatrixPeopleAsync(departmentId, employees, calendar, user, ct);
            var (competencies, needs, levels) = await LoadAsync(people.Select(p => p.Id).ToList(), db, ct);
            var bangla = user.Language == "bn";
            var rows = people.Select(p => (Person: p, Need: SkillNeed.For(needs, p.DepartmentId, p.GradeId), Has: Current(levels[p.Id]))).ToList();
            return new
            {
                Skills = competencies.Where(c => c.Rules.IsActive).Select(c => new
                {
                    c.Id, Name = NameOf(c, bangla), Group = GroupOf(c, bangla), Below = rows.Count(r => r.Need.TryGetValue(c.Id, out var need) && (r.Has.GetValueOrDefault(c.Id)?.Level ?? 0) < need),
                }),
                // More would not fit on a screen. The numbers above count everybody.
                IsCut = people.Count > 200,
                People = rows.Take(200).Select(r => new { r.Person.Id, r.Person.EmployeeNo, r.Person.FullName, r.Person.Position, r.Need, Has = r.Has.ToDictionary(x => x.Key, x => x.Value.Level) }),
            };
        });
        skills.MapGet("/gaps.xlsx", async (HrmsDbContext db, GoalService goals, IEmployeeDirectory employees, BusinessCalendar calendar, ICurrentUser user, CancellationToken ct, Guid? departmentId = null) =>
        {
            var people = await MatrixPeopleAsync(departmentId, employees, calendar, user, ct);
            var (competencies, needs, levels) = await LoadAsync(people.Select(p => p.Id).ToList(), db, ct);
            var names = competencies.Where(c => c.Rules.IsActive).ToDictionary(c => c.Id, c => c.Rules.Name);
            var rows = people.SelectMany(p =>
            {
                var has = Current(levels[p.Id]);
                return SkillNeed.For(needs, p.DepartmentId, p.GradeId).Where(n => names.ContainsKey(n.Key) && (has.GetValueOrDefault(n.Key)?.Level ?? 0) < n.Value)
                    .Select(n => new object?[] { p.EmployeeNo, p.FullName, p.Department, p.Position, names[n.Key], n.Value, has.GetValueOrDefault(n.Key)?.Level });
            });
            return Excel.File("skill-gaps", ["Employee no", "Name", "Department", "Position", "Skill", "Needed", "Seen"], rows);
        });

        skills.MapGet("/career", async (HrmsDbContext db, IPositionDirectory positions, ICurrentUser user, CancellationToken ct) =>
        {
            user.RequireRole(Roles.HrAdmin, Roles.HrHead);
            var steps = await db.Set<CareerStep>().AsNoTracking().OrderBy(s => s.Id).ToListAsync(ct);
            var found = await positions.GetAsync(steps.SelectMany(s => new[] { s.FromId, s.ToId }).Distinct().ToList(), ct);
            return steps.Select(s => new { s.Id, s.FromId, From = found.GetValueOrDefault(s.FromId)?.Title, s.ToId, To = found.GetValueOrDefault(s.ToId)?.Title });
        });
        skills.MapPost("/career", async (CareerBody body, HrmsDbContext db, IPositionDirectory positions, ICurrentUser user, CancellationToken ct) =>
        {
            if (body.FromId == body.ToId || (await positions.GetAsync([body.FromId, body.ToId], ct)).Count != 2 || await db.Set<CareerStep>().AnyAsync(s => s.FromId == body.FromId && s.ToId == body.ToId, ct))
                throw new DomainException("skills.career", "Choose two different positions that are not joined yet.");
            return await PerformanceModule.AddAsync(new CareerStep(body.FromId, body.ToId), db, user, ct);
        });
        skills.MapDelete("/career/{id:guid}", (Guid id, HrmsDbContext db, ICurrentUser user, CancellationToken ct) => PerformanceModule.ChangeAsync<CareerStep>(id, s => db.Remove(s), db, user, ct));

        skills.MapGet("/succession", async (HrmsDbContext db, IPositionDirectory positions, IEmployeeDirectory employees, ICurrentUser user, CancellationToken ct) =>
        {
            user.RequireRole(Roles.HrAdmin, Roles.HrHead);
            var plans = await db.Set<SuccessionPlan>().AsNoTracking().ToListAsync(ct);
            var found = await positions.GetAsync(plans.Select(p => p.PositionId).ToList(), ct);
            var holders = new Dictionary<Guid, IReadOnlyList<Guid>>();
            foreach (var plan in plans)
                holders[plan.PositionId] = await employees.HoldersAsync(plan.PositionId, ct);
            var ids = holders.Values.SelectMany(h => h).Concat(plans.SelectMany(p => p.Successors.Select(s => s.EmploymentId))).Distinct().ToList();
            var (names, left) = (await employees.NamesAsync(ids, ct), await employees.LeftAsync(ids, ct));
            // Those without anybody ready, and those most at risk, first.
            return plans.OrderBy(p => p.Successors.Any(s => s.Readiness == Readiness.Now && !left.Contains(s.EmploymentId))).ThenByDescending(p => p.Risk).Select(p => new
            {
                p.PositionId, Position = found.GetValueOrDefault(p.PositionId)?.Title, Department = found.GetValueOrDefault(p.PositionId)?.Department, Risk = p.Risk.ToString(),
                Holders = holders[p.PositionId].Select(h => names.GetValueOrDefault(h)), Successors = p.Successors.Select(s => new { s.EmploymentId, Name = names.GetValueOrDefault(s.EmploymentId), Readiness = s.Readiness.ToString(), s.Note, HasLeft = left.Contains(s.EmploymentId) }),
            });
        });
        skills.MapPut("/succession/{positionId:guid}", async (Guid positionId, SuccessionBody body, HrmsDbContext db, IPositionDirectory positions, IEmployeeDirectory employees, ICurrentUser user, CancellationToken ct) =>
        {
            user.RequireRole(Roles.HrAdmin, Roles.HrHead);
            var successors = (body.Successors ?? []).Select(s => s with { Note = PerformanceModule.Optional(s.Note) }).ToList();
            var ids = successors.Select(s => s.EmploymentId).Distinct().ToList();
            if ((await positions.GetAsync([positionId], ct)).Count == 0)
                throw new NotFoundException("Position");
            if (ids.Count != successors.Count || ids.Count > 20 || (await employees.HoldersAsync(positionId, ct)).Intersect(ids).Any() || (await employees.NamesAsync(ids, ct)).Count != ids.Count)
                throw new DomainException("skills.successors", "Name each person once, up to 20, and not the one who holds the job now.");
            var plan = await db.Set<SuccessionPlan>().SingleOrDefaultAsync(p => p.PositionId == positionId, ct);
            if (plan is null)
                db.Add(plan = new SuccessionPlan(positionId));
            plan.Set(body.Risk, successors);
            await db.SaveChangesAsync(ct);
            return new { Id = positionId };
        });
        skills.MapDelete("/succession/{positionId:guid}", async (Guid positionId, HrmsDbContext db, ICurrentUser user, CancellationToken ct) =>
        {
            user.RequireRole(Roles.HrAdmin, Roles.HrHead);
            db.Remove(await db.Set<SuccessionPlan>().SingleOrDefaultAsync(p => p.PositionId == positionId, ct) ?? throw new NotFoundException("Plan"));
            await db.SaveChangesAsync(ct);
            return new { Id = positionId };
        });
    }

    /// <summary>One person against the own job, and against the jobs that usually come next.</summary>
    public static async Task<object> ProfileAsync(Guid id, HrmsDbContext db, GoalService goals, ITrainingHints trainings, ICurrentUser user, CancellationToken ct)
    {
        var standing = await goals.StandingAsync(id, ct);
        var (competencies, needs, levels) = await LoadAsync([id], db, ct);
        var (mine, bangla) = (levels[id].ToList(), user.Language == "bn");
        var (has, own) = (Current(mine), mine.Where(l => l.Source == SkillSource.Self).GroupBy(l => l.CompetencyId).ToDictionary(g => g.Key, g => g.MaxBy(l => l.Id)!));
        var need = SkillNeed.For(needs, standing.Employee.DepartmentId, standing.Employee.GradeId);
        var next = await goals.NextJobsAsync(standing.Employee.PositionId, ct);
        var names = competencies.ToDictionary(c => c.Id, c => NameOf(c, bangla));
        var hints = await trainings.BySkillAsync(ct);
        return new
        {
            Employee = new { standing.Employee.Id, standing.Employee.FullName, standing.Employee.EmployeeNo, standing.Employee.Position, standing.Employee.Department }, standing.IsSelf,
            Skills = competencies.Where(c => c.Rules.IsActive || has.ContainsKey(c.Id)).Select(c => new
            {
                c.Id, Name = names[c.Id], Group = GroupOf(c, bangla), About = AboutOf(c, bangla), Need = need.TryGetValue(c.Id, out var n) ? n : (int?)null,
                Level = has.GetValueOrDefault(c.Id)?.Level, SeenBy = has.GetValueOrDefault(c.Id)?.ByName, SeenOn = has.GetValueOrDefault(c.Id)?.On, has.GetValueOrDefault(c.Id)?.Note, Own = own.GetValueOrDefault(c.Id)?.Level,
                // Only where something is missing: a list of everything helps nobody.
                Trainings = need.TryGetValue(c.Id, out var wanted) && (has.GetValueOrDefault(c.Id)?.Level ?? 0) < wanted ? hints[c.Id] : [],
            }),
            Steps = (await db.Set<DevelopmentStep>().AsNoTracking().Where(s => s.EmploymentId == id).OrderBy(s => s.Due).ToListAsync(ct))
                .Select(s => new { s.Id, s.CompetencyId, Skill = s.CompetencyId is { } c ? names.GetValueOrDefault(c) : null, s.What, Way = s.Way.ToString(), s.Due, s.Note, s.DoneOn }),
            Next = next.Select(p => new
            {
                p.Id, p.Title, p.Department, p.Grade,
                Missing = SkillNeed.For(needs, p.DepartmentId, p.GradeId).Where(x => names.ContainsKey(x.Key) && (has.GetValueOrDefault(x.Key)?.Level ?? 0) < x.Value).Select(x => new { Skill = names[x.Key], Need = x.Value, has.GetValueOrDefault(x.Key)?.Level }),
            }),
        };
    }

    internal static Dictionary<Guid, SkillLevel> Current(IEnumerable<SkillLevel> levels) => levels.Where(l => l.Source == SkillSource.Manager).GroupBy(l => l.CompetencyId).ToDictionary(g => g.Key, g => g.MaxBy(l => l.Id)!);

    internal static async Task<IReadOnlyList<EmployeeInfo>> MatrixPeopleAsync(Guid? departmentId, IEmployeeDirectory employees, BusinessCalendar calendar, ICurrentUser user, CancellationToken ct) =>
        (await employees.VisibleAsync(calendar.Today, null, 0, int.MaxValue, ct)).Items.Where(p => (user.IsHr() || p.ManagerId == user.EmploymentId) && (departmentId is null || p.DepartmentId == departmentId)).ToList();

    private static async Task<(List<Competency>, List<SkillNeed>, ILookup<Guid, SkillLevel>)> LoadAsync(List<Guid> people, HrmsDbContext db, CancellationToken ct) => (
        (await db.Set<Competency>().AsNoTracking().ToListAsync(ct)).OrderBy(c => c.Rules.Group).ThenBy(c => c.Code).ToList(), await db.Set<SkillNeed>().AsNoTracking().ToListAsync(ct),
        (await db.Set<SkillLevel>().AsNoTracking().Where(l => people.Contains(l.EmploymentId)).ToListAsync(ct)).ToLookup(l => l.EmploymentId));

    private static async Task SetAsync(DevelopmentStep step, DevelopmentBody body, HrmsDbContext db, CancellationToken ct)
    {
        if (body.CompetencyId is { } id && !await db.Set<Competency>().AnyAsync(c => c.Id == id, ct))
            throw new NotFoundException("Skill");
        step.Set(body);
    }

    private static async Task<object> ChangeStepAsync(Guid id, Func<DevelopmentStep, Task> change, HrmsDbContext db, GoalService goals, CancellationToken ct)
    {
        var step = await db.Set<DevelopmentStep>().SingleOrDefaultAsync(s => s.Id == id, ct) ?? throw new NotFoundException("Step");
        await goals.StandingAsync(step.EmploymentId, ct);
        await change(step);
        await db.SaveChangesAsync(ct);
        return new { Id = id };
    }
}
