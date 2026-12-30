using Hrms.Contracts;
using Hrms.Platform;
using Microsoft.EntityFrameworkCore;

namespace Hrms.Employees;

/// <summary>Looks through the records of the people who work here today or will soon.</summary>
internal sealed class EmployeeChecks(HrmsDbContext db, EmployeeService service, BusinessCalendar calendar) : ISetupSteps, IDataCheck
{
    /// <summary>The labour law allows work from this age, with limits until 18.</summary>
    private const int LeastAge = 14;

    public async Task<IReadOnlyList<SetupStep>> StepsAsync(CancellationToken ct)
    {
        var today = calendar.Today;
        var people = await db.Set<Employment>().CountAsync(e => e.LastDay == null || e.LastDay >= today, ct);
        return [new(40, "personForm", null, "/person-form"), new(41, "employees", people > 0, "/employees", people), new(42, "taskLists", null, "/tasks?tab=lists")];
    }

    public async Task<IReadOnlyList<Flaw>> FlawsAsync(CancellationToken ct)
    {
        var today = calendar.Today;
        var hidden = (await service.FormAsync(ct)).Where(f => f.Value == FieldUse.Hidden).Select(f => f.Key).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var people = await db.Set<Employment>().AsNoTracking().Include(e => e.Person).Include(e => e.Assignments).Where(e => e.LastDay == null || e.LastDay >= today).OrderBy(e => e.EmployeeNo).AsSplitQuery().ToListAsync(ct);
        var flaws = new List<Flaw>();
        void Add(Employment e, string kind, string tab, string? other = null) => flaws.Add(new(kind, e.Person.FullName, $"/employees/{e.Id}{tab}", other));
        const string personal = "?tab=personal";
        foreach (var e in people)
        {
            var p = e.Person;
            void Missing(string field, bool isMissing, string kind)
            {
                if (isMissing && !hidden.Contains(field))
                    Add(e, kind, personal);
            }
            Missing(nameof(p.Phone), p.Phone is null, "NoPhone");
            Missing(nameof(p.Email), p.Email is null, "NoEmail");
            Missing(nameof(p.DateOfBirth), p.DateOfBirth is null, "NoBirthday");
            Missing(nameof(p.NationalId), p.NationalId is null, "NoNationalId");
            Missing(nameof(p.PresentAddress), p.PresentAddress is null, "NoAddress");
            Missing(nameof(p.EmergencyContacts), p.EmergencyContacts.Count == 0, "NoEmergency");
            if (p.DateOfBirth is { } born && born.AddYears(LeastAge) > e.HireDate)
                Add(e, "TooYoung", personal);
        }

        var working = people.ToDictionary(e => e.Id);
        // One person at the top has no manager. Several without one are more likely forgotten.
        var alone = people.Where(e => e.Latest.ManagerId is null).ToList();
        if (alone.Count > 1)
            alone.ForEach(e => Add(e, "NoManager", ""));
        var gone = people.Where(e => e.Latest.ManagerId is { } m && !working.ContainsKey(m)).ToList();
        var names = await service.NamesAsync(gone.Select(e => e.Latest.ManagerId!.Value).Distinct().ToList(), ct);
        gone.ForEach(e => Add(e, "ManagerLeft", "", names.GetValueOrDefault(e.Latest.ManagerId!.Value)));

        void Twice(string kind, Func<Person, string?> value)
        {
            foreach (var same in people.Where(e => value(e.Person) is { Length: > 0 }).GroupBy(e => value(e.Person)!, StringComparer.OrdinalIgnoreCase).Where(g => g.Select(e => e.Person.Id).Distinct().Count() > 1))
                foreach (var e in same)
                    Add(e, kind, personal, string.Join(", ", same.Where(o => o != e).Select(o => o.Person.FullName).Take(3)));
        }
        Twice("SameNationalId", p => p.NationalId);
        Twice("SameEmail", p => p.Email);
        Twice("SamePhone", p => p.Phone);
        return flaws;
    }
}
