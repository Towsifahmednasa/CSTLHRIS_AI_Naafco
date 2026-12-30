using System.ComponentModel;
using Hrms.Contracts;
using Hrms.Platform;
using Microsoft.EntityFrameworkCore;

namespace Hrms.Performance;

/// <summary>What the assistant may read about performance. Marks and the words of a review stay out: people read those themselves.</summary>
internal sealed class PerformanceTools(HrmsDbContext db, ICurrentUser user, BusinessCalendar calendar, IEmployeeDirectory employees, GoalService goals, ITrainingHints trainings) : IAssistantTools
{
    public IEnumerable<AssistantTool> Tools =>
    [
        new("get_goals", "The agreed goals of one person in the running cycle, with target, what was reached, weight and day. Works for the person asking, their team, and for HR everybody.", GoalsOf),
        new("get_team_performance", "For each person of the team, or for HR everybody: whether goals are agreed, their average progress, and whether the own and the manager's review are written. No marks.", Team),
        new("get_skills", "The skills of one person: the level seen by the manager, the own view, the level the job needs, and open development steps. Same rights as get_goals.", Skills),
    ];

    private async Task<object> GoalsOf([Description("Empty for the person asking.")] string? employeeNo = null, CancellationToken ct = default)
    {
        var id = await WhoAsync(employeeNo, ct);
        var cycles = await db.Set<Cycle>().AsNoTracking().Where(c => c.State != CycleState.Closed).OrderByDescending(c => c.From).Take(3).ToListAsync(ct);
        var answer = new List<object>();
        foreach (var cycle in cycles)
            answer.Add(new
            {
                cycle.Name, State = cycle.State.ToString(), cycle.From, cycle.To, cycle.SelfDue, cycle.ManagerDue,
                Goals = (await goals.HeldAsync(cycle.Id, id, ct)).Select(g => new { g.Data.Title, g.Data.Start, g.Data.Target, g.Data.Unit, Reached = g.Actual, PercentOfWay = g.Progress, g.Data.Weight, g.Data.Due, g.UpdatedOn }),
            });
        return answer.Count == 0 ? "No cycle is running." : answer;
    }

    private async Task<object> Team(CancellationToken ct = default)
    {
        if (await db.Set<Cycle>().AsNoTracking().Where(c => c.State != CycleState.Closed).OrderByDescending(c => c.From).FirstOrDefaultAsync(ct) is not { } cycle)
            return "No cycle is running.";
        var (total, people) = await employees.VisibleAsync(calendar.Today, null, 0, 200, ct);
        people = people.Where(p => user.IsHr() || p.ManagerId == user.EmploymentId).ToList();
        var ids = people.Select(p => p.Id).ToList();
        var held = (await db.Set<Goal>().AsNoTracking().Where(g => g.CycleId == cycle.Id && !g.IsDropped && ids.Contains(g.EmploymentId!.Value)).ToListAsync(ct)).ToLookup(g => g.EmploymentId!.Value);
        var reviews = await db.Set<Review>().AsNoTracking().Where(r => r.CycleId == cycle.Id && ids.Contains(r.EmploymentId)).Select(r => new { r.EmploymentId, Self = r.SelfAt != null, Manager = r.ManagerAt != null }).ToDictionaryAsync(r => r.EmploymentId, ct);
        return new
        {
            cycle.Name, State = cycle.State.ToString(), cycle.SelfDue, cycle.ManagerDue, IsWhole = !user.IsHr() || total <= 200,
            People = people.Select(p => new
            {
                p.EmployeeNo, p.FullName, p.Position, Goals = held[p.Id].Count(), AverageProgress = held[p.Id].Any() ? (int?)held[p.Id].Average(g => g.Progress) : null,
                OwnReviewWritten = reviews.GetValueOrDefault(p.Id)?.Self, ManagerReviewWritten = reviews.GetValueOrDefault(p.Id)?.Manager,
            }),
        };
    }

    private async Task<object> Skills([Description("Empty for the person asking.")] string? employeeNo = null, CancellationToken ct = default) =>
        await SkillEndpoints.ProfileAsync(await WhoAsync(employeeNo, ct), db, goals, trainings, user, ct);

    private async Task<Guid> WhoAsync(string? employeeNo, CancellationToken ct)
    {
        var id = string.IsNullOrWhiteSpace(employeeNo) ? user.EmploymentId ?? throw new DomainException("time.no_employee", "This account is not linked to an employee.")
            : (await employees.IdsByNumberAsync([employeeNo.Trim()], ct)).Values.FirstOrDefault();
        return (await goals.StandingAsync(id, ct)).Employee.Id;
    }
}

/// <summary>For trainings, which close the gaps that this module shows.</summary>
internal sealed class SkillCatalogue(HrmsDbContext db, ICurrentUser user) : ISkillCatalogue
{
    public async Task<IReadOnlyList<Choice>> SkillsAsync(CancellationToken ct) => (await db.Set<Competency>().AsNoTracking().OrderBy(c => c.Code).ToListAsync(ct))
        .Where(c => c.Rules.IsActive).Select(c => new Choice(c.Id, SkillEndpoints.NameOf(c, user.Language == "bn"))).ToList();

    public async Task<IReadOnlyDictionary<Guid, int>> MissingAsync(EmployeeInfo employee, CancellationToken ct)
    {
        var levels = SkillEndpoints.Current(await db.Set<SkillLevel>().AsNoTracking().Where(l => l.EmploymentId == employee.Id).ToListAsync(ct));
        return SkillNeed.For(await db.Set<SkillNeed>().AsNoTracking().ToListAsync(ct), employee.DepartmentId, employee.GradeId)
            .Where(n => (levels.GetValueOrDefault(n.Key)?.Level ?? 0) < n.Value).ToDictionary(n => n.Key, n => n.Value);
    }
}
