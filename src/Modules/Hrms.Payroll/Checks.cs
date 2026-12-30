using Hrms.Contracts;
using Hrms.Platform;
using Microsoft.EntityFrameworkCore;

namespace Hrms.Payroll;

internal sealed class PayrollChecks(HrmsDbContext db, ICurrentUser user, IEmployeeDirectory employees) : ISetupSteps, IDataCheck
{
    public async Task<IReadOnlyList<SetupStep>> StepsAsync(CancellationToken ct)
    {
        var paid = await db.Set<Salary>().Select(s => s.EmploymentId).Distinct().ToListAsync(ct);
        var missing = (await employees.EveryoneAsync(ct)).Select(e => e.Id).Except(paid).Count();
        var settings = await db.Set<PaySettings>().AsNoTracking().FirstOrDefaultAsync(ct);
        return
        [
            new(60, "payRules", null, "/pay-setup"), new(61, "payBank", settings?.Data.CompanyBankAccount is not null, "/pay-setup"),
            new(62, "salaries", missing == 0 && paid.Count > 0, "/payroll?tab=salaries", missing),
        ];
    }

    public async Task<IReadOnlyList<Flaw>> FlawsAsync(CancellationToken ct)
    {
        if (!user.SeesSalaries())
            return [];
        var people = await employees.EveryoneAsync(ct);
        var ids = people.Select(p => p.Id).ToHashSet();
        var salaries = (await db.Set<Salary>().AsNoTracking().ToListAsync(ct)).Where(s => ids.Contains(s.EmploymentId)).GroupBy(s => s.EmploymentId).ToDictionary(g => g.Key, g => g.MaxBy(s => s.From)!);
        var profiles = (await db.Set<PayProfile>().AsNoTracking().ToListAsync(ct)).Where(p => ids.Contains(p.EmploymentId)).ToDictionary(p => p.EmploymentId, p => p.Data);
        var bands = await db.Set<PayBand>().AsNoTracking().ToDictionaryAsync(b => b.GradeId, ct);
        var flaws = new List<Flaw>();
        foreach (var p in people)
        {
            void Add(string kind, string? other = null) => flaws.Add(new(kind, p.FullName, $"/employees/{p.Id}?tab=pay", other));
            var profile = profiles.GetValueOrDefault(p.Id);
            if (!salaries.TryGetValue(p.Id, out var salary))
                Add("NoSalary");
            else if (bands.TryGetValue(p.GradeId, out var band) && (salary.Gross < band.Lowest || salary.Gross > band.Highest))
                Add("OutsideBand");
            if (salary is not null && (profile is null || (profile.Method != PayMethod.Cash && profile.AccountNo is null)))
                Add("NoAccount");
            if (profile?.AccountNo is { } account && profile.Method == PayMethod.Bank)
            {
                var same = people.Where(o => o.Id != p.Id && profiles.GetValueOrDefault(o.Id) is { Method: PayMethod.Bank } d && d.AccountNo == account && d.BankName == profile.BankName).Select(o => o.FullName).Take(3).ToList();
                if (same.Count > 0)
                    Add("SameAccount", string.Join(", ", same));
            }
        }
        return flaws;
    }
}
