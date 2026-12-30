using Hrms.Contracts;
using Hrms.Platform;
using Microsoft.EntityFrameworkCore;

namespace Hrms.Learning;

internal sealed class TrainingFigures(HrmsDbContext db, BusinessCalendar calendar) : ITrainingFigures
{
    public async Task<IReadOnlyList<TrainingFigure>> StateAsync(CancellationToken ct)
    {
        var today = calendar.Today;
        var mandatory = (await db.Set<Course>().AsNoTracking().ToListAsync(ct)).Where(c => c.Data.IsMandatory).Select(c => c.Id).ToHashSet();
        var enrolments = await db.Set<Enrolment>().Where(e => e.State != EnrolmentState.Cancelled).Select(e => new { e.Id, e.EmploymentId, e.CourseId, e.State, e.Due, e.ValidUntil }).ToListAsync(ct);
        // Only the newest time counts: a training that comes again every year is due again.
        return enrolments.GroupBy(e => (e.EmploymentId, e.CourseId)).Select(g => g.MaxBy(e => e.Id)!)
            .Select(e => new TrainingFigure(e.EmploymentId, mandatory.Contains(e.CourseId), e.State == EnrolmentState.Done && !(e.ValidUntil < today), e.State == EnrolmentState.Open ? e.Due < today : e.ValidUntil < today)).ToList();
    }
}

internal sealed class TrainingHints(HrmsDbContext db, ICurrentUser user, BusinessCalendar calendar) : ITrainingHints
{
    public async Task<ILookup<Guid, TrainingHint>> BySkillAsync(CancellationToken ct)
    {
        var today = calendar.Today;
        var published = await db.Set<CourseVersion>().Where(v => v.State == VersionState.Published && v.EffectiveFrom <= today).Select(v => v.CourseId).Distinct().ToListAsync(ct);
        return (await db.Set<Course>().AsNoTracking().OrderBy(c => c.Code).ToListAsync(ct)).Where(c => c.Data is { IsOpen: true, IsRetired: false } && published.Contains(c.Id))
            .SelectMany(c => c.Data.Skills.Select(s => (Skill: s, Hint: new TrainingHint(c.Id, c.Title(user.Language == "bn"), c.Data.Minutes)))).ToLookup(x => x.Skill, x => x.Hint);
    }
}
