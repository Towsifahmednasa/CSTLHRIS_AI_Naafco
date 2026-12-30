using Hrms.Contracts;
using Hrms.Platform;
using Microsoft.EntityFrameworkCore;

namespace Hrms.Learning;

/// <summary>The caller's own trainings, and those that everybody may choose.</summary>
internal sealed class CourseSearch(HrmsDbContext db, ICurrentUser user, BusinessCalendar calendar) : ISearch
{
    public async Task<IReadOnlyList<Found>> FindAsync(string text, int most, CancellationToken ct)
    {
        var (bangla, today) = (user.Language == "bn", calendar.Today);
        var own = (await db.Set<Enrolment>().Where(e => e.EmploymentId == user.EmploymentId && e.State != EnrolmentState.Cancelled).Select(e => new { e.Id, e.CourseId }).ToListAsync(ct))
            .GroupBy(e => e.CourseId).ToDictionary(g => g.Key, g => g.Max(e => e.Id));
        var published = await db.Set<CourseVersion>().Where(v => v.State == VersionState.Published && v.EffectiveFrom <= today).Select(v => v.CourseId).Distinct().ToListAsync(ct);
        return (await db.Set<Course>().AsNoTracking().OrderBy(c => c.Code).ToListAsync(ct))
            .Where(c => own.ContainsKey(c.Id) || (c.Data is { IsOpen: true, IsRetired: false } && published.Contains(c.Id)))
            .Where(c => new[] { c.Code, c.Data.Title, c.Data.TitleBn }.Any(w => w?.Contains(text, StringComparison.OrdinalIgnoreCase) == true)).Take(most)
            .Select(c => new Found("Course", c.Title(bangla), c.Category(bangla), own.TryGetValue(c.Id, out var id) ? $"/training/learn/{id}" : "/training?tab=catalogue")).ToList();
    }
}
