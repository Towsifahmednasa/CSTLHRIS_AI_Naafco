using Hrms.Contracts;
using Hrms.Platform;
using Microsoft.EntityFrameworkCore;

namespace Hrms.Learning;

/// <summary>Trainings with a day: the caller's own, those of the team, and for trainers one line for each course.</summary>
internal sealed class DueTrainings(HrmsDbContext db, ICurrentUser user, IEmployeeDirectory employees) : IOpenMatters
{
    public async Task<IReadOnlyList<Matter>> MattersAsync(DateOnly until, CancellationToken ct)
    {
        var team = user.EmploymentId is { } me ? (await employees.TeamAsync(me, ct)).Append(me).ToList() : [];
        var isTrainer = user.IsTrainer();
        var open = await db.Set<Enrolment>().Where(e => e.State == EnrolmentState.Open && e.Due <= until && (isTrainer || team.Contains(e.EmploymentId))).Select(e => new { e.Id, e.EmploymentId, e.CourseId, Due = e.Due!.Value }).ToListAsync(ct);
        var courseIds = open.Select(e => e.CourseId).Distinct().ToList();
        var courses = await db.Set<Course>().AsNoTracking().Where(c => courseIds.Contains(c.Id)).ToDictionaryAsync(c => c.Id, c => c.Title(user.Language == "bn"), ct);
        if (isTrainer)
        {
            var staff = (await employees.EveryoneAsync(ct)).Select(p => p.Id).ToHashSet();
            var own = open.Where(e => e.EmploymentId == user.EmploymentId).Select(e => new Matter("Training", courses[e.CourseId], null, null, e.Due, $"/training/learn/{e.Id}"));
            return open.Where(e => e.EmploymentId != user.EmploymentId && staff.Contains(e.EmploymentId)).GroupBy(e => e.CourseId)
                .Select(g => new Matter("Training", courses[g.Key], null, null, g.Min(e => e.Due), "/training-admin?tab=people", g.Count())).Concat(own).ToList();
        }
        var names = await employees.NamesAsync(open.Select(e => e.EmploymentId).Distinct().ToList(), ct);
        return open.Select(e => e.EmploymentId == user.EmploymentId ? new Matter("Training", courses[e.CourseId], null, null, e.Due, $"/training/learn/{e.Id}")
            : new Matter("Training", courses[e.CourseId], names.GetValueOrDefault(e.EmploymentId), names.GetValueOrDefault(e.EmploymentId), e.Due, $"/employees/{e.EmploymentId}?tab=training")).ToList();
    }
}
